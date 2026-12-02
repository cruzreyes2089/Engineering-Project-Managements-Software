using System.Net;
using System.Net.Sockets;
using System.Text;
using PracticeManager.Core;

internal static class AccountingProbeTests
{
    private const string Key = "synthetic-probe-key";
    public static async Task Run(Action<bool,string> check)
    {
        const uint loopback=0x0100007f;
        ManagerDesktopEndpoint.TcpRow Listener(int port,uint pid)=>new(2,loopback,port,0,0,pid);
        bool Trusted(uint pid)=>pid==42;
        check(ManagerDesktopEndpoint.Select(new[]{Listener(49313,7),Listener(49643,42)},Trusted).Endpoint=="http://127.0.0.1:49643/api2","stale port owned by unrelated process ignored; trusted Manager port selected");
        check(ManagerDesktopEndpoint.Select(new[]{Listener(49313,7)},Trusted).Outcome=="ManagerNotRunningOrUnverified","unrelated listeners never become Manager candidates");
        check(ManagerDesktopEndpoint.Select(new[]{Listener(49313,42),Listener(49643,42)},Trusted).Outcome=="ManagerEndpointAmbiguous","multiple trusted listening ports fail closed");
        check(ManagerDesktopEndpoint.Select(new[]{Listener(49643,42),Listener(49643,7)},Trusted).Endpoint==null,"ambiguous listener ownership refused");
        var observedPorts=ManagerDesktopEndpoint.Enumerate(new[]{Listener(55667,42),Listener(62110,43),Listener(49313,7)},pid=>pid is 42 or 43);
        check(observedPorts.Endpoints.Count==2,"two actual Manager process pattern retains only verified candidates");
        var enrolled=Guid.NewGuid();var other=Guid.NewGuid();
        Task<AccountingProbeResult> Reply(string url,CancellationToken ct)=>Task.FromResult(url.Contains(":62110/")?new AccountingProbeResult("Connected",200,MarkerKey:enrolled):new AccountingProbeResult("Unauthorized",401));
        var selected=await ManagerDesktopEndpoint.ResolveBusinessAsync(observedPorts,"http://127.0.0.1:49313/api2",enrolled,Reply,default);
        check(selected.Endpoint=="http://127.0.0.1:62110/api2","multiple Manager processes select uniquely authenticated enrolled business");
        var wrong=await ManagerDesktopEndpoint.ResolveBusinessAsync(observedPorts,"",enrolled,(url,ct)=>Task.FromResult(new AccountingProbeResult("Connected",200,MarkerKey:url.Contains(":62110/")?enrolled:other)),default);
        check(wrong.Endpoint==selected.Endpoint,"different enrolled marker excludes other business");
        var cloned=await ManagerDesktopEndpoint.ResolveBusinessAsync(observedPorts,"",enrolled,(url,ct)=>Task.FromResult(new AccountingProbeResult("Connected",200,MarkerKey:enrolled)),default);
        check(cloned.Outcome=="ManagerEndpointAmbiguous"&&cloned.Endpoint==null,"duplicate enrolled business refuses automatic selection");
        var unknown=await ManagerDesktopEndpoint.ResolveBusinessAsync(observedPorts,"",enrolled,(url,ct)=>Task.FromResult(url.Contains(":62110/")?new AccountingProbeResult("Connected",200,MarkerKey:enrolled):new AccountingProbeResult("Timeout")),default);
        check(unknown.Endpoint==null&&unknown.Outcome=="ManagerEndpointIdentityUnverified","unresolved candidate blocks uniqueness");
        var noMatch=await ManagerDesktopEndpoint.ResolveBusinessAsync(observedPorts,"",enrolled,(url,ct)=>Task.FromResult(new AccountingProbeResult("Unauthorized",401)),default);
        check(noMatch.Outcome=="ManagerBusinessNotFound","no matching authenticated business withholds data");
        var beforeEnrollment=await ManagerDesktopEndpoint.ResolveBusinessAsync(observedPorts,"http://127.0.0.1:49313/api2",null,(url,ct)=>throw new Exception("No discovery authentication before enrollment"),default);
        check(beforeEnrollment.Outcome=="ManagerIdentityEnrollmentRequired","unbound stale profile cannot search candidate businesses");
        var peer=new ManagerDesktopEndpoint.TcpRow(5,loopback,49643,loopback,50001,42);
        check(ManagerDesktopEndpoint.OwnsConnectedPeer(new[]{peer},49643,50001,Trusted),"actual established server connection matched by both ports");
        check(!ManagerDesktopEndpoint.OwnsConnectedPeer(new[]{peer with{Pid=7}},49643,50001,Trusted),"reused endpoint owned by unrelated process refused before authentication");
        check(!ManagerDesktopEndpoint.OwnsConnectedPeer(new[]{peer with{RemotePort=50002}},49643,50001,Trusted),"different TCP connection cannot authorize secret transmission");
        if(OperatingSystem.IsWindows()){
         using var unrelated=new TcpListener(IPAddress.Loopback,0);unrelated.Start();
         var unrelatedPort=((IPEndPoint)unrelated.LocalEndpoint).Port;
         using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
         var refused=await new ManagerDesktopProbe(true).TestAsync($"http://127.0.0.1:{unrelatedPort}/api2",Key,timeout.Token);
         check(!refused.Success&&!unrelated.Pending(),"installed guarded HTTP probe does not connect to unrelated real Windows listener");
        }
        IAccountingConnectionProbe probe = new ManagerDesktopProbe();
        var rejected = await probe.TestAsync("http://example.invalid:12345/api2", Key);
        check(rejected.Outcome == "InvalidEndpoint", "external accounting host rejected");
        foreach (var url in new[] {"http://127.0.0.1:12345/api2?secret=x","http://127.0.0.1:12345/api2/other","http://localhost:12345/api2","https://127.0.0.1:12345/api2","http://user@127.0.0.1:12345/api2","http://127.0.0.1:0/api2"})
            check((await probe.TestAsync(url,Key)).Outcome=="InvalidEndpoint","unsafe accounting endpoint rejected: "+url);
        check((await probe.TestAsync("http://127.0.0.1:12345/api2","")).Outcome=="MissingSecret","missing accounting secret rejected");
        check((await probe.TestAsync("http://127.0.0.1:12345/api2","bad\r\nkey")).Outcome=="MissingSecret","unsafe accounting header rejected");
        await WithServer(200,"[{\"name\":\"Synthetic customer\"}]",async (url,observed)=>{
            var r=await probe.TestAsync(url,Key);
            check(r.Success && r.StatusCode==200 && r.JsonShape=="Array","read-only customer JSON array accepted");
            var req=await observed;
            check(req.StartsWith("GET /api2/customers HTTP/1.1",StringComparison.Ordinal),"probe performs customer GET only");
            check(req.Split('\n').Any(x=>x.Trim().Equals("X-API-KEY: "+Key,StringComparison.OrdinalIgnoreCase)),"probe sends expected authentication header");
            check(!r.ToString().Contains("Synthetic customer")&&!r.ToString().Contains(Key),"probe does not expose records or secret");
        });
        await WithServer(200,"{\"items\":[]}",async (url,_)=>check((await probe.TestAsync(url+"/",Key)).JsonShape=="Object","JSON object envelope accepted without schema assumption"));
        await WithServer(401,"{\"error\":\"synthetic\"}",async (url,_)=>check((await probe.TestAsync(url,Key)).Outcome=="Unauthorized","401 authentication failure reported"));
        await WithServer(403,"{}",async (url,_)=>check((await probe.TestAsync(url,Key)).Outcome=="Unauthorized","403 permission failure reported"));
        await WithServer(404,"{}",async (url,_)=>check((await probe.TestAsync(url,Key)).Outcome=="NotFound","404 endpoint failure reported"));
        await WithServer(302,"{}",async (url,_)=>check((await probe.TestAsync(url,Key)).Outcome=="RedirectBlocked","redirect blocked"));
        await WithServer(200,"<html>Not JSON</html>",async (url,_)=>check((await probe.TestAsync(url,Key)).Outcome=="InvalidResponse","non-JSON response rejected"));
        await WithServer(200,"null",async (url,_)=>check((await probe.TestAsync(url,Key)).Outcome=="InvalidResponse","non-container JSON rejected"));
        await WithServer(200,"{\"oversize\":\""+new string('a',1_100_000)+"\"}",async (url,_)=>check(!(await probe.TestAsync(url,Key)).Success,"oversize response rejected"));
        var marker=Guid.NewGuid().ToString("N");
        await WithServer(200,"{\"business\":\""+marker+"\",\"totalRecords\":1,\"items\":[{\"Key\":\""+Guid.NewGuid()+"\",\"Name\":\""+marker+"\",\"Balance\":12.34,\"Nested\":{\"Private\":\""+marker+"\"}}]}",async (url,observed)=>{
            var r=await new ManagerDesktopProbe().InspectCustomersAsync(url,Key);
            check(r.Success&&r.SchemaSummary!=null,"customer schema discovery succeeds");
            var summary=r.SchemaSummary??"";
            check(summary.Contains("items: Array")&&summary.Contains("Name: String")&&summary.Contains("Balance: Number"),"customer response field names and types reported");
            check(summary.Contains("Key: String (UUID-shaped)")&&summary.Contains("sample rows: 1"),"candidate identifier type and sample count reported");
            check(!summary.Contains(marker)&&!summary.Contains(Key)&&!summary.Contains("12.34")&&!summary.Contains("Private"),"diagnostics omit values and nested keys");
            check((await observed).StartsWith("GET /api2/customers?skip=0&pageSize=2 HTTP/1.1",StringComparison.Ordinal),"customer schema discovery bounded GET");
        });
        await WithServer(200,"{\"items\":[]}",async (url,_)=>check((await new ManagerDesktopProbe().InspectCustomersAsync(url,Key)).SchemaSummary?.Contains("sample rows: 0")==true,"empty customer page reported"));
        using var cts=new CancellationTokenSource();cts.Cancel();
        check((await probe.TestAsync("http://127.0.0.1:12345/api2",Key,cts.Token)).Outcome=="Cancelled","cancelled request does not connect");
    }
    internal static async Task WithServer(int status,string body,Func<string,Task<string>,Task> exercise,int requestCount=1,Action<string>? observe=null,Func<string,string>? responseFor=null)
    {
        using var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
        var port=((IPEndPoint)listener.LocalEndpoint).Port;
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var observed=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var server=Task.Run(async ()=>{
            try{
              for(var i=0;i<requestCount;i++){
                using var client=await listener.AcceptTcpClientAsync(timeout.Token);
                using var stream=client.GetStream();
                using var reader=new StreamReader(stream,Encoding.ASCII,false,1024,true);
                var lines=new List<string>();
                while(true){var line=await reader.ReadLineAsync(timeout.Token);if(string.IsNullOrEmpty(line))break;lines.Add(line);}
                var request=string.Join("\n",lines);observe?.Invoke(request);observed.TrySetResult(request);
                var payload=Encoding.UTF8.GetBytes(responseFor==null?body:responseFor(request));
                var extra=status==302?"Location: http://127.0.0.1:1/api2/customers\r\n":"";
                var headers=Encoding.ASCII.GetBytes($"HTTP/1.1 {status} Test\r\nContent-Type: application/json\r\nContent-Length: {payload.Length}\r\n{extra}Connection: close\r\n\r\n");
                await stream.WriteAsync(headers,timeout.Token);
                await stream.WriteAsync(payload,timeout.Token);
              }
            }catch(Exception e){observed.TrySetException(e);}
        });
        try{await exercise($"http://127.0.0.1:{port}/api2",observed.Task);}
        finally{timeout.Cancel();listener.Stop();await server;}
    }
}
