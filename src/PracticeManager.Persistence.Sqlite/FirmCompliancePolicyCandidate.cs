using Microsoft.Data.Sqlite;
namespace PracticeManager.Persistence;

public sealed partial class LocalPractice
{
 // Separate, explicit schema-50 qualification. Do not alter an installed
 // workspace at startup. Existing enhanced rules and schema-47 remain intact.
 internal const int FirmComplianceCandidateSchema=50;
 private static bool HasFirmComplianceCandidate(SqliteConnection c,SqliteTransaction t)
 {
  var schema=Convert.ToInt64(Scalar(c,t,"PRAGMA user_version"));
  if(schema==FirmComplianceCandidateSchema)return true;
  if(schema is not (51 or 52 or 53 or 54))return false;
  var application=Convert.ToInt64(Scalar(c,t,"PRAGMA application_id"));
  if(application!=0&&(schema is not (53 or 54)||application!=ProductionWorkspaceIdentityCandidate.ApplicationId))throw new ArgumentException("Unexpected firm policy workspace identity.");
  var table=Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM sqlite_schema WHERE type='table' AND name='firm_compliance_policy'"));
  var events=Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM audit_events WHERE entity='Firm' AND entity_id=1 AND action IN ('InitializeFirmComplianceStandard','InitializeFirmComplianceEnhanced')"));
  if(table==0&&events==0)return false;
  if(table!=1||events!=1)throw new ArgumentException("Migrated firm policy evidence requires review.");
  _=VerifyFirmComplianceLayout(c,t);
  return true;
 }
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
 public (string Mode,int Schema,string Source) ReadFirmComplianceStatus()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireAdministration(c,t);
  var schema=Convert.ToInt32(Scalar(c,t,"PRAGMA user_version"));
  if(HasFirmComplianceCandidate(c,t))return(VerifyFirmComplianceLayout(c,t),schema,"Explicit initial company policy");
  if(schema is 47 or 48 or 49 or 51 or 52 or 53 or 54)return("Enhanced",schema,"Legacy default — no explicit mode selection stored");
  throw new ArgumentException("Company compliance schema requires review.");
 }
 // Candidate is deliberately limited to newly initialized synthetic firms.
 // Existing firms cannot silently weaken an established policy or revive holds.
 internal void QualifyInitialFirmComplianceMode(string mode,bool confirmed)
 {
  if(IsProductionAcceptance)throw new InvalidOperationException("Installed-workspace migration requires separate qualification.");
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);Require(c,t,"Compliance.Policy");
  if(!confirmed)throw new ArgumentException("Confirm the firm's screening policy.");
  InitializeFirmCompliance(c,t,actor,mode);t.Commit();
 }
 private static void InitializeFirmCompliance(SqliteConnection c,SqliteTransaction t,long actor,string mode,bool fresh53=false,bool fresh54=false,bool configured54=false)
 {
  if(mode is not ("Standard" or "Enhanced"))throw new ArgumentException("Select Standard or Enhanced screening.");
  if(Convert.ToInt64(Scalar(c,t,"PRAGMA user_version"))!=(fresh54?54:fresh53?53:47)||
     ((fresh53||fresh54)&&(Convert.ToInt64(Scalar(c,t,"PRAGMA application_id"))!=(fresh54&&!configured54?0:ProductionWorkspaceIdentityCandidate.ApplicationId)||Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM sqlite_schema WHERE name='firm_compliance_policy'"))!=0||Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM audit_events WHERE entity='Firm' AND entity_id=1 AND action IN ('InitializeFirmComplianceStandard','InitializeFirmComplianceEnhanced')"))!=0))||
     Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM proposals"))!=0||
     Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM jurisdiction_policy_events"))!=0)
   throw new ArgumentException("Initial policy selection requires an unused schema-47 firm.");
  Exec(c,t,"DROP TRIGGER proposal_conflict_issue_guard; DROP VIEW project_conflict_cleared; DROP VIEW project_conflict_current; DROP VIEW proposal_conflict_current");
  foreach(var (name,sql) in FirmComplianceObjects())
  {
   Exec(c,t,sql);
   if(name=="firm_compliance_policy")Exec(c,t,"INSERT INTO firm_compliance_policy VALUES(1,$m,$a,$u)",("$m",mode),("$a",actor),("$u",UtcNow()));
  }
  Audit(c,t,actor,"InitializeFirmCompliance"+mode,"Firm",1);
  if(!fresh53&&!fresh54)Exec(c,t,"PRAGMA user_version=50");
  using(var fk=Command(c,t,"PRAGMA foreign_key_check"))using(var rows=fk.ExecuteReader()){if(rows.Read())throw new InvalidOperationException("Compliance candidate foreign key failure.");}
  VerifyFirmComplianceLayout(c,t);
 }
 private static IEnumerable<(string Name,string Sql)> FirmComplianceObjects()
 {
  yield return ("firm_compliance_policy",@"CREATE TABLE firm_compliance_policy(id INTEGER PRIMARY KEY CHECK(id=1),mode TEXT NOT NULL CHECK(mode IN ('Standard','Enhanced')),recorded_by INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL)");
  yield return ("firm_compliance_policy_immutable","CREATE TRIGGER firm_compliance_policy_immutable BEFORE UPDATE ON firm_compliance_policy BEGIN SELECT RAISE(ABORT,'Initial firm policy immutable'); END");
  yield return ("firm_compliance_policy_retained","CREATE TRIGGER firm_compliance_policy_retained BEFORE DELETE ON firm_compliance_policy BEGIN SELECT RAISE(ABORT,'Initial firm policy retained'); END");
  // Same immutable, explicit four-fact evidence is retained for both modes.
  // In Standard, a missing jurisdiction rule is permitted; any actual rule
  // must still be current and eligible. No explicit hold is waived.
  const string standard="(SELECT mode FROM firm_compliance_policy WHERE id=1)='Standard'";
  const string eligible="EXISTS(SELECT 1 FROM jurisdiction_policy_events j WHERE j.id=r.jurisdiction_event_id AND j.jurisdiction=r.jurisdiction COLLATE NOCASE AND j.decision='EligibleForScreening')";
  var clear=$"r.restricted_jurisdiction='No' AND r.public_duty_overlap='No' AND r.public_resources='No' AND r.other_conflict='No' AND ({eligible} OR ({standard} AND r.jurisdiction_event_id IS NULL))";
  foreach(var (prefix,key) in new[]{("proposal","proposal_id"),("project","project_id")})
   yield return ($"{prefix}_conflict_current",$"CREATE VIEW {prefix}_conflict_current AS SELECT r.*,CASE WHEN {clear} THEN 'Clear' ELSE 'Hold' END AS disposition FROM {prefix}_conflict_reviews r WHERE r.id=(SELECT max(x.id) FROM {prefix}_conflict_reviews x WHERE x.{key}=r.{key})");
  const string currentPolicy="r.jurisdiction_event_id IS (SELECT j.id FROM jurisdiction_policy_current j WHERE j.jurisdiction=r.jurisdiction COLLATE NOCASE)";
  yield return ("proposal_conflict_cleared",$@"CREATE VIEW proposal_conflict_cleared AS SELECT s.id AS proposal_id,r.revision,r.snapshot_hash,r.id AS review_id FROM proposals s JOIN proposal_conflict_current r ON r.proposal_id=s.id AND r.revision=s.revision WHERE r.disposition='Clear' AND {currentPolicy}");
  yield return ("proposal_conflict_issue_guard",@"CREATE TRIGGER proposal_conflict_issue_guard BEFORE UPDATE OF state ON proposals WHEN OLD.state='Draft' AND NEW.state='Issued' AND NOT EXISTS(SELECT 1 FROM proposal_conflict_cleared r WHERE r.proposal_id=OLD.id AND r.revision=OLD.revision AND r.snapshot_hash=NEW.snapshot_hash) BEGIN SELECT RAISE(ABORT,'Current proposal conflict review required'); END");
  yield return ("project_conflict_cleared",$@"CREATE VIEW project_conflict_cleared AS SELECT p.id AS project_id,r.id AS review_id FROM projects p JOIN engagements e ON e.id=p.engagement_id JOIN proposals s ON s.id=e.proposal_id JOIN project_conflict_current r ON r.project_id=p.id AND r.proposal_hash=s.snapshot_hash JOIN project_party_evidence_revision v ON v.project_id=p.id AND v.revision=r.party_revision WHERE r.disposition='Clear' AND s.state='Accepted' AND {currentPolicy} AND NOT EXISTS(SELECT 1 FROM project_parties a LEFT JOIN party_declaration_current d ON d.party_id=a.id WHERE a.project_id=p.id AND NOT EXISTS(SELECT 1 FROM project_party_retirements x WHERE x.party_id=a.id) AND ((NOT ({standard}) AND a.role IN ('Architect','Designer','Contractor') AND coalesce(d.current_status,'Missing')!='ReviewedNoConflict') OR (d.id IS NOT NULL AND d.current_status!='ReviewedNoConflict')))");
 }
 internal static string VerifyFirmComplianceLayout(SqliteConnection c,SqliteTransaction? t)
 {
  var schema=Convert.ToInt64(Scalar(c,t,"PRAGMA user_version"));
  if(schema!=FirmComplianceCandidateSchema&&(schema is not (51 or 52 or 53 or 54)||(Convert.ToInt64(Scalar(c,t,"PRAGMA application_id"))!=0&&(schema is not (53 or 54)||Convert.ToInt64(Scalar(c,t,"PRAGMA application_id")) is not (ProductionWorkspaceIdentityCandidate.ApplicationId or ProductionWorkspaceIdentityCandidate.RecoveryApplicationId)))))throw new ArgumentException("Expected firm compliance schema.");
  foreach(var (name,sql) in FirmComplianceObjects())
   if(Scalar(c,t,"SELECT sql FROM sqlite_schema WHERE name=$n",("$n",name)) is not string actual||actual!=sql)
    throw new ArgumentException("Firm compliance policy layout requires review.");
  if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM firm_compliance_policy"))!=1||
     Scalar(c,t,"SELECT mode FROM firm_compliance_policy WHERE id=1") is not string mode||mode is not ("Standard" or "Enhanced")||
     Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM audit_events WHERE entity='Firm' AND entity_id=1 AND action IN ('InitializeFirmComplianceStandard','InitializeFirmComplianceEnhanced')"))!=1||
     Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM audit_events WHERE entity='Firm' AND entity_id=1 AND action=$a",("$a","InitializeFirmCompliance"+mode)))!=1)
   throw new ArgumentException("Firm compliance policy evidence requires review.");
  return mode;
 }
}
