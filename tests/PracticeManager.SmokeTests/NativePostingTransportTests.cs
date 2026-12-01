using System.Net;
using System.Net.Http;
using PracticeManager.Core;
internal static class NativePostingTransportTests
{
 private sealed class FakeHandler(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> reply):HttpMessageHandler
 {
  public int Calls;
  protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
  {Interlocked.Increment(ref Calls);return reply(request,ct);}
 }
 public static async Task Run(Action<bool,string> check)
 {
  var marker=Guid.NewGuid();var customer=Guid.NewGuid();var bank=Guid.NewGuid();var invoice=Guid.NewGuid();
  var date=new DateOnly(2026,11,25);
  var intents=new[]{
   (new SyntheticWireIntent(Guid.NewGuid(),marker,RehearsalKind.Invoice,Guid.NewGuid(),125m,date,"USD",customer),"sales-invoice-form"),
   (new SyntheticWireIntent(Guid.NewGuid(),marker,RehearsalKind.Receipt,Guid.NewGuid(),50m,date,"USD",customer,bank,invoice),"receipt-form"),
   (new SyntheticWireIntent(Guid.NewGuid(),marker,RehearsalKind.ExpensePayment,Guid.NewGuid(),20m,date,"USD",CashAccountKey:bank,VendorContact:"Synthetic vendor"),"payment-form")};
  const string endpoint="http://127.0.0.1:12345/api2";const string key="synthetic-test-key";
  foreach(var (intent,route) in intents)
  {
   var payload=SyntheticWireCompiler.Compile(intent);
   var handler=new FakeHandler(async (req,ct)=>{
    check(req.Method==HttpMethod.Post&&req.RequestUri?.AbsoluteUri==endpoint+"/"+route,"native fixed POST route "+route);
    check(req.Headers.GetValues("X-API-KEY").Single()==key&&await req.Content!.ReadAsStringAsync(ct)==payload.Json,"native exact payload and credential header "+route);
    return new HttpResponseMessage(HttpStatusCode.Created){Content=new StringContent("{}")};
   });
   using var transport=new NativePostingTransport(handler);
   var observation=await transport.SendOnceAsync(endpoint,key,payload);
   check(observation.SendEntered&&observation.StatusCode==201&&observation.CompleteResponse&&observation.ExternalKey==null&&observation.Outcome=="ReadbackRequired"&&!observation.MayMarkPosted,"HTTP 201 requires independent readback "+route);
   var repeat=await transport.SendOnceAsync(endpoint,key,payload);
   check(repeat.Outcome=="AttemptAlreadyEntered"&&!repeat.MayRetry&&handler.Calls==1,"native same instance blocks repeat "+route);
  }
  var p=SyntheticWireCompiler.Compile(intents[0].Item1);
  var fail=new FakeHandler((_,_)=>throw new HttpRequestException("synthetic disconnect after possible commit"));
  using(var transport=new NativePostingTransport(fail)){
   var obs=await transport.SendOnceAsync(endpoint,key,p);
   check(obs.SendEntered&&!obs.CompleteResponse&&obs.Outcome=="Uncertain"&&!obs.MayRetry,"native disconnect requires recovery");
   check((await transport.SendOnceAsync(endpoint,key,p)).Outcome=="AttemptAlreadyEntered"&&fail.Calls==1,"native uncertain attempt cannot repeat");
  }
  var bad=new FakeHandler((_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest){Content=new StringContent("{}")}));
  using(var transport=new NativePostingTransport(bad)){
   check((await transport.SendOnceAsync("http://example.invalid/api2",key,p)).Outcome=="InvalidEndpoint"&&bad.Calls==0,"native external endpoint blocked before send");
   check((await transport.SendOnceAsync(endpoint,"bad\r\nkey",p)).Outcome=="MissingSecret"&&bad.Calls==0,"native invalid header blocked before send");
   using var cancelled=new CancellationTokenSource();cancelled.Cancel();
   check((await transport.SendOnceAsync(endpoint,key,p,cancelled.Token)).Outcome=="CancelledBeforeSend"&&bad.Calls==0,"native pre-send cancellation blocked");
   var obs=await transport.SendOnceAsync(endpoint,key,p);
   check(obs.SendEntered&&obs.StatusCode==400&&obs.Outcome=="Uncertain"&&!obs.MayRetry,"native HTTP error is not proof of nonposting");
  }
  var redirect=new FakeHandler((_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect){Content=new StringContent(""),Headers={Location=new Uri("http://example.invalid")}}));
  using(var transport=new NativePostingTransport(redirect)){
   var obs=await transport.SendOnceAsync(endpoint,key,p);
   check(obs.StatusCode==302&&obs.Outcome=="Uncertain"&&redirect.Calls==1,"native redirect response never authorizes retry");
  }
  var large=new FakeHandler((_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created){Content=new StringContent(new string('x',1_048_577))}));
  using(var transport=new NativePostingTransport(large)){
   var obs=await transport.SendOnceAsync(endpoint,key,p);
   check(obs.StatusCode==201&&!obs.CompleteResponse&&obs.Outcome=="ResponseTooLarge"&&!obs.MayMarkPosted,"native oversized response remains unresolved");
  }
 }
}
