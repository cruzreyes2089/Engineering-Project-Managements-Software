using System.Text.Json;
using PracticeManager.Core;
internal static class CollectionsReviewTests
{
 public static async Task Run(Action<bool,string> check)
 {
  var marker=Guid.NewGuid();var invoice=Guid.NewGuid();var customer=Guid.NewGuid();var business=new{name="CRC ACCOUNTING TEST"};
  string J(object o)=>JsonSerializer.Serialize(o);
  object Money(decimal n)=>new{currency=(string?)null,value=n};
  var responses=new Dictionary<string,string>{
   ["text-custom-fields"]=J(new{business,skip=0,pageSize=2,totalRecords=1,textCustomFields=new[]{new{key=marker,name="CRC Integration Identity Test"}}}),
   ["sales-invoices"]=J(new{business,skip=0,pageSize=20,totalRecords=1,salesInvoices=new[]{new{key=invoice,reference="TEST-1",invoiceAmount=Money(100),balanceDue=Money(60)}}}),
   [$"sales-invoice-form/{invoice}"]=J(new{Key=invoice,id=invoice,Reference="TEST-1",IssueDate="2026-10-01T00:00:00",Customer=customer})
  };
  var probe=new ManagerDesktopProbe();
  async Task<CollectionPreview> Read(Func<string,int,string>? modify=null,Guid? expected=null){
   CollectionPreview? result=null;int count=0;bool get=true;
   await AccountingProbeTests.WithServer(200,"{}",async(url,_)=>result=await probe.ReadSyntheticCollectionsAsync(url,"synthetic-key",expected??marker,true),requestCount:6,observe:req=>{count++;get&=req.StartsWith("GET /api2/");},responseFor:req=>{var route=req.Split(' ')[1]["/api2/".Length..].Split('?')[0];return modify==null?responses[route]:modify(route,count);});
   check(get,"collections GET only");return result!;
  }
  var ok=await Read();check(ok.Outcome=="ObservedForReview"&&ok.TotalOutstanding==60m&&ok.Invoices!.Single().Reference=="TEST-1","collection register balance and invoice identity observed twice");
  check((await Read(expected:Guid.NewGuid())).Outcome=="CollectionMarkerMismatch","collections wrong marker blocked");
  check((await Read((route,_)=>route=="sales-invoices"?responses[route].Replace("\"totalRecords\":1","\"totalRecords\":21"):responses[route])).Outcome=="CollectionRegisterIncompleteOrInvalid","truncated collection register blocked");
  check((await Read((route,_)=>route.StartsWith("sales-invoice-form")?responses[route].Replace(invoice.ToString(),Guid.NewGuid().ToString()):responses[route])).Outcome=="CollectionInvoiceIdentityMismatch","wrong detail identity blocked");
  check((await Read((route,_)=>route.StartsWith("sales-invoice-form")?responses[route].Replace("T00:00:00","T12:00:00"):responses[route])).Outcome=="CollectionIssueDateUnverified","unverified issue date blocked");
  check((await Read((route,count)=>route=="sales-invoices"&&count>3?responses[route].Replace("\"value\":60","\"value\":61"):responses[route])).Outcome=="CollectionRegisterChanged","balance drift blocks publication");
  check((await Read((route,_)=>route.StartsWith("sales-invoice-form")?responses[route].Replace("TEST-1","OTHER"):responses[route])).Outcome=="CollectionReferenceMismatch","register reference mismatch blocked");
  check((await probe.ReadSyntheticCollectionsAsync("http://127.0.0.1:1/api2","synthetic-key",marker,false)).Outcome=="OperatorScopeEvidenceRequired","no implied currency");
  check(ok.Invoices!.Single().CustomerKey==customer,"collection detail customer identity retained");
  check((await Read((route,_)=>route.StartsWith("sales-invoice-form")?responses[route].Replace(customer.ToString(),"invalid"):responses[route])).Outcome=="CollectionCustomerIdentityInvalid","invalid customer identity blocks acquisition");
  var ids=Enumerable.Range(0,21).Select(_=>Guid.NewGuid()).ToArray();
  string Ref(int index)=>"26-0001 / INV-"+(index+1).ToString("D3");
  object Usd(decimal value)=>new{currency="USD",value};
  var linkedBusiness=new{name="Synthetic linked practice"};
  var projectField=Guid.NewGuid();
  async Task<CollectionPreview> ReadLinked(bool duplicate=false,bool changed=false,bool withProjectField=false,bool fieldChanged=false)
  {
   CollectionPreview? result=null;int secondPageReads=0,fieldReads=0;
   string Respond(string request)
   {
    var route=request.Split(' ')[1];
    if(route.StartsWith("/api2/text-custom-fields?")){
     if(Uri.UnescapeDataString(route).Contains("term="+ProjectAccountingAttribution.FieldName,StringComparison.Ordinal)){
      fieldReads++;
      return J(new{business=linkedBusiness,skip=0,pageSize=2,totalRecords=withProjectField?1:0,textCustomFields=withProjectField?new[]{new{key=fieldChanged&&fieldReads>1?Guid.NewGuid():projectField,name=ProjectAccountingAttribution.FieldName}}:Array.Empty<object>()});
     }
     return J(new{business=linkedBusiness,skip=0,pageSize=2,totalRecords=1,textCustomFields=new[]{new{key=marker,name=BusinessMarker.TestName}}});
    }
    if(route.StartsWith("/api2/sales-invoices?")){
     var skip=route.Contains("skip=20&")?20:0;
     if(skip==20)secondPageReads++;
     return J(new{business=linkedBusiness,skip,pageSize=20,totalRecords=21,salesInvoices=Enumerable.Range(skip,skip==0?20:1).Select(index=>new{key=duplicate&&index==20?ids[0]:ids[index],reference=withProjectField?"INV-"+(index+1).ToString("D3"):Ref(index),invoiceAmount=Usd(100),balanceDue=Usd(changed&&skip==20&&secondPageReads>1?61:60)})});
    }
    var id=Guid.Parse(route.Split('/').Last());var index=Array.IndexOf(ids,id);
    return J(new{Key=id,id,Reference=withProjectField?"INV-"+(index+1).ToString("D3"):Ref(index),IssueDate="2026-10-01T00:00:00",Customer=customer,CustomFields2=new{Strings=withProjectField?new Dictionary<string,string>{{projectField.ToString("D"),"26-0001"}}:new Dictionary<string,string>()}});
   }
   await AccountingProbeTests.WithServer(200,"{}",async(url,_)=>result=await probe.ReadLinkedBusinessInvoicesAsync(url,"synthetic-key",marker,linkedBusiness.name,default),requestCount:duplicate?4:50,responseFor:Respond);
   return result!;
  }
  var linked=await ReadLinked();
  check(linked.Outcome=="ObservedForReview"&&linked.Invoices?.Count==21&&linked.TotalOutstanding==1260m,"linked business invoice acquisition completes two pages and both sweeps");
  check(ProjectAccountingAttribution.Select("26-0001",customer,linked).Invoiced==2100m,"project totals include all verified pages");
  check((await ReadLinked(duplicate:true)).Outcome=="DuplicateInvoiceAcrossPages","duplicate invoice across page boundary blocked");
  check((await ReadLinked(changed:true)).Outcome=="CollectionRegisterChanged","second page drift blocks full project totals");
  var explicitField=await ReadLinked(withProjectField:true);
  check(explicitField.Outcome=="ObservedForReview"&&explicitField.Invoices!.All(x=>x.ProjectNumberField=="26-0001"&&x.Reference.StartsWith("INV-"))&&ProjectAccountingAttribution.Select("26-0001",customer,explicitField).Invoiced==2100m,"dedicated project field links plain invoice references across both pages");
  check((await ReadLinked(withProjectField:true,fieldChanged:true)).Outcome=="ProjectFieldDefinitionChanged","changed field UUID blocks publication");
  var draft=new InvoiceDraftSummary(1,2,"DRAFT-1",new DateOnly(2026,10,1),new DateOnly(2026,10,31),100m,"Approved","synthetic");
  var candidate=InvoiceCandidateComparison.Compare(draft,"TEST-1",customer,ok);
  check(candidate.Outcome=="CandidateForManualReview"&&candidate.ObservedTotal==100m&&candidate.Outstanding==60m&&!candidate.MayPost&&!candidate.MayMarkIssued&&!candidate.MaySendReminder,"exact candidate match does not authorize posting or issuance");
  check(InvoiceCandidateComparison.Compare(draft,"test-1",customer,ok).Outcome=="ExactReferenceMismatch","case-only reference collision not accepted");
  check(InvoiceCandidateComparison.Compare(draft,"OTHER",customer,ok).Outcome=="ReferenceNotObserved","missing reference not interpreted as unposted");
  check(InvoiceCandidateComparison.Compare(draft,"TEST-1",Guid.NewGuid(),ok).Outcome=="CustomerMismatch","wrong customer rejected");
  check(InvoiceCandidateComparison.Compare(draft,"TEST-1",customer,ok with{Invoices=new[]{ok.Invoices!.Single() with{CustomerKey=null}}}).Outcome=="CustomerIdentityUnavailable","missing customer evidence fails closed");
  check(InvoiceCandidateComparison.Compare(draft with{Total=101m},"TEST-1",customer,ok).Outcome=="InvoiceTotalMismatch","wrong total rejected");
  check(InvoiceCandidateComparison.Compare(draft with{InvoiceDate=draft.InvoiceDate.AddDays(1)},"TEST-1",customer,ok).Outcome=="IssueDateMismatch","wrong issue date rejected");
  check(InvoiceCandidateComparison.Compare(draft with{State="Draft"},"TEST-1",customer,ok).Outcome=="ApprovedDraftAndExactReferenceRequired","unapproved draft rejected");
  check(InvoiceCandidateComparison.Compare(draft,"TEST-1",customer,ok with{Invoices=new[]{ok.Invoices!.Single(),ok.Invoices!.Single() with{Key=Guid.NewGuid(),Reference="test-1"}}}).Outcome=="DuplicateReference","duplicate case-insensitive reference rejected");
  check(InvoiceCandidateComparison.Compare(draft,"TEST-1",customer,new("Blocked")).Outcome=="CompleteObservationRequired","unavailable acquisition not a match");
  var today=new DateOnly(2026,11,26);CollectionInvoice Row(int days,decimal balance)=>new(Guid.NewGuid(),"Synthetic",today.AddDays(-days),100m,balance);
  var sample=new CollectionPreview("ObservedForReview",new[]{Row(-1,1),Row(0,2),Row(30,3),Row(31,4),Row(60,5),Row(61,6),Row(90,7),Row(91,8),Row(100,0)},DateTimeOffset.UtcNow);
  var a=CollectionAging.Calculate(sample,today);
  check(a.Rows.Count==8&&a.Outstanding==36m&&a.FutureDated==1m&&a.Age0To30==5m&&a.Age31To60==9m&&a.Age61To90==13m&&a.AgeOver90==8m,"issue-age boundaries and sum");
  check(a.Rows.Single(x=>x.AgeBand=="Future issue date").DaysSinceIssue==null,"future date not overdue");
  try{CollectionAging.Calculate(new("Blocked"),today);throw new Exception("FAIL: unavailable data");}catch(ArgumentException){check(true,"unavailable collections not interpreted as zero");}
 }
}
