using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed record ProposalIntakeInput(long ClientId,string Title,string? Site=null,string? Description=null,decimal? Fee=null);
internal sealed record ProposalIntakeRow(long Id,string Number,long ClientId,string Title,string Site,string Description,decimal? Fee,int Revision,string State,string? SnapshotHash);
public sealed record IssuedProposalRevision(int Revision,string Snapshot,string Hash,string IssuedUtc,string Reason);
public sealed partial class LocalPractice
{
 public bool SupportsProposalIntake
 {
  get
  {
   using var c=Open();using var t=c.BeginTransaction(deferred:true);
   if(Convert.ToInt64(Scalar(c,t,"PRAGMA user_version"))==54){if(productionFixtureLayout!=null&&!qualifiedSchema54)return false;RequireProposalIntakeCandidate(c,t);return true;}
   if((productionFixtureLayout!=null&&!qualifiedSchema53)||Convert.ToInt64(Scalar(c,t,"PRAGMA user_version"))!=ProposalIntakeMigrationCandidate.Version)return false;
   RequireProposalIntakeCandidate(c,t);return true;
  }
 }
 void RequireProposalIntakeCandidate(SqliteConnection c,SqliteTransaction t)
 {
  if(Convert.ToInt64(Scalar(c,t,"PRAGMA user_version"))==54){RequireWeeklyDraftCandidate(c,t);ProposalIntakeMigrationCandidate.Verify(c,t,qualifiedSchema54?ProductionWorkspaceIdentityCandidate.ApplicationId:0,true);return;}
  if(productionFixtureLayout!=null&&!qualifiedSchema53)throw new UnauthorizedAccessException("Qualified proposal intake workspace required.");
  ProposalIntakeMigrationCandidate.Verify(c,t,qualifiedSchema53?ProductionWorkspaceIdentityCandidate.ApplicationId:0);
 }
 static (string Title,string Site,string Description,long? Cents) ValidateIntake(ProposalIntakeInput input)
 {
  if(input.Fee.HasValue&&(input.Fee.Value<0||input.Fee.Value>9999999999.99m||decimal.Round(input.Fee.Value,2)!=input.Fee.Value))throw new ArgumentException("Fee must be a nonnegative USD amount in cents, or unspecified.");
  return(Validation.Text(input.Title,200,"Project name",true),Validation.Text(input.Site??"",300,"Project address"),Validation.Text(input.Description??"",20000,"Description"),input.Fee.HasValue?decimal.ToInt64(input.Fee.Value*100m):null);
 }
 public long CreateProposalIntakeCandidate(ProposalIntakeInput input)
 {
  var p=ValidateIntake(input);
  using var c=Open();using var t=c.BeginTransaction(deferred:false);RequireProposalIntakeCandidate(c,t);var actor=Require(c,t,"Engagements.Edit");Require(c,t,"Engagements.View");Require(c,t,"Clients.View");ActiveClient(c,t,input.ClientId);
  var number=NextAnnualEngagementNumber(c,t,"Proposal",DateTime.Today.Year);
  Exec(c,t,"INSERT INTO proposals(proposal_no,client_id,title,site,scope,fee_cents,revision,state,created_by,created_utc) VALUES($n,$c,$title,$site,$scope,$fee,1,'Draft',$a,$u)",("$n",number),("$c",input.ClientId),("$title",p.Title),("$site",p.Site),("$scope",p.Description),("$fee",p.Cents),("$a",actor),("$u",UtcNow()));
  var id=Last(c,t);Audit(c,t,actor,"Create","Proposal",id);t.Commit();return id;
 }
 public void EditProposalIntakeCandidate(long id,int revision,ProposalIntakeInput input)
 {
  var p=ValidateIntake(input);
  using var c=Open();using var t=c.BeginTransaction(deferred:false);RequireProposalIntakeCandidate(c,t);var actor=Require(c,t,"Engagements.Edit");Require(c,t,"Engagements.View");Require(c,t,"Clients.View");ActiveClient(c,t,input.ClientId);
  if(Exec(c,t,"UPDATE proposals SET title=$title,site=$site,scope=$scope,fee_cents=$fee,revision=revision+1 WHERE id=$i AND client_id=$c AND state='Draft' AND revision=$r",("$title",p.Title),("$site",p.Site),("$scope",p.Description),("$fee",p.Cents),("$i",id),("$c",input.ClientId),("$r",revision))!=1)throw new ArgumentException("Current draft required. Reload.");
  Audit(c,t,actor,"Update","Proposal",id);t.Commit();
 }
 internal ProposalIntakeRow ReadProposalIntakeCandidate(long id)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireProposalIntakeCandidate(c,t);Require(c,t,"Engagements.View");Require(c,t,"Clients.View");
  using var q=Command(c,t,"SELECT id,proposal_no,client_id,title,site,scope,fee_cents,revision,state,snapshot_hash FROM proposals WHERE id=$i",("$i",id));using var r=q.ExecuteReader();
  if(!r.Read())throw new ArgumentException("Proposal unavailable.");
  return new(r.GetInt64(0),r.GetString(1),r.GetInt64(2),r.GetString(3),r.GetString(4),r.GetString(5),r.IsDBNull(6)?null:r.GetInt64(6)/100m,r.GetInt32(7),r.GetString(8),r.IsDBNull(9)?null:r.GetString(9));
 }
 public int BeginProposalNegotiationCandidate(long id,int revision,string expectedHash,string reason)
 {
  var note=Validation.Text(reason,1000,"Revision reason",true);
  using var c=Open();using var t=c.BeginTransaction(deferred:false);RequireProposalIntakeCandidate(c,t);var actor=Require(c,t,"Engagements.Edit");Require(c,t,"Engagements.View");Require(c,t,"Clients.View");
  string snapshot;
  using(var q=Command(c,t,"SELECT snapshot FROM proposals WHERE id=$i AND state='Issued' AND revision=$r AND snapshot_hash=$h",("$i",id),("$r",revision),("$h",expectedHash)))snapshot=q.ExecuteScalar() as string??throw new ArgumentException("Exact issued revision required.");
  if(HashProposal(snapshot)!=expectedHash)throw new ArgumentException("Issued revision integrity requires review.");
  if(Exec(c,t,@"INSERT INTO proposal_issued_revisions(proposal_id,revision,snapshot,snapshot_hash,issued_by,issued_utc,actor_id,reason) SELECT id,revision,snapshot,snapshot_hash,issued_by,issued_utc,$a,$n FROM proposals WHERE id=$i AND state='Issued' AND revision=$r AND snapshot_hash=$h",("$a",actor),("$n",note),("$i",id),("$r",revision),("$h",expectedHash))!=1)throw new ArgumentException("Proposal changed.");
  if(Exec(c,t,"UPDATE proposals SET state='Draft',revision=revision+1,snapshot=NULL,snapshot_hash=NULL,issued_by=NULL,issued_utc=NULL WHERE id=$i AND revision=$r AND state='Issued'",("$i",id),("$r",revision))!=1)throw new InvalidOperationException("Proposal changed.");
  Audit(c,t,actor,"BeginNegotiatedProposalRevision","Proposal",id);t.Commit();return checked(revision+1);
 }
 public IReadOnlyList<IssuedProposalRevision> ReadProposalRevisionHistoryCandidate(long id)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireProposalIntakeCandidate(c,t);Require(c,t,"Engagements.View");Require(c,t,"Clients.View");
  using var q=Command(c,t,"SELECT revision,snapshot,snapshot_hash,issued_utc,reason FROM proposal_issued_revisions WHERE proposal_id=$i ORDER BY revision LIMIT 501",("$i",id));using var r=q.ExecuteReader();var rows=new List<IssuedProposalRevision>();
  while(r.Read()){if(rows.Count>=500||HashProposal(r.GetString(1))!=r.GetString(2))throw new ArgumentException("Proposal revision history requires review.");rows.Add(new(r.GetInt32(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4)));}
  return rows.AsReadOnly();
 }
}
