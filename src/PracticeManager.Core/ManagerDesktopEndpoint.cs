using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace PracticeManager.Core;

// Windows-packaged Manager Desktop only. Discover via OS-owned TCP tables;
// never spray an API token over local ports or accept a process name alone.
internal static class ManagerDesktopEndpoint
{
 internal const string PackageFamily="Manager_0pfjnqdp216hg";
 internal sealed record Resolution(string Outcome,string? Endpoint=null);
 internal sealed record TcpRow(uint State,uint LocalAddress,int LocalPort,uint RemoteAddress,int RemotePort,uint Pid);
 const uint Loopback=0x0100007f;
 const uint QueryLimitedInformation=0x1000;
 [DllImport("iphlpapi.dll",ExactSpelling=true)]
 static extern uint GetExtendedTcpTable(IntPtr table,ref uint size,[MarshalAs(UnmanagedType.Bool)]bool order,uint family,int tableClass,uint reserved);
 [DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true)]
 static extern SafeProcessHandle OpenProcess(uint access,[MarshalAs(UnmanagedType.Bool)]bool inherit,uint pid);
 [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
 static extern int GetPackageFamilyName(SafeProcessHandle process,ref uint length,StringBuilder? name);
 [DllImport("kernel32.dll",EntryPoint="QueryFullProcessImageNameW",CharSet=CharSet.Unicode,SetLastError=true)]
 [return:MarshalAs(UnmanagedType.Bool)]
 static extern bool QueryFullProcessImageName(SafeProcessHandle process,uint flags,StringBuilder path,ref uint size);
 [DllImport("kernel32.dll",ExactSpelling=true)]
 [return:MarshalAs(UnmanagedType.Bool)]
 static extern bool ProcessIdToSessionId(uint pid,out uint session);
 static bool Trusted(uint pid)
 {
  if(pid==0||!ProcessIdToSessionId(pid,out var session)||!ProcessIdToSessionId((uint)Environment.ProcessId,out var current)||session!=current)return false;
  using var handle=OpenProcess(QueryLimitedInformation,false,pid);
  if(handle.IsInvalid)return false;
  uint length=0;
  if(GetPackageFamilyName(handle,ref length,null)!=122||length<2||length>512)return false;
  var name=new StringBuilder((int)length);
  if(GetPackageFamilyName(handle,ref length,name)!=0||!string.Equals(name.ToString(),PackageFamily,StringComparison.OrdinalIgnoreCase))return false;
  uint chars=32768;var path=new StringBuilder((int)chars);
  if(!QueryFullProcessImageName(handle,0,path,ref chars))return false;
  var file=path.ToString();
  var apps=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WindowsApps")+Path.DirectorySeparatorChar;
  if(!file.StartsWith(apps,StringComparison.OrdinalIgnoreCase)||!string.Equals(Path.GetFileName(file),"ManagerServer.exe",StringComparison.OrdinalIgnoreCase))return false;
  var relative=file[apps.Length..];var first=relative.Split(Path.DirectorySeparatorChar)[0];
  return first.StartsWith("Manager_",StringComparison.OrdinalIgnoreCase)&&first.EndsWith("__0pfjnqdp216hg",StringComparison.OrdinalIgnoreCase);
 }
 static int Port(uint n)=>(int)(((n&255)<<8)|((n>>8)&255));
 static TcpRow[] ReadTable()
 {
  uint size=0;
  if(GetExtendedTcpTable(IntPtr.Zero,ref size,false,2,5,0)!=122)throw new IOException("TCP ownership table unavailable.");
  for(int i=0;i<3;i++){
   if(size<4||size>16*1024*1024)throw new IOException("Invalid TCP table size.");
   var buffer=Marshal.AllocHGlobal((int)size);
   try{
    var allocated=size;var result=GetExtendedTcpTable(buffer,ref size,false,2,5,0);
    if(result==122)continue;
    if(result!=0||size>allocated||size<4)throw new IOException("TCP ownership table unavailable.");
    int count=Marshal.ReadInt32(buffer);
    if(count<0||count>(size-4)/24)throw new IOException("Invalid TCP ownership count.");
    var rows=new TcpRow[count];
    for(int row=0;row<count;row++){
     int at=4+row*24;
     uint V(int offset)=>unchecked((uint)Marshal.ReadInt32(buffer,at+offset));
     rows[row]=new(V(0),V(4),Port(V(8)),V(12),Port(V(16)),V(20));
    }
    return rows;
   }finally{Marshal.FreeHGlobal(buffer);}
  }
  throw new IOException("TCP ownership table changed.");
 }
 internal sealed record Candidates(string Outcome,IReadOnlyList<string> Endpoints);
 internal static Candidates Enumerate(IEnumerable<TcpRow> rows,Func<uint,bool> trusted)
 {
  var listeners=rows.Where(r=>r.State==2&&(r.LocalAddress==Loopback||r.LocalAddress==0)&&r.LocalPort>0&&r.LocalPort<=65535).ToArray();
  var trust= listeners.Select(r=>r.Pid).Distinct().ToDictionary(p=>p,trusted);
  var candidates=listeners.GroupBy(r=>r.LocalPort).Where(g=>g.All(r=>trust[r.Pid])).Select(g=>g.Key).Order().ToArray();
  if(candidates.Length==0)return new("ManagerNotRunningOrUnverified",Array.Empty<string>());
  if(candidates.Length>8)return new("ManagerEndpointAmbiguous",Array.Empty<string>());
  return new("Connected",candidates.Select(p=>$"http://127.0.0.1:{p}/api2").ToArray());
 }
 internal static Resolution Select(IEnumerable<TcpRow> rows,Func<uint,bool> trusted)
 {
  var c=Enumerate(rows,trusted);
  return c.Endpoints.Count==1?new("Connected",c.Endpoints[0]):new(c.Endpoints.Count==0?c.Outcome:"ManagerEndpointAmbiguous");
 }
 internal static Candidates DiscoverCandidates()
 {
  if(!OperatingSystem.IsWindows())return new("ManagerDiscoveryUnavailable",Array.Empty<string>());
  try{return Enumerate(ReadTable(),Trusted);}
  catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception){return new("ManagerDiscoveryUnavailable",Array.Empty<string>());}
 }
 // A bounded identity probe is allowed only on verified Manager endpoints.
 // The saved marker, not a port/PID heuristic, selects the unique business.
 internal static async Task<Resolution> ResolveBusinessAsync(Candidates candidates,string originalEndpoint,Guid? marker,Func<string,CancellationToken,Task<AccountingProbeResult>> probe,CancellationToken ct)
 {
  if(candidates.Endpoints.Count==0)return new(candidates.Outcome);
  if(!marker.HasValue){
   return candidates.Endpoints.Contains(originalEndpoint,StringComparer.Ordinal)?new("Connected",originalEndpoint):new("ManagerIdentityEnrollmentRequired");
  }
  if(candidates.Endpoints.Count==1)return new("Connected",candidates.Endpoints[0]);
  using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
  deadline.CancelAfter(TimeSpan.FromSeconds(20));
  var results=await Task.WhenAll(candidates.Endpoints.Select(async endpoint=>(Endpoint:endpoint,Result:await probe(endpoint,deadline.Token).ConfigureAwait(false)))).ConfigureAwait(false);
  if(ct.IsCancellationRequested)return new("Cancelled");
  var matches=results.Where(x=>x.Result.Success&&x.Result.MarkerKey==marker).ToArray();
  if(matches.Length>1)return new("ManagerEndpointAmbiguous");
  // A non-match is conclusive only for explicit auth rejection, no marker,
  // or a different marker. Unexpected/timeout responses cannot prove uniqueness.
  bool Excluded(AccountingProbeResult r)=>r.Outcome is "Unauthorized" or "MarkerMissing" || r.Success&&r.MarkerKey.HasValue&&r.MarkerKey!=marker;
  if(matches.Length==1&&results.Where(x=>x.Endpoint!=matches[0].Endpoint).All(x=>Excluded(x.Result)))return new("Connected",matches[0].Endpoint);
  if(results.Any(x=>!Excluded(x.Result)&&!(x.Result.Success&&x.Result.MarkerKey==marker)))return new("ManagerEndpointIdentityUnverified");
  return new("ManagerBusinessNotFound");
 }
 internal static bool OwnsConnectedPeer(IEnumerable<TcpRow> rows,int serverPort,int clientPort,Func<uint,bool> trusted)
 {
  var peers=rows.Where(r=>r.State==5&&r.LocalAddress==Loopback&&r.RemoteAddress==Loopback&&r.LocalPort==serverPort&&r.RemotePort==clientPort).ToArray();
  return peers.Length==1&&trusted(peers[0].Pid);
 }
 // Verify the actual server-side established TCP tuple before giving HTTP
 // access to the socket. A listener check alone has a port-reuse race.
 internal static async ValueTask<Stream> ConnectVerifiedAsync(int port,CancellationToken ct)
 {
  if(!OperatingSystem.IsWindows())throw new IOException("Manager discovery unavailable.");
  var selection=DiscoverCandidates();
  if(!selection.Endpoints.Contains($"http://127.0.0.1:{port}/api2",StringComparer.Ordinal))throw new IOException("Manager endpoint changed or is unverified.");
  var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);
  try{
   await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback,port),ct).ConfigureAwait(false);
   var local=(IPEndPoint)socket.LocalEndPoint!;
   for(int attempt=0;attempt<4;attempt++){
    ct.ThrowIfCancellationRequested();
    if(OwnsConnectedPeer(ReadTable(),port,local.Port,Trusted))return new NetworkStream(socket,ownsSocket:true);
    await Task.Delay(50,ct).ConfigureAwait(false);
   }
   throw new IOException("Manager TCP peer unverified.");
  }catch{socket.Dispose();throw;}
 }
}
