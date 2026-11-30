using System.Text.Json;
using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;
public sealed partial class LocalPractice
{
 const string ScreeningDraftPrefix="ScreeningDraft:";
 sealed record ScreeningDraftBinding(string Snapshot,long? Review,long? Parties);
 sealed record ScreeningDraftEnvelope(ScreeningDraftBinding Binding,ConflictReviewInput Input);
 private ScreeningDraftBinding CurrentScreeningDraftBinding(SqliteConnection c,SqliteTransaction t,long id,int? proposalRevision)
 {
  if(proposalRevision.HasValue){var (_,snapshot)=DraftProposalSnapshot(c,t,id,proposalRevision.Value);return new(HashProposal(snapshot),Scalar(c,t,"SELECT id FROM proposal_conflict_current WHERE proposal_id=$p",("$p",id)) as long?,null);}
  var project=ProjectRow(c,t,id);return new(project.ProposalHash,CurrentConflict(c,t,id)?.Id,PartyRevision(c,t,id));
 }
 private long RequireScreeningDraftAccess(SqliteConnection c,SqliteTransaction t,int? revision)
 {
  if(revision.HasValue)return RequireProposalCompliance(c,t,true);
  var actor=Require(c,t,"Compliance.Record");Require(c,t,"Compliance.View");RequireProjectView(c,t);return actor;
 }
 private static ConflictReviewInput FreezeScreeningDraft(ConflictReviewInput input)
 {
  ArgumentNullException.ThrowIfNull(input);
  if(new[]{input.RestrictedJurisdiction,input.PublicDutyOverlap,input.PublicResources,input.OtherConflict}.Any(x=>x is not ("No" or "Yes" or "Unknown")))throw new ArgumentException("Invalid screening answer.");
  return input with{Jurisdiction=Validation.Text(input.Jurisdiction,300,"Jurisdiction"),Evidence=Validation.Text(input.Evidence,4000,"Review notes")};
 }
 public void SaveConflictScreeningDraft(long id,int? revision,long? expectedReview,long? expectedParties,ConflictReviewInput input)
 {
  input=FreezeScreeningDraft(input);
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireScreeningDraftAccess(c,t,revision);
  var binding=CurrentScreeningDraftBinding(c,t,id,revision);
  if(binding.Review!=expectedReview||binding.Parties!=expectedParties)throw new ArgumentException("Screening facts changed. Reopen before saving draft.");
  var action=ScreeningDraftPrefix+JsonSerializer.Serialize(new ScreeningDraftEnvelope(binding,input));
  if(action.Length>30000)throw new ArgumentException("Draft too large.");
  Audit(c,t,actor,action,revision.HasValue?"Proposal":"Project",id);t.Commit();
 }
 public ConflictReviewInput? ReadConflictScreeningDraft(long id,int? revision)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);var actor=RequireScreeningDraftAccess(c,t,revision);
  var binding=CurrentScreeningDraftBinding(c,t,id,revision);
  var action=Scalar(c,t,"SELECT action FROM audit_events WHERE entity=$e AND entity_id=$i AND actor_id=$a AND action LIKE 'ScreeningDraft:%' ORDER BY id DESC LIMIT 1",("$e",revision.HasValue?"Proposal":"Project"),("$i",id),("$a",actor)) as string;
  if(action==null)return null;if(action.Length>30000)throw new ArgumentException("Screening draft requires review.");
  var draft=JsonSerializer.Deserialize<ScreeningDraftEnvelope>(action[ScreeningDraftPrefix.Length..])??throw new ArgumentException("Invalid screening draft.");
  return draft.Binding==binding?FreezeScreeningDraft(draft.Input):null;
 }
}
