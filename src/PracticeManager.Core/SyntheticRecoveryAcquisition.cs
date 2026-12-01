using System.Text.Json;
namespace PracticeManager.Core;

// Read-only evidence acquisition. Never authorizes a send, retry or hold release.
public sealed record SyntheticDetailAcquisition(string Outcome,SyntheticRecoveryCandidate? Candidate=null);
public sealed partial class ManagerDesktopProbe
{
 public async Task<SyntheticDetailAcquisition> AcquireSyntheticDetailAsync(string endpoint,string secret,
  SyntheticRecoveryTarget target,Guid externalKey,string expectedBusiness,bool singleUsdCurrencyConfirmed,CancellationToken cancellationToken=default)
 {
  if(target.MarkerKey==Guid.Empty||externalKey==Guid.Empty||target.OperationKey==Guid.Empty||
     !Enum.IsDefined(target.Kind)||target.Reference!=SyntheticRecoveryReview.ReferenceFor(target.OperationKey)||
     string.IsNullOrWhiteSpace(expectedBusiness)||!singleUsdCurrencyConfirmed||
     (target.KnownExternalKey.HasValue&&target.KnownExternalKey!=externalKey))return new("ScopeEvidenceRequired");
  using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
  deadline.CancelAfter(TimeSpan.FromSeconds(60));var ct=deadline.Token;
  async Task<bool> Marker()
  {
   JsonElement root=default;
   var result=await RequestAsync(endpoint,secret,false,ct,resource:AccountingDiscoveryResource.IdentityFields,
     markerName:BusinessMarker.TestName,capture:j=>root=j).ConfigureAwait(false);
   return result.Success&&UniqueTree(root)&&root.TryGetProperty("business",out var business)&&
     Str(business,"name")==expectedBusiness&&BusinessMarker.Parse(root,BusinessMarker.TestName).MarkerKey==target.MarkerKey;
  }
  var kind=target.Kind switch{RehearsalKind.Invoice=>AccountingDetailResource.Invoice,
   RehearsalKind.Receipt=>AccountingDetailResource.Receipt,_=>AccountingDetailResource.Payment};
  async Task<SyntheticDetailAcquisition> Detail()
  {
   JsonElement root=default;
   var result=await RequestAsync(endpoint,secret,false,ct,detail:kind,detailKey:externalKey,capture:j=>root=j).ConfigureAwait(false);
   if(!result.Success)return new(result.Outcome);
   if(!UniqueTree(root))return new("DuplicateDetailFields");
   var readback=SyntheticWireReadback.Inspect(target.Kind,externalKey,target.MarkerKey,singleUsdCurrencyConfirmed,root);
   return new(readback.Outcome,readback.Candidate);
  }
  if(!await Marker().ConfigureAwait(false))return new("MarkerOrBusinessMismatch");
  var first=await Detail().ConfigureAwait(false);if(first.Candidate==null)return first;
  var second=await Detail().ConfigureAwait(false);if(second.Candidate==null)return second;
  if(!await Marker().ConfigureAwait(false))return new("MarkerOrBusinessMismatch");
  if(ct.IsCancellationRequested)return new("Cancelled");
  if(first.Candidate!=second.Candidate)return new("DetailChanged");
  if(second.Candidate.DetailReference!=target.Reference||second.Candidate.Fingerprint!=target.Fingerprint)return new("CorrelationMismatch");
  // A targeted detail does not establish register completeness or absence of duplicates.
  return new("DetailMatchedForReview",second.Candidate);
 }

 // Complete bounded registers are required; partial pages never prove absence.
 public async Task<SyntheticRecoveryAssessment> AcquireSyntheticRecoveryAsync(string endpoint,string secret,
  SyntheticRecoveryTarget target,string expectedBusiness,bool singleUsdCurrencyConfirmed,CancellationToken cancellationToken=default)
 {
  SyntheticRecoveryAssessment Stop(string reason)=>new(SyntheticRecoveryFinding.ReviewRequired,reason);
  if(target.MarkerKey==Guid.Empty||target.OperationKey==Guid.Empty||!Enum.IsDefined(target.Kind)||
     target.Reference!=SyntheticRecoveryReview.ReferenceFor(target.OperationKey)||
     string.IsNullOrWhiteSpace(expectedBusiness)||!singleUsdCurrencyConfirmed)return Stop("ScopeEvidenceRequired");
  using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
  deadline.CancelAfter(TimeSpan.FromSeconds(90));var ct=deadline.Token;
  async Task<JsonElement> Read(AccountingDiscoveryResource? resource=null,AccountingDetailResource? detail=null,Guid? key=null,bool marker=false)
  {
   JsonElement root=default;
   var r=await RequestAsync(endpoint,secret,false,ct,resource:resource,detail:detail,detailKey:key,
    markerName:marker?BusinessMarker.TestName:null,readFinancial:!marker&&resource.HasValue,capture:j=>root=j).ConfigureAwait(false);
   if(!r.Success)throw new AcquisitionStop(r.Outcome);
   if(!UniqueTree(root))throw new AcquisitionStop("DuplicateRecoveryFields");
   return root;
  }
  async Task Verify()
  {
   var root=await Read(AccountingDiscoveryResource.IdentityFields,marker:true).ConfigureAwait(false);
   if(!root.TryGetProperty("business",out var business)||Str(business,"name")!=expectedBusiness||
      BusinessMarker.Parse(root,BusinessMarker.TestName).MarkerKey!=target.MarkerKey)throw new AcquisitionStop("MarkerOrBusinessMismatch");
  }
  async Task<(SyntheticRecoverySweep Sweep,JsonElement[] Registers)> Sweep()
  {
   var candidates=new List<SyntheticRecoveryCandidate>();var registers=new List<JsonElement>();var ids=new HashSet<Guid>();
   foreach(var item in new[]{
    (AccountingDiscoveryResource.SalesInvoices,AccountingDetailResource.Invoice,RehearsalKind.Invoice),
    (AccountingDiscoveryResource.Receipts,AccountingDetailResource.Receipt,RehearsalKind.Receipt),
    (AccountingDiscoveryResource.Payments,AccountingDetailResource.Payment,RehearsalKind.ExpensePayment)})
   {
    var root=await Read(item.Item1).ConfigureAwait(false);registers.Add(root);
    var parsed=FinancialPageParser.Parse(root,item.Item1,explicitUsd:true);
    if(!parsed.Success||parsed.Financial is not {} page||page.BusinessName!=expectedBusiness)throw new AcquisitionStop("IncompleteRecoveryRegister");
    foreach(var row in page.Rows)
    {
     if(!ids.Add(row.Key))throw new AcquisitionStop("DuplicateRecoveryIdentity");
     var detail=await Read(detail:item.Item2,key:row.Key).ConfigureAwait(false);
     var result=SyntheticWireReadback.Inspect(item.Item3,row.Key,target.MarkerKey,true,detail);
     if(result.Candidate==null)throw new AcquisitionStop(result.Outcome);
     candidates.Add(result.Candidate);
    }
   }
   return (new(target.MarkerKey,true,true,candidates.AsReadOnly()),registers.ToArray());
  }
  try{
   await Verify().ConfigureAwait(false);
   var first=await Sweep().ConfigureAwait(false);
   await Verify().ConfigureAwait(false);
   var second=await Sweep().ConfigureAwait(false);
   await Verify().ConfigureAwait(false);
   if(ct.IsCancellationRequested)return Stop("Cancelled");
   if(!first.Registers.Zip(second.Registers).All(pair=>JsonElement.DeepEquals(pair.First,pair.Second)))return Stop("RegistersChanged");
   return SyntheticRecoveryReview.Evaluate(target,first.Sweep,second.Sweep);
  }catch(AcquisitionStop e){return Stop(e.Outcome);}
 }

}
