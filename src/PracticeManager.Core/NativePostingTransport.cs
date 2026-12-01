using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
namespace PracticeManager.Core;

// Internal transport component; no installed application caller or production
// authorization. The injected handler is used by synthetic transport tests.
// A fresh instance represents exactly one local transmission opportunity.
// Persistent attempt authorization and external witness checks belong upstream.
internal sealed record NativePostingObservation(bool SendEntered,int? StatusCode,bool CompleteResponse,Guid? ExternalKey,string Outcome)
{
 public bool MayRetry=>false;
 public bool MayMarkPosted=>false;
}
internal sealed class NativePostingTransport : IDisposable
{
 private readonly HttpClient client;
 internal NativePostingTransport():this(new HttpClientHandler{
  AllowAutoRedirect=false,UseProxy=false,UseCookies=false,AutomaticDecompression=System.Net.DecompressionMethods.None}){}
 // Test seam: only the synthetic test harness supplies a custom handler.
 internal NativePostingTransport(HttpMessageHandler handler)
 {
  client=new HttpClient(handler){Timeout=Timeout.InfiniteTimeSpan};
 }
 public void Dispose()=>client.Dispose();
 private int entered;
 private const int ResponseLimit=1_048_576;
 internal async Task<NativePostingObservation> SendOnceAsync(string endpoint,string secret,SyntheticWirePayload payload,CancellationToken cancellationToken=default)
 {
  NativePostingObservation Block(string reason)=>new(false,null,false,null,reason);
  var match=Regex.Match(endpoint?.Trim()??"",@"\Ahttp://127\.0\.0\.1:([0-9]{1,5})/api2/?\z",RegexOptions.CultureInvariant);
  if(!match.Success||!int.TryParse(match.Groups[1].Value,out var port)||port<1||port>65535)return Block("InvalidEndpoint");
  if(string.IsNullOrWhiteSpace(secret)||secret.Length>4096||secret.Any(c=>c<33||c>126))return Block("MissingSecret");
  if(payload==null)return Block("InvalidPayload");
  SyntheticWirePayload rebuilt;
  try{rebuilt=SyntheticWireCompiler.Compile(payload.Intent);}catch(ArgumentException){return Block("InvalidPayload");}
  if(rebuilt.Fingerprint!=payload.Fingerprint||rebuilt.Json!=payload.Json||rebuilt.Reference!=payload.Reference)return Block("InvalidPayload");
  if(cancellationToken.IsCancellationRequested)return Block("CancelledBeforeSend");
  var route=payload.Intent.Kind switch
  {
   RehearsalKind.Invoice=>"sales-invoice-form",RehearsalKind.Receipt=>"receipt-form",
   RehearsalKind.ExpensePayment=>"payment-form",_=>throw new InvalidOperationException("Invalid transaction kind.")
  };
  using var request=new HttpRequestMessage(HttpMethod.Post,$"http://127.0.0.1:{port}/api2/"+route);
  request.Headers.Add("X-API-KEY",secret);
  request.Headers.Accept.ParseAdd("application/json");
  request.Content=new StringContent(payload.Json,Encoding.UTF8,"application/json");
  using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
  deadline.CancelAfter(TimeSpan.FromSeconds(15));
  var ct=deadline.Token;
  if(Interlocked.Exchange(ref entered,1)!=0)return Block("AttemptAlreadyEntered");
  int? status=null;
  try{
   using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);
   status=(int)response.StatusCode;
   if(response.Content.Headers.ContentLength>ResponseLimit)return new(true,status,false,null,"ResponseTooLarge");
   using var stream=await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
   using var buffer=new MemoryStream();var chunk=new byte[8192];
   while(true){
    var n=await stream.ReadAsync(chunk.AsMemory(),ct).ConfigureAwait(false);if(n==0)break;
    if(buffer.Length+n>ResponseLimit)return new(true,status,false,null,"ResponseTooLarge");
    buffer.Write(chunk,0,n);
   }
   if(response.Content.Headers.ContentLength is long expected&&expected!=buffer.Length)return new(true,status,false,null,"IncompleteResponse");
   if(ct.IsCancellationRequested)return new(true,status,false,null,"Uncertain");
   // A response body is not authoritative confirmation. Never extract identity
   // from an undocumented response shape; independent register/detail readback
   // must discover and verify the external key.
   return new(true,status,true,null,status==201?"ReadbackRequired":"Uncertain");
  }catch(OperationCanceledException){return new(true,status,false,null,"Uncertain");}
   catch(HttpRequestException){return new(true,status,false,null,"Uncertain");}
   catch(IOException){return new(true,status,false,null,"Uncertain");}
 }
}
