using Microsoft.Data.Sqlite;
namespace PracticeManager.Persistence;

public sealed partial class LocalPractice
{
 // Separate, explicit schema-50 qualification. Do not alter an installed
 // workspace at startup. Existing enhanced rules and schema-47 remain intact.
 internal const int FirmComplianceCandidateSchema=50;
 private static bool HasFirmComplianceCandidate(SqliteConnection c,SqliteTransaction t)
  =>Convert.ToInt64(Scalar(c,t,"PRAGMA user_version"))==FirmComplianceCandidateSchema;
 private static string FirmComplianceMode(SqliteConnection c,SqliteTransaction t)
 {
  if(!HasFirmComplianceCandidate(c,t))return "Enhanced";
  return (Scalar(c,t,"SELECT mode FROM firm_compliance_policy WHERE id=1") as string) switch
  {
   "Standard"=>"Standard","Enhanced"=>"Enhanced",_=>throw new InvalidOperationException("Firm compliance policy missing.")
  };
 }
 public string ReadFirmComplianceMode()
 {
  using var c=Open();using var t=c.BeginTransaction();RequireAuthenticatedSession(c,t);return FirmComplianceMode(c,t);
 }
 // Candidate is deliberately limited to newly initialized synthetic firms.
 // Existing firms cannot silently weaken an established policy or revive holds.
 internal void QualifyInitialFirmComplianceMode(string mode,bool confirmed)
 {
  if(IsProductionAcceptance)throw new InvalidOperationException("Installed-workspace migration requires separate qualification.");
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);Require(c,t,"Compliance.Policy");
  if(!confirmed||mode is not ("Standard" or "Enhanced"))throw new ArgumentException("Confirm the firm's screening policy.");
  if(Convert.ToInt64(Scalar(c,t,"PRAGMA user_version"))!=47||
     Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM proposals"))!=0||
     Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM jurisdiction_policy_events"))!=0)
   throw new ArgumentException("Initial policy selection requires an unused schema-47 firm.");
  Exec(c,t,@"CREATE TABLE firm_compliance_policy(id INTEGER PRIMARY KEY CHECK(id=1),mode TEXT NOT NULL CHECK(mode IN ('Standard','Enhanced')),recorded_by INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL)");
  Exec(c,t,"INSERT INTO firm_compliance_policy VALUES(1,$m,$a,$u)",("$m",mode),("$a",actor),("$u",UtcNow()));
  Exec(c,t,"CREATE TRIGGER firm_compliance_policy_immutable BEFORE UPDATE ON firm_compliance_policy BEGIN SELECT RAISE(ABORT,'Initial firm policy immutable'); END");
  Exec(c,t,"CREATE TRIGGER firm_compliance_policy_retained BEFORE DELETE ON firm_compliance_policy BEGIN SELECT RAISE(ABORT,'Initial firm policy retained'); END");
  Exec(c,t,"DROP TRIGGER proposal_conflict_issue_guard; DROP VIEW project_conflict_cleared; DROP VIEW project_conflict_current; DROP VIEW proposal_conflict_current");
  // Same immutable, explicit four-fact evidence is retained for both modes.
  // In Standard, a missing jurisdiction rule is permitted; any actual rule
  // must still be current and eligible. No explicit hold is waived.
  const string standard="(SELECT mode FROM firm_compliance_policy WHERE id=1)='Standard'";
  const string eligible="EXISTS(SELECT 1 FROM jurisdiction_policy_events j WHERE j.id=r.jurisdiction_event_id AND j.jurisdiction=r.jurisdiction COLLATE NOCASE AND j.decision='EligibleForScreening')";
  var clear=$"r.restricted_jurisdiction='No' AND r.public_duty_overlap='No' AND r.public_resources='No' AND r.other_conflict='No' AND ({eligible} OR ({standard} AND r.jurisdiction_event_id IS NULL))";
  foreach(var (prefix,key) in new[]{("proposal","proposal_id"),("project","project_id")})
   Exec(c,t,$"CREATE VIEW {prefix}_conflict_current AS SELECT r.*,CASE WHEN {clear} THEN 'Clear' ELSE 'Hold' END AS disposition FROM {prefix}_conflict_reviews r WHERE r.id=(SELECT max(x.id) FROM {prefix}_conflict_reviews x WHERE x.{key}=r.{key})");
  const string currentPolicy="r.jurisdiction_event_id IS (SELECT j.id FROM jurisdiction_policy_current j WHERE j.jurisdiction=r.jurisdiction COLLATE NOCASE)";
  Exec(c,t,$@"CREATE VIEW proposal_conflict_cleared AS SELECT s.id AS proposal_id,r.revision,r.snapshot_hash,r.id AS review_id FROM proposals s JOIN proposal_conflict_current r ON r.proposal_id=s.id AND r.revision=s.revision WHERE r.disposition='Clear' AND {currentPolicy}");
  Exec(c,t,@"CREATE TRIGGER proposal_conflict_issue_guard BEFORE UPDATE OF state ON proposals WHEN OLD.state='Draft' AND NEW.state='Issued' AND NOT EXISTS(SELECT 1 FROM proposal_conflict_cleared r WHERE r.proposal_id=OLD.id AND r.revision=OLD.revision AND r.snapshot_hash=NEW.snapshot_hash) BEGIN SELECT RAISE(ABORT,'Current proposal conflict review required'); END");
  Exec(c,t,$@"CREATE VIEW project_conflict_cleared AS SELECT p.id AS project_id,r.id AS review_id FROM projects p JOIN engagements e ON e.id=p.engagement_id JOIN proposals s ON s.id=e.proposal_id JOIN project_conflict_current r ON r.project_id=p.id AND r.proposal_hash=s.snapshot_hash JOIN project_party_evidence_revision v ON v.project_id=p.id AND v.revision=r.party_revision WHERE r.disposition='Clear' AND s.state='Accepted' AND {currentPolicy} AND NOT EXISTS(SELECT 1 FROM project_parties a LEFT JOIN party_declaration_current d ON d.party_id=a.id WHERE a.project_id=p.id AND NOT EXISTS(SELECT 1 FROM project_party_retirements x WHERE x.party_id=a.id) AND ((NOT ({standard}) AND a.role IN ('Architect','Designer','Contractor') AND coalesce(d.current_status,'Missing')!='ReviewedNoConflict') OR (d.id IS NOT NULL AND d.current_status!='ReviewedNoConflict')))");
  Audit(c,t,actor,"InitializeFirmCompliance"+mode,"Firm",1);
  Exec(c,t,"PRAGMA user_version=50");
  using(var fk=Command(c,t,"PRAGMA foreign_key_check"))using(var rows=fk.ExecuteReader()){if(rows.Read())throw new InvalidOperationException("Compliance candidate foreign key failure.");}
  t.Commit();
 }
}
