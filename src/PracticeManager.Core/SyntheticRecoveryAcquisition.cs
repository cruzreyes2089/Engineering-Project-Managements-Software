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
}
