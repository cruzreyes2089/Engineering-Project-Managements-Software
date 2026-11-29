using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;
public sealed record ConflictReview(long Id,string Jurisdiction,string RestrictedJurisdiction,string PublicDutyOverlap,string PublicResources,string OtherConflict,string Evidence,string Disposition,string ReviewedUtc,long? JurisdictionPolicyEventId=null,long? ReviewerId=null,long PartyEvidenceRevision=0);
public sealed record AcceptedScreeningConfirmation(long ReviewId,long? PolicyEventId,long PartyRevision,string Jurisdiction,string Evidence);
public sealed record ConflictReviewInput(string Jurisdiction,string RestrictedJurisdiction,string PublicDutyOverlap,string PublicResources,string OtherConflict,string Evidence);
public sealed partial class LocalPractice
{
 private static bool ConflictCleared(SqliteConnection c,SqliteTransaction t,long project)=>Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM project_conflict_cleared WHERE project_id=$p",("$p",project)))==1;
 private static ConflictReview? CurrentConflict(SqliteConnection c,SqliteTransaction t,long project)
 {
  using var q=Command(c,t,"SELECT id,jurisdiction,restricted_jurisdiction,public_duty_overlap,public_resources,other_conflict,evidence,disposition,reviewed_utc,jurisdiction_event_id,reviewed_by,party_revision FROM project_conflict_current WHERE project_id=$p",("$p",project));using var r=q.ExecuteReader();
  return r.Read()?new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetString(6),r.GetString(7),r.GetString(8),r.IsDBNull(9)?null:r.GetInt64(9),r.GetInt64(10),r.GetInt64(11)):null;
 }
 public string ReadProjectConflictStatus(long project)
 {
  using var c=Open();using var t=c.BeginTransaction();RequireProjectView(c,t);ProjectRow(c,t,project);
  return ConflictCleared(c,t,project)?"Clear":CurrentConflict(c,t,project)==null?"NotReviewed":"Hold";
 }
 // Read exact accepted proposal's current clear screening for prefill only.
 // No new approval; project facts and parties still require confirmation.
 public ConflictReviewInput? ReadAcceptedProposalScreening(long project)
 {
  using var c=Open();using var t=c.BeginTransaction();RequireProjectView(c,t);Require(c,t,"Compliance.View");var p=ProjectRow(c,t,project);
  using var q=Command(c,t,@"SELECT r.jurisdiction,r.restricted_jurisdiction,r.public_duty_overlap,r.public_resources,r.other_conflict,r.evidence FROM projects p JOIN engagements e ON e.id=p.engagement_id JOIN proposals s ON s.id=e.proposal_id JOIN proposal_conflict_current r ON r.proposal_id=s.id AND r.revision=s.revision AND r.snapshot_hash=s.snapshot_hash WHERE p.id=$p AND s.snapshot_hash=$h AND r.disposition='Clear' AND r.jurisdiction_event_id IS (SELECT id FROM jurisdiction_policy_current WHERE jurisdiction=r.jurisdiction COLLATE NOCASE) AND (r.jurisdiction_event_id IS NOT NULL OR $standard=1)",("$p",project),("$h",p.ProposalHash),("$standard",FirmComplianceMode(c,t)=="Standard"?1:0));
  using var reader=q.ExecuteReader();return reader.Read()?new(reader.GetString(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.GetString(4),"Prior proposal screening: "+reader.GetString(5)):null;
 }
 // A short confirmation is offered only for a current, exact prior proposal
 // review and a project with no previous screening and no participant changes.
 // A Hold or new project party requires the full existing workflow.
 public AcceptedScreeningConfirmation? ReadInitialScreeningConfirmation(long project)
 {
  using var c=Open();using var t=c.BeginTransaction();RequireProjectView(c,t);Require(c,t,"Compliance.View");var p=ProjectRow(c,t,project);
  return InitialScreeningConfirmation(c,t,project,p);
 }
 private static AcceptedScreeningConfirmation? InitialScreeningConfirmation(SqliteConnection c,SqliteTransaction t,long project,HandoffRow p)
 {
  if(p.State!="Pending"||CurrentConflict(c,t,project)!=null||PartyRevision(c,t,project)!=0)return null;
  using var q=Command(c,t,@"SELECT r.id,r.jurisdiction_event_id,r.jurisdiction,r.evidence FROM projects p JOIN engagements e ON e.id=p.engagement_id JOIN proposals s ON s.id=e.proposal_id JOIN proposal_conflict_current r ON r.proposal_id=s.id AND r.revision=s.revision AND r.snapshot_hash=s.snapshot_hash WHERE p.id=$p AND s.snapshot_hash=$h AND s.state='Accepted' AND r.disposition='Clear' AND r.jurisdiction_event_id IS (SELECT id FROM jurisdiction_policy_current WHERE jurisdiction=r.jurisdiction COLLATE NOCASE) AND (r.jurisdiction_event_id IS NOT NULL OR $standard=1)",("$p",project),("$h",p.ProposalHash),("$standard",FirmComplianceMode(c,t)=="Standard"?1:0));
  using var reader=q.ExecuteReader();return reader.Read()?new(reader.GetInt64(0),reader.IsDBNull(1)?null:reader.GetInt64(1),0,reader.GetString(2),reader.GetString(3)):null;
 }
 public string ConfirmInitialProjectScreening(long project,AcceptedScreeningConfirmation expected,bool unchangedFactsConfirmed)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=Require(c,t,"Compliance.Record");Require(c,t,"Compliance.View");RequireProjectView(c,t);var p=ProjectRow(c,t,project);
  if(!unchangedFactsConfirmed)throw new ArgumentException("Confirm all prior screening answers remain accurate and project participants have not introduced conflicts.");
  var current=InitialScreeningConfirmation(c,t,project,p);
  if(current==null||current!=expected)throw new ArgumentException("Prior screening, jurisdiction policy or participants changed. Refresh or use detailed review.");
  var evidence="Manager confirmed all four prior proposal screening answers remain No, project facts are unchanged, and known participants introduce no new conflict. Proposal review #"+current.ReviewId+"; policy event "+(current.PolicyEventId.HasValue?"#"+current.PolicyEventId.Value:"not required under Standard policy")+".";
  Exec(c,t,"INSERT INTO project_conflict_reviews(project_id,proposal_hash,jurisdiction,restricted_jurisdiction,public_duty_overlap,public_resources,other_conflict,evidence,reviewed_by,reviewed_utc,jurisdiction_event_id,party_revision) VALUES($p,$h,$j,'No','No','No','No',$e,$a,$u,$jv,$pv)",("$p",project),("$h",p.ProposalHash),("$j",current.Jurisdiction),("$e",evidence),("$a",actor),("$u",UtcNow()),("$jv",current.PolicyEventId),("$pv",current.PartyRevision));
  var disposition=ConflictCleared(c,t,project)?"Clear":"Hold";
  Audit(c,t,actor,"Conflict"+disposition,"Project",project);t.Commit();return disposition;
 }
 public IReadOnlyList<ConflictReview> ReadConflictHistory(long project)
 {
  using var c=Open();using var t=c.BeginTransaction();RequireProjectView(c,t);Require(c,t,"Compliance.View");ProjectRow(c,t,project);
  using var q=Command(c,t,@"SELECT id,jurisdiction,restricted_jurisdiction,public_duty_overlap,public_resources,other_conflict,evidence,CASE WHEN restricted_jurisdiction='No' AND public_duty_overlap='No' AND public_resources='No' AND other_conflict='No' AND (EXISTS(SELECT 1 FROM jurisdiction_policy_events j WHERE j.id=project_conflict_reviews.jurisdiction_event_id AND j.jurisdiction=project_conflict_reviews.jurisdiction COLLATE NOCASE AND j.decision='EligibleForScreening') OR ($standard=1 AND jurisdiction_event_id IS NULL)) THEN 'Clear' ELSE 'Hold' END,reviewed_utc,jurisdiction_event_id,reviewed_by,party_revision FROM project_conflict_reviews WHERE project_id=$p ORDER BY id DESC LIMIT 501",("$p",project),("$standard",FirmComplianceMode(c,t)=="Standard"?1:0));using var r=q.ExecuteReader();var rows=new List<ConflictReview>();while(r.Read()){if(rows.Count==500)throw new ArgumentException("Conflict history exceeds development limit.");rows.Add(new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetString(6),r.GetString(7),r.GetString(8),r.IsDBNull(9)?null:r.GetInt64(9),r.GetInt64(10),r.GetInt64(11)));}return rows.AsReadOnly();
 }
 public ConflictReview RecordConflictReview(long project,long? expectedReview,ConflictReviewInput input,bool confirmed,long? expectedPartyRevision=null)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=Require(c,t,"Compliance.Record");Require(c,t,"Compliance.View");RequireProjectView(c,t);var p=ProjectRow(c,t,project);
  var partyRevision=PartyRevision(c,t,project);
  if((expectedPartyRevision.HasValue||partyRevision!=0)&&expectedPartyRevision!=partyRevision)throw new ArgumentException("Party evidence changed or has not been reviewed. Refresh.");
  if(!confirmed)throw new ArgumentException("Explicit review of current facts required.");
  if(CurrentConflict(c,t,project)?.Id!=expectedReview)throw new ArgumentException("Conflict review changed. Refresh.");
  if(new[]{input.RestrictedJurisdiction,input.PublicDutyOverlap,input.PublicResources,input.OtherConflict}.Any(x=>x is not ("No" or "Yes" or "Unknown")))throw new ArgumentException("Answer every screening question.");
  var jurisdiction=JurisdictionName(input.Jurisdiction);var evidence=Validation.Text(input.Evidence,4000,"Review evidence",true);
  Exec(c,t,"INSERT INTO project_conflict_reviews(project_id,proposal_hash,jurisdiction,restricted_jurisdiction,public_duty_overlap,public_resources,other_conflict,evidence,reviewed_by,reviewed_utc,jurisdiction_event_id,party_revision) VALUES($p,$h,$j,$r,$d,$s,$o,$e,$a,$u,$jv,$pv)",("$p",project),("$h",p.ProposalHash),("$j",jurisdiction),("$r",input.RestrictedJurisdiction),("$d",input.PublicDutyOverlap),("$s",input.PublicResources),("$o",input.OtherConflict),("$e",evidence),("$a",actor),("$u",UtcNow()),("$jv",JurisdictionEvent(c,t,jurisdiction)),("$pv",partyRevision));
  var next=CurrentConflict(c,t,project)!;var disposition=ConflictCleared(c,t,project)?"Clear":"Hold";Audit(c,t,actor,"Conflict"+disposition,"Project",project);t.Commit();return next with{Disposition=disposition};
 }
}
