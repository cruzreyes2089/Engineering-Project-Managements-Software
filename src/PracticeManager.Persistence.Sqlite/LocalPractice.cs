using Microsoft.Data.Sqlite;
using System.Diagnostics;
using PracticeManager.Core;
namespace PracticeManager.Persistence;
// Local development edition. No caller-supplied user identity or role; recheck active grants in every transaction.
public sealed partial class LocalPractice
{
 readonly DevelopmentWorkspace? integratedWorkspace;readonly string? integratedProfile;
 readonly string? configuredAcceptanceRoot;readonly bool qualifiedSchema54;readonly bool qualifiedSchema53; readonly ProductionStorageBoundary? productionFixtureLayout; readonly string? productionFixtureIdentity;
 readonly string connectionString; readonly bool budgetAcceptance; readonly bool documentAcceptance; long? userId; DateTimeOffset expires; long sessionGeneration; long sessionCredentialRevision; long sessionStarted; long sessionLastActivity;
 static readonly string[] Grants=["Clients.View","Clients.Edit","Contacts.View","Contacts.Edit","Accounting.Connection.Test","Accounting.Connection.Manage","Accounting.Customers.Map","Accounting.Identity.Manage","Accounting.Directory.Sync","Accounting.Posting.Rehearse","Accounting.Posting.RehearseApprove","Accounting.WireDraft.Prepare","Accounting.WireDraft.Approve","Accounting.WireDraft.Rehearse","Engagements.View","Engagements.Edit","Engagements.Issue","Engagements.Accept","Projects.View","Agreements.Record","Agreements.View","Projects.Authorize","Projects.Setup","Administration.Manage","Employees.View","Employees.Edit","Projects.Plan","Work.Own","Work.Review","Billing.Classify","Documents.View","Documents.Record","Documents.Restricted","QA.View","QA.Edit","QA.Close","Scope.Authorize","Billing.Rates","Billing.Invoices.View","Billing.Invoices.Edit","Billing.Invoices.Approve","Billing.Invoices.Export","Reports.Operations","Reports.Financial","Administration.RecoveryCopy","Compliance.View","Compliance.Record","Compliance.Policy","Engagements.Export","Administration.LegacyCrmImport","Projects.Closeout","Work.Correct","HistoricalProjects.View","Administration.HistoricalProjectImport"];
 public LocalPractice(string path):this(path,false){}
 // Existing-only fixture entry point. Not reachable from desktop startup.
 internal static LocalPractice OpenProductionFixture(ProductionStorageBoundary layout,string expectedIdentity)
 {
  if(ProductionWorkspaceIdentityCandidate.VerifyExisting(layout)!=expectedIdentity)
   throw new ArgumentException("Unexpected production fixture identity.");
  return new LocalPractice(layout,expectedIdentity);
 }
 internal static LocalPractice ReopenProductionFixture(string localAppData,string expectedIdentity)
  =>OpenProductionFixture(ProductionWorkspaceIdentityCandidate.ReadStoredLayout(localAppData,expectedIdentity),expectedIdentity);
 internal static LocalPractice OpenQualifiedUpgradeFixture(ProductionStorageBoundary layout,string expectedIdentity)
 {
  if(ProductionWorkspaceIdentityCandidate.VerifyExisting(layout,true)!=expectedIdentity)throw new ArgumentException("Unexpected qualified upgrade identity.");
  return new LocalPractice(layout,expectedIdentity,true);
 }
 // Isolated schema-54 fixture route. Installed startup uses the separate release-bound opener.
 internal static LocalPractice OpenQualifiedSchema54Fixture(ProductionStorageBoundary layout,string expectedIdentity,string? acceptanceRoot=null)
 {
  if(ProductionWorkspaceIdentityCandidate.VerifyExisting(layout,false,true)!=expectedIdentity)throw new ArgumentException("Unexpected schema-54 qualification identity.");
  return new LocalPractice(layout,expectedIdentity,false,true,acceptanceRoot);
 }
 internal bool IsReleaseBoundSchema54 { get; }
 public bool UsesInstalledReadOnlyAccounting=>IsReleaseBoundSchema54;
 // Explicit capability allowlist: all unlisted accounting permissions remain denied.
 private static bool IsInstalledReadOnlyAccountingPermission(string permission)=>permission is "Accounting.Connection.Test" or "Accounting.Connection.Manage" or "Accounting.Identity.Manage" or "Accounting.Customers.Map";
 internal static LocalPractice OpenReleaseBoundSchema54(ProductionStorageBoundary layout,string expectedIdentity,InstalledReleaseAuthorization.Binding launch)
 {
  FreshSchema54Workspace.Verify(layout.DataRoot,expectedIdentity,launch);
  if(ProductionWorkspaceIdentityCandidate.VerifyExisting(layout,false,true)!=expectedIdentity)throw new ArgumentException("Unexpected installed schema-54 identity.");
  return new LocalPractice(layout,expectedIdentity,false,true,releaseBoundSchema54:true);
 }
 private LocalPractice(ProductionStorageBoundary layout,string expectedIdentity,bool qualified=false,bool schema54=false,string? acceptanceRoot=null,bool releaseBoundSchema54=false)
 {
  if(releaseBoundSchema54&&(!schema54||qualified||acceptanceRoot!=null))throw new ArgumentException("Invalid release-bound workspace mode.");
  IsReleaseBoundSchema54=releaseBoundSchema54;
  qualifiedSchema53=qualified;qualifiedSchema54=schema54;configuredAcceptanceRoot=acceptanceRoot;
  productionFixtureLayout=layout;productionFixtureIdentity=expectedIdentity;
  connectionString=new SqliteConnectionStringBuilder{DataSource=layout.DatabasePath,ForeignKeys=true,DefaultTimeout=10,Pooling=false,Mode=SqliteOpenMode.ReadWrite}.ToString();
  using var c=Open();
  if((qualified||schema54)&&Convert.ToInt64(Scalar(c,null,"PRAGMA user_version"))!=(schema54?54:53))throw new ArgumentException("Exact upgraded schema required.");
 }
 // The desktop calls this only for a resolver-identified new default DEV
 // directory. Reserve the database name exclusively before SQLite opens it.
 public static LocalPractice InitializeDefaultDevelopmentWorkspace(string localAppData,DevelopmentWorkspace workspace)
 {
  if(workspace.IsAcceptance)throw new ArgumentException("Default development workspace required.");
  var root=LocalStoragePath.DirectoryPath(localAppData);
  var folder=LocalStoragePath.DirectoryPath(Path.Combine(root,"CRC Practice Manager DEV"));
  var path=LocalStoragePath.FilePath(Path.Combine(folder,"practice-dev.db"),mustExist:false,mustBeNew:true,rejectSidecars:true);
  if(workspace.DatabasePath!=path||OperatingSystem.IsWindows()&&!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(folder))throw new ArgumentException("New development workspace identity or permissions changed.");
  using(var reserve=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
  if(OperatingSystem.IsWindows()&&!WorkspaceConfidentiality.HasWorkspaceFileAcl(path))throw new ArgumentException("New development database permissions require review.");
  return new LocalPractice(path,false,existingOnly:true);
 }
 // Candidate initializer is called only by the isolated production identity
 // fixture. Existing public development entry points cannot adopt its result.
 internal static void InitializeReservedProductionFixture(string path)
 {
  var full=LocalStoragePath.FilePath(path,mustExist:true,rejectSidecars:true);
  if(new FileInfo(full).Length!=0||!OperatingSystem.IsWindows()||
     !WorkspaceConfidentiality.HasWorkspaceFileAcl(full))
   throw new ArgumentException("Protected blank reserved fixture required.");
  _=new LocalPractice(full,false,existingOnly:true);
 }
 public static LocalPractice ReopenDevelopmentWorkspace(string localAppData,DevelopmentWorkspace workspace)
 {
  if(workspace.IsBudgetAcceptance||workspace.IsDocumentAcceptance||workspace.IsIntegratedAcceptance)throw new ArgumentException("Use the exact synthetic acceptance opener.");
  var current=workspace.RevalidateExisting(localAppData);
  return new LocalPractice(current.DatabasePath,false,existingOnly:true,currentOnly:true);
 }
 private LocalPractice(string path,bool budgetAcceptance,bool documentAcceptance=false,bool existingOnly=false,bool currentOnly=false){this.budgetAcceptance=budgetAcceptance;this.documentAcceptance=documentAcceptance;path=Path.GetFullPath(path);if(existingOnly)LocalStoragePath.FilePath(path,mustExist:true);else Directory.CreateDirectory(Path.GetDirectoryName(path)!);var builder=new SqliteConnectionStringBuilder{DataSource=path,ForeignKeys=true,DefaultTimeout=10,Pooling=false,Mode=existingOnly?SqliteOpenMode.ReadWrite:SqliteOpenMode.ReadWriteCreate};connectionString=builder.ToString();using var c=Open();using var t=c.BeginTransaction(deferred:false);if(Convert.ToInt64(Scalar(c,t,"PRAGMA application_id"))==0x43524350)throw new InvalidOperationException("Production identity candidate cannot be opened by the development application.");var version=Convert.ToInt64(Scalar(c,t,"PRAGMA user_version"));if(currentOnly&&version!=(documentAcceptance?49:budgetAcceptance?48:47))throw new InvalidOperationException("Existing workspace schema requires separate upgrade review.");if(version==0){if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM sqlite_master WHERE name NOT LIKE 'sqlite_%'"))!=0)throw new InvalidOperationException("Unknown database; refusing initialization.");using var stream=typeof(LocalPractice).Assembly.GetManifestResourceStream("PracticeManager.schema.sql")!;using var reader=new StreamReader(stream);Exec(c,t,reader.ReadToEnd());version=1;}if(version==1){UpgradeToV2(c,t);version=2;}if(version==2){UpgradeToV3(c,t);version=3;}if(version==3){UpgradeToV4(c,t);version=4;}if(version==4){UpgradeToV5(c,t);version=5;}if(version==5){UpgradeToV6(c,t);version=6;}if(version==6){UpgradeToV7(c,t);version=7;}if(version==7){UpgradeToV8(c,t);version=8;}if(version==8){UpgradeToV9(c,t);version=9;}if(version==9){UpgradeToV10(c,t);version=10;}if(version==10){UpgradeToV11(c,t);version=11;}if(version==11){UpgradeToV12(c,t);version=12;}if(version==12){UpgradeToV13(c,t);version=13;}if(version==13){UpgradeToV14(c,t);version=14;}if(version==14){UpgradeToV15(c,t);version=15;}if(version==15){UpgradeToV16(c,t);version=16;}if(version==16){UpgradeToV17(c,t);version=17;}if(version==17){UpgradeToV18(c,t);version=18;}if(version==18){UpgradeToV19(c,t);version=19;}if(version==19){UpgradeToV20(c,t);version=20;}if(version==20){UpgradeToV21(c,t);version=21;}if(version==21){UpgradeToV22(c,t);version=22;}if(version==22){UpgradeToV23(c,t);version=23;}if(version==23){UpgradeToV24(c,t);version=24;}if(version==24){UpgradeToV25(c,t);version=25;}if(version==25){UpgradeToV26(c,t);version=26;}if(version==26){UpgradeToV27(c,t);version=27;}if(version==27){UpgradeToV28(c,t);version=28;}if(version==28){UpgradeToV29(c,t);version=29;}if(version==29){UpgradeToV30(c,t);version=30;}if(version==30){UpgradeToV31(c,t);version=31;}if(version==31){UpgradeToV32(c,t);version=32;}if(version==32){UpgradeToV33(c,t);version=33;}if(version==33){UpgradeToV34(c,t);version=34;}if(version==34){UpgradeToV35(c,t);version=35;}if(version==35){UpgradeToV36(c,t);version=36;}if(version==36){UpgradeToV37(c,t);version=37;}if(version==37){UpgradeToV38(c,t);version=38;}if(version==38){UpgradeToV39(c,t);version=39;}if(version==39){UpgradeToV40(c,t);version=40;}if(version==40){UpgradeToV41(c,t);version=41;}if(version==41){UpgradeToV42(c,t);version=42;}if(version==42){UpgradeToV43(c,t);version=43;}if(version==43){UpgradeToV44(c,t);version=44;}if(version==44){UpgradeToV45(c,t);version=45;}if(version==45){UpgradeToV46(c,t);version=46;}if(version==46){UpgradeToV47(c,t);version=47;}if(version==49&&documentAcceptance){EffortBudgetMigrationCandidate.VerifyLayout(c,t);_=EffortBudgetStore.VerifyDatabase(c,t);DocumentRegisterMigrationCandidate.VerifyLayout(c,t);_=DocumentRegisterVerification.Verify(c,t);}else if(version==48&&budgetAcceptance&&!documentAcceptance){EffortBudgetMigrationCandidate.VerifyLayout(c,t);_=EffortBudgetStore.VerifyDatabase(c,t);}else if(version!=47)throw new InvalidOperationException("Unsupported schema version.");if((budgetAcceptance||documentAcceptance)&&version==47&&Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM firms"))!=0)throw new InvalidOperationException("Initialized schema 47 cannot be implicitly upgraded in budget acceptance.");t.Commit();builder.Mode=SqliteOpenMode.ReadWrite;connectionString=builder.ToString();}
 static void UpgradeToV2(SqliteConnection c,SqliteTransaction t)
 {
  foreach(var grant in new[]{"Accounting.Connection.Test","Accounting.Connection.Manage"})
  {
   Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES($p)",("$p",grant));
   Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,$p,1 FROM roles WHERE name='Administrator'",("$p",grant));
  }
  Exec(c,t,"PRAGMA user_version=2");
 }
 static void UpgradeToV3(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"CREATE TABLE accounting_profiles(user_id INTEGER PRIMARY KEY REFERENCES users(id) ON DELETE CASCADE, endpoint TEXT NOT NULL, protected_value BLOB NOT NULL CHECK(length(protected_value)>0), last_success_utc TEXT NOT NULL, revision TEXT NOT NULL)");
  Exec(c,t,"PRAGMA user_version=3");
 }
 static void UpgradeToV4(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES('Accounting.Customers.Map')");
  Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,'Accounting.Customers.Map',1 FROM roles WHERE name='Administrator'");
  Exec(c,t,"CREATE TABLE accounting_link_scopes(user_id INTEGER NOT NULL REFERENCES users(id),revision TEXT NOT NULL,business_name TEXT NOT NULL CHECK(length(trim(business_name))>0),PRIMARY KEY(user_id,revision))");
  Exec(c,t,"CREATE TABLE accounting_customer_links(user_id INTEGER NOT NULL,revision TEXT NOT NULL,client_id INTEGER NOT NULL REFERENCES clients(id) ON DELETE RESTRICT,customer_key TEXT NOT NULL,PRIMARY KEY(user_id,revision,client_id),UNIQUE(user_id,revision,customer_key),FOREIGN KEY(user_id,revision) REFERENCES accounting_link_scopes(user_id,revision))");
  Exec(c,t,"PRAGMA user_version=4");
 }
 static void UpgradeToV5(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES('Accounting.Identity.Manage')");
  Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,'Accounting.Identity.Manage',1 FROM roles WHERE name='Administrator'");
  Exec(c,t,"CREATE TABLE accounting_business_marker(id INTEGER PRIMARY KEY CHECK(id=1),marker_key TEXT NOT NULL, bound_utc TEXT NOT NULL)");
  Exec(c,t,"PRAGMA user_version=5");
 }
 static void UpgradeToV6(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES('Accounting.Directory.Sync')");
  Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,'Accounting.Directory.Sync',1 FROM roles WHERE name='Administrator'");
  Exec(c,t,"CREATE TABLE accounting_directory_scopes(user_id INTEGER NOT NULL REFERENCES users(id),revision TEXT NOT NULL,marker_key TEXT NOT NULL,business_name TEXT NOT NULL,synced_utc TEXT NOT NULL,PRIMARY KEY(user_id,revision))");
  Exec(c,t,"CREATE TABLE accounting_customer_directory(user_id INTEGER NOT NULL,revision TEXT NOT NULL,customer_key TEXT NOT NULL,name TEXT NOT NULL,status TEXT NOT NULL,present INTEGER NOT NULL CHECK(present IN (0,1)),PRIMARY KEY(user_id,revision,customer_key),FOREIGN KEY(user_id,revision) REFERENCES accounting_directory_scopes(user_id,revision))");
  Exec(c,t,"CREATE TABLE accounting_account_roles(user_id INTEGER NOT NULL,revision TEXT NOT NULL,role TEXT NOT NULL CHECK(role IN ('ServiceIncome','OfficeExpense')),account_key TEXT NOT NULL,account_name TEXT NOT NULL,account_code TEXT,PRIMARY KEY(user_id,revision,role),UNIQUE(user_id,revision,account_key),FOREIGN KEY(user_id,revision) REFERENCES accounting_directory_scopes(user_id,revision))");
  Exec(c,t,"PRAGMA user_version=6");
 }
 static void UpgradeToV7(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES('Accounting.Posting.Rehearse')");
  Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,'Accounting.Posting.Rehearse',1 FROM roles WHERE name='Administrator'");
  // Rehearsal history is deliberately independent of user, endpoint, token and profile revision.
  Exec(c,t,"CREATE TABLE accounting_posting_rehearsals(id INTEGER PRIMARY KEY,source_key TEXT NOT NULL UNIQUE CHECK(length(source_key)=36),marker_key TEXT NOT NULL CHECK(length(marker_key)=36),kind TEXT NOT NULL CHECK(kind IN ('Invoice','Receipt')),payload_hash TEXT NOT NULL CHECK(length(payload_hash)=64),state TEXT NOT NULL CHECK(state IN ('Reserved','InFlight','Uncertain','SimulatedConfirmed','Cancelled')),attempt_key TEXT UNIQUE,simulated_external_key TEXT UNIQUE,created_by INTEGER NOT NULL REFERENCES users(id),updated_by INTEGER NOT NULL REFERENCES users(id),created_utc TEXT NOT NULL,updated_utc TEXT NOT NULL,CHECK((state IN ('Reserved','Cancelled') AND attempt_key IS NULL AND simulated_external_key IS NULL) OR (state IN ('InFlight','Uncertain') AND attempt_key IS NOT NULL AND simulated_external_key IS NULL) OR (state='SimulatedConfirmed' AND attempt_key IS NOT NULL AND simulated_external_key IS NOT NULL)))");
  Exec(c,t,"CREATE TABLE accounting_lifecycle_hold(id INTEGER PRIMARY KEY CHECK(id=1),reason TEXT NOT NULL CHECK(reason IN ('Clone','Restore','SuspectedIdentityChange')),declared_by INTEGER NOT NULL REFERENCES users(id),declared_utc TEXT NOT NULL)");
  Exec(c,t,"PRAGMA user_version=7");
 }
 static void UpgradeToV8(SqliteConnection c,SqliteTransaction t)
 {
  // All v7 identities, fingerprints, states, attempts, actor IDs and timestamps survive.
  // No grants are reset; lifecycle hold remains in its original table.
  Exec(c,t,"CREATE TABLE accounting_posting_rehearsals_v8(id INTEGER PRIMARY KEY,source_key TEXT NOT NULL UNIQUE CHECK(length(source_key)=36),marker_key TEXT NOT NULL CHECK(length(marker_key)=36),kind TEXT NOT NULL CHECK(kind IN ('Invoice','Receipt','ExpensePayment')),payload_hash TEXT NOT NULL CHECK(length(payload_hash)=64),state TEXT NOT NULL CHECK(state IN ('Reserved','InFlight','Uncertain','SimulatedConfirmed','Cancelled')),attempt_key TEXT UNIQUE,simulated_external_key TEXT UNIQUE,created_by INTEGER NOT NULL REFERENCES users(id),updated_by INTEGER NOT NULL REFERENCES users(id),created_utc TEXT NOT NULL,updated_utc TEXT NOT NULL,CHECK((state IN ('Reserved','Cancelled') AND attempt_key IS NULL AND simulated_external_key IS NULL) OR (state IN ('InFlight','Uncertain') AND attempt_key IS NOT NULL AND simulated_external_key IS NULL) OR (state='SimulatedConfirmed' AND attempt_key IS NOT NULL AND simulated_external_key IS NOT NULL)))");
  Exec(c,t,"INSERT INTO accounting_posting_rehearsals_v8(id,source_key,marker_key,kind,payload_hash,state,attempt_key,simulated_external_key,created_by,updated_by,created_utc,updated_utc) SELECT id,source_key,marker_key,kind,payload_hash,state,attempt_key,simulated_external_key,created_by,updated_by,created_utc,updated_utc FROM accounting_posting_rehearsals");
  if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM accounting_posting_rehearsals_v8"))!=Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM accounting_posting_rehearsals")))throw new InvalidOperationException("Rehearsal migration count mismatch.");
  Exec(c,t,"DROP TABLE accounting_posting_rehearsals");
  Exec(c,t,"ALTER TABLE accounting_posting_rehearsals_v8 RENAME TO accounting_posting_rehearsals");
  Exec(c,t,"PRAGMA user_version=8");
 }
 static void UpgradeToV9(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES('Accounting.Posting.RehearseApprove')");
  Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,'Accounting.Posting.RehearseApprove',1 FROM roles WHERE name='Administrator'");
  // Historical reservations remain unapproved. No retroactive approvals or state resets.
  Exec(c,t,"CREATE TABLE accounting_rehearsal_approvals(rehearsal_id INTEGER PRIMARY KEY REFERENCES accounting_posting_rehearsals(id) ON DELETE RESTRICT,marker_key TEXT NOT NULL CHECK(length(marker_key)=36),payload_hash TEXT NOT NULL CHECK(length(payload_hash)=64),approved_by INTEGER NOT NULL REFERENCES users(id),approved_utc TEXT NOT NULL)");
  Exec(c,t,"PRAGMA user_version=9");
 }
 static void UpgradeToV10(SqliteConnection c,SqliteTransaction t)
 {
  foreach(var grant in new[]{"Accounting.WireDraft.Prepare","Accounting.WireDraft.Approve"})
  {
   Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES($p)",("$p",grant));
   Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,$p,1 FROM roles WHERE name='Administrator'",("$p",grant));
  }
  // Full-wire drafts never promote legacy rehearsal rows or reuse their approval.
  Exec(c,t,"CREATE TABLE accounting_wire_drafts(id INTEGER PRIMARY KEY,source_key TEXT NOT NULL UNIQUE CHECK(length(source_key)=36),marker_key TEXT NOT NULL CHECK(length(marker_key)=36),kind TEXT NOT NULL CHECK(kind IN ('Invoice','Receipt','ExpensePayment')),reference TEXT NOT NULL UNIQUE CHECK(length(reference)=40),intent_json TEXT NOT NULL CHECK(length(intent_json) BETWEEN 1 AND 8192),wire_json TEXT NOT NULL CHECK(length(wire_json) BETWEEN 1 AND 8192),payload_hash TEXT NOT NULL CHECK(length(payload_hash)=64),state TEXT NOT NULL CHECK(state IN ('Draft','Approved','Cancelled')),created_by INTEGER NOT NULL REFERENCES users(id),created_utc TEXT NOT NULL,approved_by INTEGER REFERENCES users(id),approved_utc TEXT,cancelled_by INTEGER REFERENCES users(id),cancelled_utc TEXT,CHECK((approved_by IS NULL)=(approved_utc IS NULL)),CHECK((cancelled_by IS NULL)=(cancelled_utc IS NULL)),CHECK((state='Draft' AND approved_by IS NULL AND cancelled_by IS NULL) OR (state='Approved' AND approved_by IS NOT NULL AND cancelled_by IS NULL) OR (state='Cancelled' AND cancelled_by IS NOT NULL)))");
  Exec(c,t,"CREATE TRIGGER wire_draft_no_legacy_collision BEFORE INSERT ON accounting_wire_drafts WHEN EXISTS(SELECT 1 FROM accounting_posting_rehearsals WHERE source_key=NEW.source_key) BEGIN SELECT RAISE(ABORT,'Legacy operation collision'); END");
  Exec(c,t,"CREATE TRIGGER legacy_no_wire_draft_collision BEFORE INSERT ON accounting_posting_rehearsals WHEN EXISTS(SELECT 1 FROM accounting_wire_drafts WHERE source_key=NEW.source_key) BEGIN SELECT RAISE(ABORT,'Full-wire operation collision'); END");
  Exec(c,t,"CREATE TRIGGER wire_draft_immutable_payload BEFORE UPDATE OF id,source_key,marker_key,kind,reference,intent_json,wire_json,payload_hash,created_by,created_utc ON accounting_wire_drafts BEGIN SELECT RAISE(ABORT,'Immutable wire draft'); END");
  Exec(c,t,"CREATE TRIGGER wire_draft_no_delete BEFORE DELETE ON accounting_wire_drafts BEGIN SELECT RAISE(ABORT,'Wire draft history retained'); END");
  Exec(c,t,"CREATE TRIGGER wire_draft_state_guard BEFORE UPDATE OF state,approved_by,approved_utc,cancelled_by,cancelled_utc ON accounting_wire_drafts WHEN NOT ((OLD.state='Draft' AND NEW.state='Approved') OR (OLD.state IN ('Draft','Approved') AND NEW.state='Cancelled' AND NEW.approved_by IS OLD.approved_by AND NEW.approved_utc IS OLD.approved_utc)) BEGIN SELECT RAISE(ABORT,'Invalid wire draft transition'); END");
  Exec(c,t,"PRAGMA user_version=10");
 }
 static void UpgradeToV11(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES('Accounting.WireDraft.Rehearse')");
  Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,'Accounting.WireDraft.Rehearse',1 FROM roles WHERE name='Administrator'");
  Exec(c,t,"CREATE TABLE accounting_wire_attempts(id INTEGER PRIMARY KEY,draft_id INTEGER NOT NULL UNIQUE REFERENCES accounting_wire_drafts(id) ON DELETE RESTRICT,attempt_key TEXT NOT NULL UNIQUE CHECK(length(attempt_key)=36),state TEXT NOT NULL CHECK(state IN ('Reserved','Witnessed','Uncertain','ConfirmationForReview','ReviewedSimulation')),reason TEXT NOT NULL,created_by INTEGER NOT NULL REFERENCES users(id),created_utc TEXT NOT NULL,updated_by INTEGER NOT NULL REFERENCES users(id),updated_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE TRIGGER wire_attempt_no_delete BEFORE DELETE ON accounting_wire_attempts BEGIN SELECT RAISE(ABORT,'Wire attempt history retained'); END");
  Exec(c,t,"CREATE TRIGGER wire_attempt_immutable BEFORE UPDATE OF id,draft_id,attempt_key,created_by,created_utc ON accounting_wire_attempts BEGIN SELECT RAISE(ABORT,'Immutable attempt'); END");
  Exec(c,t,"CREATE TRIGGER wire_attempt_state_guard BEFORE UPDATE ON accounting_wire_attempts WHEN NOT ((OLD.state='Reserved' AND NEW.state IN ('Witnessed','Uncertain')) OR (OLD.state='Witnessed' AND NEW.state IN ('Uncertain','ConfirmationForReview')) OR (OLD.state='ConfirmationForReview' AND NEW.state='ReviewedSimulation')) BEGIN SELECT RAISE(ABORT,'Invalid attempt transition'); END");
  Exec(c,t,"CREATE TRIGGER wire_attempt_no_cancel BEFORE UPDATE OF state ON accounting_wire_drafts WHEN EXISTS(SELECT 1 FROM accounting_wire_attempts WHERE draft_id=OLD.id) BEGIN SELECT RAISE(ABORT,'Attempted draft retained'); END");
  Exec(c,t,"PRAGMA user_version=11");
 }
 static void UpgradeToV12(SqliteConnection c,SqliteTransaction t)
 {
  foreach(var grant in new[]{"Engagements.View","Engagements.Edit","Engagements.Issue","Engagements.Accept","Projects.View"}){
   Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES($p)",("$p",grant));
   Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,$p,1 FROM roles WHERE name='Administrator'",("$p",grant));
  }
  Exec(c,t,"INSERT OR IGNORE INTO sequences(name,next_value) VALUES('Proposal',1),('Project',1)");
  Exec(c,t,@"CREATE TABLE proposals(id INTEGER PRIMARY KEY,proposal_no TEXT NOT NULL UNIQUE,client_id INTEGER NOT NULL REFERENCES clients(id) ON DELETE RESTRICT,title TEXT NOT NULL CHECK(length(trim(title)) BETWEEN 1 AND 200),site TEXT NOT NULL CHECK(length(trim(site)) BETWEEN 1 AND 300),scope TEXT NOT NULL CHECK(length(trim(scope)) BETWEEN 1 AND 20000),fee_cents INTEGER NOT NULL CHECK(fee_cents BETWEEN 0 AND 999999999999),revision INTEGER NOT NULL CHECK(revision>=1),state TEXT NOT NULL CHECK(state IN ('Draft','Issued','Accepted','Rejected')),snapshot TEXT,snapshot_hash TEXT,created_by INTEGER NOT NULL REFERENCES users(id),created_utc TEXT NOT NULL,issued_by INTEGER REFERENCES users(id),issued_utc TEXT,decision_by INTEGER REFERENCES users(id),decision_utc TEXT,decision_note TEXT,CHECK((state='Draft' AND snapshot IS NULL AND snapshot_hash IS NULL AND issued_by IS NULL AND issued_utc IS NULL AND decision_by IS NULL AND decision_utc IS NULL AND decision_note IS NULL) OR (state='Issued' AND snapshot IS NOT NULL AND length(snapshot_hash)=64 AND issued_by IS NOT NULL AND issued_utc IS NOT NULL AND decision_by IS NULL AND decision_utc IS NULL AND decision_note IS NULL) OR (state IN ('Accepted','Rejected') AND snapshot IS NOT NULL AND length(snapshot_hash)=64 AND issued_by IS NOT NULL AND issued_utc IS NOT NULL AND decision_by IS NOT NULL AND decision_utc IS NOT NULL AND length(trim(decision_note)) BETWEEN 1 AND 1000)))");
  Exec(c,t,"CREATE TABLE engagements(id INTEGER PRIMARY KEY,proposal_id INTEGER NOT NULL UNIQUE REFERENCES proposals(id) ON DELETE RESTRICT,created_by INTEGER NOT NULL REFERENCES users(id),created_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE TABLE projects(id INTEGER PRIMARY KEY,project_no TEXT NOT NULL UNIQUE,engagement_id INTEGER NOT NULL UNIQUE REFERENCES engagements(id) ON DELETE RESTRICT,state TEXT NOT NULL CHECK(state='Pending'),setup_state TEXT NOT NULL CHECK(setup_state IN ('NotStarted','InProgress','Complete')),created_by INTEGER NOT NULL REFERENCES users(id),created_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE TRIGGER proposal_no_delete BEFORE DELETE ON proposals BEGIN SELECT RAISE(ABORT,'Proposal history retained'); END");
  Exec(c,t,"CREATE TRIGGER proposal_identity_immutable BEFORE UPDATE OF id,proposal_no,client_id,created_by,created_utc ON proposals BEGIN SELECT RAISE(ABORT,'Proposal identity immutable'); END");
  Exec(c,t,"CREATE TRIGGER proposal_frozen BEFORE UPDATE OF title,site,scope,fee_cents,revision,snapshot,snapshot_hash,issued_by,issued_utc ON proposals WHEN OLD.state!='Draft' BEGIN SELECT RAISE(ABORT,'Issued proposal immutable'); END");
  Exec(c,t,"CREATE TRIGGER proposal_state_guard BEFORE UPDATE ON proposals WHEN NOT ((OLD.state='Draft' AND NEW.state IN ('Draft','Issued')) OR (OLD.state='Issued' AND NEW.state IN ('Accepted','Rejected'))) BEGIN SELECT RAISE(ABORT,'Invalid proposal transition'); END");
  Exec(c,t,"CREATE TRIGGER engagement_accepted_only BEFORE INSERT ON engagements WHEN NOT EXISTS(SELECT 1 FROM proposals WHERE id=NEW.proposal_id AND state='Accepted') BEGIN SELECT RAISE(ABORT,'Accepted proposal required'); END");
  Exec(c,t,"CREATE TRIGGER engagement_no_delete BEFORE DELETE ON engagements BEGIN SELECT RAISE(ABORT,'Engagement retained'); END");
  Exec(c,t,"CREATE TRIGGER engagement_immutable BEFORE UPDATE ON engagements BEGIN SELECT RAISE(ABORT,'Engagement immutable'); END");
  Exec(c,t,"CREATE TRIGGER project_no_delete BEFORE DELETE ON projects BEGIN SELECT RAISE(ABORT,'Project retained'); END");
  Exec(c,t,"CREATE TRIGGER project_identity_immutable BEFORE UPDATE OF id,project_no,engagement_id,created_by,created_utc ON projects BEGIN SELECT RAISE(ABORT,'Project identity immutable'); END");
  Exec(c,t,"PRAGMA user_version=12");
 }
 static void UpgradeToV13(SqliteConnection c,SqliteTransaction t)
 {
  foreach(var grant in new[]{"Agreements.Record","Agreements.View","Projects.Authorize","Projects.Setup"}){
   Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES($p)",("$p",grant));
   Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,$p,1 FROM roles WHERE name='Administrator'",("$p",grant));
  }
  // Rebuild the previously Pending-only table before adding new foreign keys.
  Exec(c,t,"DROP TRIGGER project_no_delete; DROP TRIGGER project_identity_immutable; ALTER TABLE projects RENAME TO projects_v12");
  Exec(c,t,"CREATE TABLE projects(id INTEGER PRIMARY KEY,project_no TEXT NOT NULL UNIQUE,engagement_id INTEGER NOT NULL UNIQUE REFERENCES engagements(id) ON DELETE RESTRICT,state TEXT NOT NULL CHECK(state IN ('Pending','Active')),setup_state TEXT NOT NULL CHECK(setup_state IN ('NotStarted','InProgress','Complete')),created_by INTEGER NOT NULL REFERENCES users(id),created_utc TEXT NOT NULL)");
  Exec(c,t,"INSERT INTO projects SELECT * FROM projects_v12; DROP TABLE projects_v12");
  Exec(c,t,"CREATE TRIGGER project_no_delete BEFORE DELETE ON projects BEGIN SELECT RAISE(ABORT,'Project retained'); END");
  Exec(c,t,"CREATE TRIGGER project_identity_immutable BEFORE UPDATE OF id,project_no,engagement_id,created_by,created_utc ON projects BEGIN SELECT RAISE(ABORT,'Project identity immutable'); END");
  Exec(c,t,@"CREATE TABLE project_agreements(id INTEGER PRIMARY KEY,project_id INTEGER NOT NULL REFERENCES projects(id) ON DELETE RESTRICT,issued_hash TEXT NOT NULL CHECK(length(issued_hash)=64),file_name TEXT NOT NULL CHECK(length(file_name) BETWEEN 1 AND 180),pdf_bytes BLOB NOT NULL CHECK(length(pdf_bytes) BETWEEN 8 AND 10485760),pdf_hash TEXT NOT NULL CHECK(length(pdf_hash)=64),review_note TEXT NOT NULL CHECK(length(trim(review_note)) BETWEEN 1 AND 1000),recorded_by INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL,UNIQUE(project_id,pdf_hash))");
  Exec(c,t,"CREATE TABLE project_start_authorizations(project_id INTEGER PRIMARY KEY REFERENCES projects(id) ON DELETE RESTRICT,agreement_id INTEGER NOT NULL UNIQUE REFERENCES project_agreements(id) ON DELETE RESTRICT,authorization_note TEXT NOT NULL CHECK(length(trim(authorization_note)) BETWEEN 1 AND 1000),authorized_by INTEGER NOT NULL REFERENCES users(id),authorized_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE TABLE project_setup_items(project_id INTEGER NOT NULL REFERENCES projects(id) ON DELETE RESTRICT,item TEXT NOT NULL CHECK(item IN ('ScopeReviewed','ConflictReviewed','ProjectContacts','DeliveryPlan')),complete INTEGER NOT NULL CHECK(complete IN (0,1)),note TEXT NOT NULL CHECK(length(trim(note)) BETWEEN 1 AND 1000),updated_by INTEGER NOT NULL REFERENCES users(id),updated_utc TEXT NOT NULL,PRIMARY KEY(project_id,item))");
  foreach(var table in new[]{"project_agreements","project_start_authorizations"}){
   Exec(c,t,$"CREATE TRIGGER {table}_no_delete BEFORE DELETE ON {table} BEGIN SELECT RAISE(ABORT,'Evidence retained'); END");
   Exec(c,t,$"CREATE TRIGGER {table}_immutable BEFORE UPDATE ON {table} BEGIN SELECT RAISE(ABORT,'Evidence immutable'); END");
  }
  Exec(c,t,"CREATE TRIGGER agreement_pending_only BEFORE INSERT ON project_agreements WHEN NOT EXISTS(SELECT 1 FROM projects p JOIN engagements e ON e.id=p.engagement_id JOIN proposals s ON s.id=e.proposal_id WHERE p.id=NEW.project_id AND p.state='Pending' AND s.state='Accepted' AND s.snapshot_hash=NEW.issued_hash) BEGIN SELECT RAISE(ABORT,'Pending accepted proposal required'); END");
  Exec(c,t,"CREATE TRIGGER start_authorization_current BEFORE INSERT ON project_start_authorizations WHEN NOT EXISTS(SELECT 1 FROM projects p JOIN project_agreements a ON a.project_id=p.id WHERE p.id=NEW.project_id AND p.state='Pending' AND a.id=NEW.agreement_id AND a.id=(SELECT max(id) FROM project_agreements WHERE project_id=p.id)) BEGIN SELECT RAISE(ABORT,'Current agreement required'); END");
  Exec(c,t,"CREATE TRIGGER project_pending_insert BEFORE INSERT ON projects WHEN NEW.state!='Pending' BEGIN SELECT RAISE(ABORT,'Pending creation required'); END");
  Exec(c,t,"CREATE TRIGGER project_start_guard BEFORE UPDATE OF state ON projects WHEN NOT (OLD.state='Pending' AND NEW.state='Active' AND EXISTS(SELECT 1 FROM project_start_authorizations WHERE project_id=OLD.id)) BEGIN SELECT RAISE(ABORT,'Explicit authorization required'); END");
  Exec(c,t,"CREATE TRIGGER setup_no_delete BEFORE DELETE ON project_setup_items BEGIN SELECT RAISE(ABORT,'Setup history retained'); END");
  Exec(c,t,"CREATE TRIGGER setup_identity_immutable BEFORE UPDATE OF project_id,item ON project_setup_items BEGIN SELECT RAISE(ABORT,'Setup identity immutable'); END");
  Exec(c,t,"PRAGMA user_version=13");
 }
 static void UpgradeToV14(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"ALTER TABLE users ADD COLUMN credential_revision INTEGER NOT NULL DEFAULT 1 CHECK(credential_revision>=1)");
  foreach(var grant in new[]{"Administration.Manage","Employees.View","Employees.Edit"}){
   Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES($p)",("$p",grant));
   Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,$p,1 FROM roles WHERE name='Administrator'",("$p",grant));
  }
  // Do not seed non-administrator access implicitly, including on migration.
  Exec(c,t,"INSERT OR IGNORE INTO roles(name) SELECT 'Engineer' WHERE EXISTS(SELECT 1 FROM roles WHERE name='Administrator'); INSERT OR IGNORE INTO roles(name) SELECT 'Administrative' WHERE EXISTS(SELECT 1 FROM roles WHERE name='Administrator'); INSERT OR IGNORE INTO roles(name) SELECT 'Project Manager' WHERE EXISTS(SELECT 1 FROM roles WHERE name='Administrator'); INSERT OR IGNORE INTO roles(name) SELECT 'Financial / Accounting' WHERE EXISTS(SELECT 1 FROM roles WHERE name='Administrator')");
  Exec(c,t,"INSERT OR IGNORE INTO sequences(name,next_value) VALUES('Employee',1)");
  Exec(c,t,"CREATE TABLE employees(id INTEGER PRIMARY KEY,employee_no TEXT NOT NULL UNIQUE,user_id INTEGER UNIQUE REFERENCES users(id) ON DELETE RESTRICT,first_name TEXT NOT NULL CHECK(length(trim(first_name)) BETWEEN 1 AND 60),last_name TEXT NOT NULL CHECK(length(trim(last_name)) BETWEEN 1 AND 60),email TEXT NOT NULL,title TEXT NOT NULL,active INTEGER NOT NULL CHECK(active IN(0,1)),revision INTEGER NOT NULL CHECK(revision>=1),created_by INTEGER NOT NULL REFERENCES users(id),created_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE TABLE employee_licenses(id INTEGER PRIMARY KEY,employee_id INTEGER NOT NULL REFERENCES employees(id) ON DELETE RESTRICT,jurisdiction TEXT NOT NULL,license_type TEXT NOT NULL,license_number TEXT NOT NULL,expires_on TEXT NOT NULL CHECK(length(expires_on)=10),revision INTEGER NOT NULL CHECK(revision>=1),UNIQUE(employee_id,jurisdiction,license_type,license_number))");
  Exec(c,t,"CREATE TRIGGER employee_identity_immutable BEFORE UPDATE OF id,employee_no,user_id,created_by,created_utc ON employees BEGIN SELECT RAISE(ABORT,'Employee identity immutable'); END");
  Exec(c,t,"CREATE TRIGGER employee_no_delete BEFORE DELETE ON employees BEGIN SELECT RAISE(ABORT,'Employee retained'); END");
  Exec(c,t,"CREATE TRIGGER employee_license_identity_immutable BEFORE UPDATE OF id,employee_id,jurisdiction,license_type,license_number ON employee_licenses BEGIN SELECT RAISE(ABORT,'License identity immutable'); END");
  Exec(c,t,"CREATE TRIGGER employee_license_no_delete BEFORE DELETE ON employee_licenses BEGIN SELECT RAISE(ABORT,'License retained'); END");
  Exec(c,t,"PRAGMA user_version=14");
 }
 static void UpgradeToV15(SqliteConnection c,SqliteTransaction t)
 {
  foreach(var grant in new[]{"Projects.Plan","Work.Own"}){
   Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES($p)",("$p",grant));
   Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,$p,1 FROM roles WHERE name='Administrator'",("$p",grant));
  }
  Exec(c,t,"CREATE TABLE project_phases(id INTEGER PRIMARY KEY,project_id INTEGER NOT NULL REFERENCES projects(id) ON DELETE RESTRICT,name TEXT NOT NULL CHECK(length(trim(name)) BETWEEN 1 AND 120),start_on TEXT NOT NULL CHECK(length(start_on)=10),end_on TEXT NOT NULL CHECK(length(end_on)=10 AND end_on>=start_on),revision INTEGER NOT NULL CHECK(revision>=1),UNIQUE(project_id,name))");
  Exec(c,t,"CREATE TABLE project_tasks(id INTEGER PRIMARY KEY,phase_id INTEGER NOT NULL REFERENCES project_phases(id) ON DELETE RESTRICT,employee_id INTEGER NOT NULL REFERENCES employees(id) ON DELETE RESTRICT,title TEXT NOT NULL CHECK(length(trim(title)) BETWEEN 1 AND 200),start_on TEXT NOT NULL CHECK(length(start_on)=10),end_on TEXT NOT NULL CHECK(length(end_on)=10 AND end_on>=start_on),estimate_minutes INTEGER NOT NULL CHECK(estimate_minutes BETWEEN 1 AND 600000),state TEXT NOT NULL CHECK(state IN ('Planned','InProgress','Completed')),revision INTEGER NOT NULL CHECK(revision>=1))");
  Exec(c,t,"CREATE INDEX ix_tasks_employee_dates ON project_tasks(employee_id,start_on,end_on)");
  Exec(c,t,"CREATE TRIGGER phase_no_delete BEFORE DELETE ON project_phases BEGIN SELECT RAISE(ABORT,'Phase history retained'); END");
  Exec(c,t,"CREATE TRIGGER phase_identity_immutable BEFORE UPDATE OF id,project_id ON project_phases BEGIN SELECT RAISE(ABORT,'Phase identity immutable'); END");
  Exec(c,t,"CREATE TRIGGER task_no_delete BEFORE DELETE ON project_tasks BEGIN SELECT RAISE(ABORT,'Task history retained'); END");
  Exec(c,t,"CREATE TRIGGER task_identity_immutable BEFORE UPDATE OF id,phase_id ON project_tasks BEGIN SELECT RAISE(ABORT,'Task identity immutable'); END");
  Exec(c,t,"CREATE TRIGGER task_insert_guard BEFORE INSERT ON project_tasks WHEN NEW.state!='Planned' OR NOT EXISTS(SELECT 1 FROM project_phases h JOIN employees e ON e.id=NEW.employee_id WHERE h.id=NEW.phase_id AND e.active=1 AND NEW.start_on>=h.start_on AND NEW.end_on<=h.end_on) BEGIN SELECT RAISE(ABORT,'Invalid task plan'); END");
  Exec(c,t,"CREATE TRIGGER task_plan_guard BEFORE UPDATE OF employee_id,title,start_on,end_on,estimate_minutes ON project_tasks WHEN OLD.state!='Planned' OR NOT EXISTS(SELECT 1 FROM project_phases h JOIN employees e ON e.id=NEW.employee_id WHERE h.id=NEW.phase_id AND e.active=1 AND NEW.start_on>=h.start_on AND NEW.end_on<=h.end_on) BEGIN SELECT RAISE(ABORT,'Invalid task plan change'); END");
  Exec(c,t,"CREATE TRIGGER task_state_guard BEFORE UPDATE OF state ON project_tasks WHEN NOT ((OLD.state='Planned' AND NEW.state='InProgress') OR (OLD.state='InProgress' AND NEW.state='Completed')) OR NOT EXISTS(SELECT 1 FROM project_phases h JOIN projects p ON p.id=h.project_id JOIN project_start_authorizations a ON a.project_id=p.id JOIN employees e ON e.id=OLD.employee_id WHERE h.id=OLD.phase_id AND p.state='Active' AND e.active=1) BEGIN SELECT RAISE(ABORT,'Authorized active project required'); END");
  Exec(c,t,"CREATE TRIGGER phase_bounds_guard BEFORE UPDATE OF start_on,end_on ON project_phases WHEN EXISTS(SELECT 1 FROM project_tasks WHERE phase_id=OLD.id AND (start_on<NEW.start_on OR end_on>NEW.end_on)) BEGIN SELECT RAISE(ABORT,'Existing task outside phase'); END");
  Exec(c,t,"PRAGMA user_version=15");
 }
 static void UpgradeToV16(SqliteConnection c,SqliteTransaction t)
 {
  foreach(var grant in new[]{"Work.Review","Billing.Classify"}){
   Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES($p)",("$p",grant));
   Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,$p,1 FROM roles WHERE name='Administrator'",("$p",grant));
  }
  Exec(c,t,"CREATE TABLE employee_attendance(id INTEGER PRIMARY KEY,employee_id INTEGER NOT NULL REFERENCES employees(id) ON DELETE RESTRICT,clock_in INTEGER NOT NULL,clock_out INTEGER CHECK(clock_out>=clock_in),actor_id INTEGER NOT NULL REFERENCES users(id))");
  Exec(c,t,"CREATE UNIQUE INDEX ux_open_attendance ON employee_attendance(employee_id) WHERE clock_out IS NULL");
  Exec(c,t,"CREATE TRIGGER attendance_immutable BEFORE UPDATE OF id,employee_id,clock_in,actor_id ON employee_attendance BEGIN SELECT RAISE(ABORT,'Attendance identity immutable'); END");
  Exec(c,t,"CREATE TRIGGER attendance_close_once BEFORE UPDATE OF clock_out ON employee_attendance WHEN OLD.clock_out IS NOT NULL OR NEW.clock_out IS NULL BEGIN SELECT RAISE(ABORT,'Attendance already closed'); END");
  Exec(c,t,"CREATE TRIGGER attendance_no_delete BEFORE DELETE ON employee_attendance BEGIN SELECT RAISE(ABORT,'Attendance retained'); END");
  Exec(c,t,@"CREATE TABLE work_submissions(id INTEGER PRIMARY KEY,operation_key TEXT NOT NULL UNIQUE CHECK(length(operation_key)=36),employee_id INTEGER NOT NULL REFERENCES employees(id) ON DELETE RESTRICT,task_id INTEGER NOT NULL REFERENCES project_tasks(id) ON DELETE RESTRICT,kind TEXT NOT NULL CHECK(kind IN ('Time','Expense')),work_date TEXT NOT NULL CHECK(length(work_date)=10),minutes INTEGER,amount_cents INTEGER,category TEXT,description TEXT NOT NULL CHECK(length(trim(description)) BETWEEN 1 AND 1000),submitted_by INTEGER NOT NULL REFERENCES users(id),submitted_utc TEXT NOT NULL,CHECK((kind='Time' AND minutes IS NOT NULL AND minutes BETWEEN 1 AND 1440 AND amount_cents IS NULL AND category IS NULL) OR (kind='Expense' AND minutes IS NULL AND amount_cents IS NOT NULL AND amount_cents BETWEEN 1 AND 999999999999 AND category IN ('Travel','Meals','Supplies','Permit','Other'))))");
  Exec(c,t,"CREATE INDEX ix_work_employee_date ON work_submissions(employee_id,work_date)");
  Exec(c,t,"CREATE TABLE work_reviews(submission_id INTEGER PRIMARY KEY REFERENCES work_submissions(id) ON DELETE RESTRICT,decision TEXT NOT NULL CHECK(decision IN ('Approved','Rejected')),note TEXT NOT NULL CHECK(length(trim(note)) BETWEEN 1 AND 1000),reviewed_by INTEGER NOT NULL REFERENCES users(id),reviewed_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE TABLE work_billing_classifications(submission_id INTEGER PRIMARY KEY REFERENCES work_submissions(id) ON DELETE RESTRICT,classification TEXT NOT NULL CHECK(classification IN ('Billable','Nonbillable')),note TEXT NOT NULL CHECK(length(trim(note)) BETWEEN 1 AND 1000),classified_by INTEGER NOT NULL REFERENCES users(id),classified_utc TEXT NOT NULL)");
  foreach(var table in new[]{"work_submissions","work_reviews","work_billing_classifications"}){
   Exec(c,t,$"CREATE TRIGGER {table}_immutable BEFORE UPDATE ON {table} BEGIN SELECT RAISE(ABORT,'Work evidence immutable'); END");
   Exec(c,t,$"CREATE TRIGGER {table}_no_delete BEFORE DELETE ON {table} BEGIN SELECT RAISE(ABORT,'Work evidence retained'); END");
  }
  Exec(c,t,"CREATE TRIGGER work_review_independent BEFORE INSERT ON work_reviews WHEN EXISTS(SELECT 1 FROM work_submissions WHERE id=NEW.submission_id AND submitted_by=NEW.reviewed_by) BEGIN SELECT RAISE(ABORT,'Self review prohibited'); END");
  Exec(c,t,"CREATE TRIGGER work_billing_approved_only BEFORE INSERT ON work_billing_classifications WHEN NOT EXISTS(SELECT 1 FROM work_reviews r JOIN work_submissions s ON s.id=r.submission_id WHERE r.submission_id=NEW.submission_id AND r.decision='Approved' AND s.submitted_by!=NEW.classified_by) BEGIN SELECT RAISE(ABORT,'Independent approved work required'); END");
  Exec(c,t,"PRAGMA user_version=16");
 }
 static void UpgradeToV17(SqliteConnection c,SqliteTransaction t)
 {
  foreach(var grant in new[]{"Documents.View","Documents.Record","Documents.Restricted","QA.View","QA.Edit","QA.Close","Scope.Authorize"}){
   Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES($p)",("$p",grant));
   Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,$p,1 FROM roles WHERE name='Administrator'",("$p",grant));
  }
  Exec(c,t,@"CREATE TABLE project_documents(id INTEGER PRIMARY KEY,project_id INTEGER NOT NULL REFERENCES projects(id) ON DELETE RESTRICT,operation_key TEXT NOT NULL UNIQUE CHECK(length(operation_key)=36),supersedes_id INTEGER UNIQUE REFERENCES project_documents(id) ON DELETE RESTRICT,classification TEXT NOT NULL CHECK(classification IN ('Production','Restricted')),category TEXT NOT NULL CHECK(category IN ('Correspondence','Drawings','Calculations','Reports','Contracts','Other')),file_name TEXT NOT NULL CHECK(length(file_name) BETWEEN 1 AND 180),file_bytes BLOB NOT NULL CHECK(length(file_bytes) BETWEEN 1 AND 20971520),file_hash TEXT NOT NULL CHECK(length(file_hash)=64),recorded_by INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE INDEX ix_project_documents ON project_documents(project_id,id)");
  Exec(c,t,"CREATE TRIGGER document_version_guard BEFORE INSERT ON project_documents WHEN NEW.supersedes_id IS NOT NULL AND NOT EXISTS(SELECT 1 FROM project_documents d WHERE d.id=NEW.supersedes_id AND d.project_id=NEW.project_id AND d.classification=NEW.classification AND d.category=NEW.category AND NOT EXISTS(SELECT 1 FROM project_documents n WHERE n.supersedes_id=d.id)) BEGIN SELECT RAISE(ABORT,'Current document version required'); END");
  Exec(c,t,"CREATE TABLE project_quality_items(id INTEGER PRIMARY KEY,project_id INTEGER NOT NULL REFERENCES projects(id) ON DELETE RESTRICT,title TEXT NOT NULL CHECK(length(trim(title)) BETWEEN 1 AND 200),severity TEXT NOT NULL CHECK(severity IN ('Observation','Correction','Critical')),description TEXT NOT NULL CHECK(length(trim(description)) BETWEEN 1 AND 4000),recorded_by INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE TABLE project_quality_notes(id INTEGER PRIMARY KEY,item_id INTEGER NOT NULL REFERENCES project_quality_items(id) ON DELETE RESTRICT,note TEXT NOT NULL CHECK(length(trim(note)) BETWEEN 1 AND 4000),recorded_by INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE TABLE project_quality_closures(item_id INTEGER PRIMARY KEY REFERENCES project_quality_items(id) ON DELETE RESTRICT,resolution TEXT NOT NULL CHECK(length(trim(resolution)) BETWEEN 1 AND 4000),closed_by INTEGER NOT NULL REFERENCES users(id),closed_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE TRIGGER quality_no_note_after_close BEFORE INSERT ON project_quality_notes WHEN EXISTS(SELECT 1 FROM project_quality_closures WHERE item_id=NEW.item_id) BEGIN SELECT RAISE(ABORT,'Closed quality history'); END");
  Exec(c,t,"CREATE TABLE project_scope_changes(id INTEGER PRIMARY KEY,project_id INTEGER NOT NULL REFERENCES projects(id) ON DELETE RESTRICT,title TEXT NOT NULL CHECK(length(trim(title)) BETWEEN 1 AND 200),scope TEXT NOT NULL CHECK(length(trim(scope)) BETWEEN 1 AND 4000),recorded_by INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE TABLE project_scope_decisions(change_id INTEGER PRIMARY KEY REFERENCES project_scope_changes(id) ON DELETE RESTRICT,decision TEXT NOT NULL CHECK(decision IN ('Authorized','Rejected')),evidence TEXT NOT NULL CHECK(length(trim(evidence)) BETWEEN 1 AND 4000),decided_by INTEGER NOT NULL REFERENCES users(id),decided_utc TEXT NOT NULL)");
  foreach(var table in new[]{"project_documents","project_quality_items","project_quality_notes","project_quality_closures","project_scope_changes","project_scope_decisions"}){
   Exec(c,t,$"CREATE TRIGGER {table}_immutable BEFORE UPDATE ON {table} BEGIN SELECT RAISE(ABORT,'Historical evidence immutable'); END");
   Exec(c,t,$"CREATE TRIGGER {table}_no_delete BEFORE DELETE ON {table} BEGIN SELECT RAISE(ABORT,'Historical evidence retained'); END");
  }
  Exec(c,t,"PRAGMA user_version=17");
 }
 static void UpgradeToV18(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"ALTER TABLE project_tasks ADD COLUMN scope_change_id INTEGER REFERENCES project_scope_changes(id) ON DELETE RESTRICT");
  Exec(c,t,"CREATE TRIGGER task_scope_immutable BEFORE UPDATE OF scope_change_id ON project_tasks BEGIN SELECT RAISE(ABORT,'Task scope identity immutable'); END");
  Exec(c,t,"CREATE TRIGGER task_scope_insert_guard BEFORE INSERT ON project_tasks WHEN NEW.scope_change_id IS NOT NULL AND NOT EXISTS(SELECT 1 FROM project_scope_changes s JOIN project_phases h ON h.project_id=s.project_id LEFT JOIN project_scope_decisions d ON d.change_id=s.id WHERE s.id=NEW.scope_change_id AND h.id=NEW.phase_id AND coalesce(d.decision,'Proposed')!='Rejected') BEGIN SELECT RAISE(ABORT,'Invalid additional scope'); END");
  Exec(c,t,"CREATE TRIGGER task_scope_start_guard BEFORE UPDATE OF state ON project_tasks WHEN OLD.scope_change_id IS NOT NULL AND NOT EXISTS(SELECT 1 FROM project_scope_changes s JOIN project_scope_decisions d ON d.change_id=s.id JOIN project_phases h ON h.project_id=s.project_id WHERE s.id=OLD.scope_change_id AND h.id=OLD.phase_id AND d.decision='Authorized') BEGIN SELECT RAISE(ABORT,'Additional scope authorization required'); END");
  Exec(c,t,"PRAGMA user_version=18");
 }
 static void UpgradeToV19(SqliteConnection c,SqliteTransaction t)
 {
  foreach(var grant in new[]{"Billing.Rates","Billing.Invoices.View","Billing.Invoices.Edit","Billing.Invoices.Approve"}){
   Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES($p)",("$p",grant));
   Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,$p,1 FROM roles WHERE name='Administrator'",("$p",grant));
  }
  Exec(c,t,"INSERT OR IGNORE INTO sequences(name,next_value) VALUES('InvoiceDraft',1)");
  Exec(c,t,"CREATE TABLE employee_rates(id INTEGER PRIMARY KEY,employee_id INTEGER NOT NULL REFERENCES employees(id) ON DELETE RESTRICT,effective_on TEXT NOT NULL CHECK(length(effective_on)=10),bill_cents INTEGER NOT NULL CHECK(bill_cents BETWEEN 0 AND 100000000),cost_cents INTEGER NOT NULL CHECK(cost_cents BETWEEN 0 AND 100000000),recorded_by INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL,UNIQUE(employee_id,effective_on))");
  Exec(c,t,"CREATE TABLE project_billing_policies(project_id INTEGER PRIMARY KEY REFERENCES projects(id) ON DELETE RESTRICT,mode TEXT NOT NULL CHECK(mode IN ('FixedFee','Hourly','Hybrid')),fixed_limit INTEGER NOT NULL CHECK(fixed_limit>=0),total_limit INTEGER CHECK(total_limit>=fixed_limit),expenses INTEGER NOT NULL CHECK(expenses IN(0,1)),evidence TEXT NOT NULL CHECK(length(trim(evidence)) BETWEEN 1 AND 1000),recorded_by INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL,CHECK(mode!='Hourly' OR fixed_limit=0))");
  Exec(c,t,@"CREATE TABLE invoice_drafts(id INTEGER PRIMARY KEY,project_id INTEGER NOT NULL REFERENCES projects(id) ON DELETE RESTRICT,operation_key TEXT NOT NULL UNIQUE CHECK(length(operation_key)=36),draft_no TEXT NOT NULL UNIQUE,invoice_date TEXT NOT NULL CHECK(length(invoice_date)=10),due_date TEXT NOT NULL CHECK(length(due_date)=10 AND due_date>=invoice_date),input_hash TEXT NOT NULL CHECK(length(input_hash)=64),payload_hash TEXT NOT NULL CHECK(length(payload_hash)=64),total_cents INTEGER NOT NULL CHECK(total_cents BETWEEN 1 AND 999999999999),created_by INTEGER NOT NULL REFERENCES users(id),created_utc TEXT NOT NULL)");
  Exec(c,t,@"CREATE TABLE invoice_draft_lines(id INTEGER PRIMARY KEY,draft_id INTEGER NOT NULL REFERENCES invoice_drafts(id) ON DELETE RESTRICT,source_id INTEGER REFERENCES work_submissions(id) ON DELETE RESTRICT,line_type TEXT NOT NULL CHECK(line_type IN ('FixedFee','Time','Expense')),description TEXT NOT NULL,minutes INTEGER,rate_cents INTEGER,amount_cents INTEGER NOT NULL CHECK(amount_cents BETWEEN 1 AND 999999999999),UNIQUE(draft_id,source_id),CHECK((line_type='FixedFee' AND source_id IS NULL AND minutes IS NULL AND rate_cents IS NULL) OR (line_type='Time' AND source_id IS NOT NULL AND minutes>0 AND rate_cents>0) OR (line_type='Expense' AND source_id IS NOT NULL AND minutes IS NULL AND rate_cents IS NULL)))");
  Exec(c,t,"CREATE TABLE invoice_draft_decisions(draft_id INTEGER PRIMARY KEY REFERENCES invoice_drafts(id) ON DELETE RESTRICT,decision TEXT NOT NULL CHECK(decision IN ('Approved','Cancelled')),note TEXT NOT NULL CHECK(length(trim(note)) BETWEEN 1 AND 1000),actor_id INTEGER NOT NULL REFERENCES users(id),decided_utc TEXT NOT NULL)");
  foreach(var table in new[]{"employee_rates","project_billing_policies","invoice_drafts","invoice_draft_lines","invoice_draft_decisions"}){
   Exec(c,t,$"CREATE TRIGGER {table}_immutable BEFORE UPDATE ON {table} BEGIN SELECT RAISE(ABORT,'Billing history immutable'); END");
   Exec(c,t,$"CREATE TRIGGER {table}_no_delete BEFORE DELETE ON {table} BEGIN SELECT RAISE(ABORT,'Billing history retained'); END");
  }
  Exec(c,t,@"CREATE TRIGGER invoice_source_guard BEFORE INSERT ON invoice_draft_lines WHEN NEW.source_id IS NOT NULL AND (NOT EXISTS(SELECT 1 FROM work_submissions s JOIN work_reviews r ON r.submission_id=s.id JOIN work_billing_classifications b ON b.submission_id=s.id JOIN project_tasks k ON k.id=s.task_id JOIN project_phases h ON h.id=k.phase_id JOIN invoice_drafts d ON d.id=NEW.draft_id WHERE s.id=NEW.source_id AND s.kind=NEW.line_type AND r.decision='Approved' AND b.classification='Billable' AND h.project_id=d.project_id AND k.scope_change_id IS NULL) OR EXISTS(SELECT 1 FROM invoice_draft_lines l LEFT JOIN invoice_draft_decisions x ON x.draft_id=l.draft_id WHERE l.source_id=NEW.source_id AND coalesce(x.decision,'Draft')!='Cancelled')) BEGIN SELECT RAISE(ABORT,'Unavailable billing source'); END");
  Exec(c,t,"CREATE TRIGGER invoice_lines_closed BEFORE INSERT ON invoice_draft_lines WHEN EXISTS(SELECT 1 FROM invoice_draft_decisions WHERE draft_id=NEW.draft_id) BEGIN SELECT RAISE(ABORT,'Draft closed'); END");
  Exec(c,t,"PRAGMA user_version=19");
 }
 static void UpgradeToV20(SqliteConnection c,SqliteTransaction t)
 {
  foreach(var grant in new[]{"Billing.Invoices.Export","Reports.Operations","Reports.Financial"}){
   Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES($p)",("$p",grant));
   Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,$p,1 FROM roles WHERE name='Administrator'",("$p",grant));
  }
  Exec(c,t,"PRAGMA user_version=20");
 }
 static void UpgradeToV21(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES('Administration.RecoveryCopy')");
  Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,'Administration.RecoveryCopy',1 FROM roles WHERE name='Administrator'");
  Exec(c,t,"PRAGMA user_version=21");
 }
 static void UpgradeToV22(SqliteConnection c,SqliteTransaction t)
 {
  // Identify the founding account only through the unique native Bootstrap audit record.
  // Never infer ownership from a username, a role grant, or the lowest user ID.
  Exec(c,t,@"CREATE VIEW owner_approval_eligible AS SELECT u.id AS owner_id FROM users u JOIN roles r ON r.id=u.role_id WHERE r.name='Administrator' AND u.active=1 AND u.force_password_change=0 AND u.id=(SELECT CASE WHEN count(*)=1 THEN max(actor_id) END FROM audit_events WHERE action='Bootstrap' AND entity='Firm' AND entity_id=1) AND NOT EXISTS(SELECT 1 FROM users v JOIN role_permissions rp ON rp.role_id=v.role_id WHERE v.id!=u.id AND v.active=1 AND rp.allowed=1 AND rp.permission_code IN ('Work.Review','Billing.Classify','Billing.Invoices.Approve'))");
  Exec(c,t,@"CREATE TABLE owner_approval_events(id INTEGER PRIMARY KEY,owner_id INTEGER NOT NULL REFERENCES users(id),enabled INTEGER NOT NULL CHECK(enabled IN (0,1)),reason TEXT NOT NULL CHECK(length(trim(reason)) BETWEEN 1 AND 1000),actor_id INTEGER REFERENCES users(id),recorded_utc TEXT NOT NULL,CHECK((enabled=1 AND actor_id IS NOT NULL AND actor_id=owner_id) OR enabled=0))");
  Exec(c,t,"CREATE TRIGGER owner_approval_event_immutable BEFORE UPDATE ON owner_approval_events BEGIN SELECT RAISE(ABORT,'Policy history immutable'); END");
  Exec(c,t,"CREATE TRIGGER owner_approval_event_no_delete BEFORE DELETE ON owner_approval_events BEGIN SELECT RAISE(ABORT,'Policy history retained'); END");
  Exec(c,t,"CREATE TRIGGER owner_approval_enable_guard BEFORE INSERT ON owner_approval_events WHEN NEW.enabled=1 AND NOT EXISTS(SELECT 1 FROM owner_approval_eligible WHERE owner_id=NEW.owner_id) BEGIN SELECT RAISE(ABORT,'Owner exception unavailable'); END");
  Exec(c,t,@"CREATE VIEW owner_approval_current AS SELECT e.id,e.owner_id FROM owner_approval_events e JOIN owner_approval_eligible o ON o.owner_id=e.owner_id WHERE e.id=(SELECT max(id) FROM owner_approval_events) AND e.enabled=1");
  // Suspension is sticky, even if a reviewer is subsequently disabled or their grant removed.
  var suspend=@" INSERT INTO owner_approval_events(owner_id,enabled,reason,actor_id,recorded_utc) SELECT e.owner_id,0,'Automatically suspended: owner eligibility changed or another active approval account exists',NULL,strftime('%Y-%m-%dT%H:%M:%fZ','now') FROM owner_approval_events e WHERE e.id=(SELECT max(id) FROM owner_approval_events) AND e.enabled=1 AND NOT EXISTS(SELECT 1 FROM owner_approval_eligible WHERE owner_id=e.owner_id); INSERT INTO audit_events(actor_id,action,entity,entity_id) SELECT NULL,'OwnerExceptionAutoSuspended','Firm',1 WHERE changes()=1;";
  foreach(var (suffix,eventSql) in new[]{("user_insert","AFTER INSERT ON users"),("user_update","AFTER UPDATE OF role_id,active,force_password_change ON users"),("grant_insert","AFTER INSERT ON role_permissions"),("grant_update","AFTER UPDATE ON role_permissions"),("grant_delete","AFTER DELETE ON role_permissions")}){
   Exec(c,t,$"CREATE TRIGGER owner_exception_{suffix} {eventSql} BEGIN {suspend} END");
  }
  foreach(var table in new[]{"work_reviews","work_billing_classifications","invoice_draft_decisions"})Exec(c,t,$"ALTER TABLE {table} ADD COLUMN owner_exception_event_id INTEGER REFERENCES owner_approval_events(id) ON DELETE RESTRICT");
  Exec(c,t,"DROP TRIGGER work_review_independent; DROP TRIGGER work_billing_approved_only");
  Exec(c,t,@"CREATE TRIGGER work_review_independent BEFORE INSERT ON work_reviews WHEN NOT EXISTS(SELECT 1 FROM work_submissions s WHERE s.id=NEW.submission_id AND ((s.submitted_by!=NEW.reviewed_by AND NEW.owner_exception_event_id IS NULL) OR (s.submitted_by=NEW.reviewed_by AND NEW.decision='Approved' AND EXISTS(SELECT 1 FROM owner_approval_current o WHERE o.owner_id=NEW.reviewed_by AND o.id=NEW.owner_exception_event_id)))) BEGIN SELECT RAISE(ABORT,'Independent review or authorized owner exception required'); END");
  Exec(c,t,@"CREATE TRIGGER work_billing_approved_only BEFORE INSERT ON work_billing_classifications WHEN NOT EXISTS(SELECT 1 FROM work_reviews r JOIN work_submissions s ON s.id=r.submission_id WHERE r.submission_id=NEW.submission_id AND r.decision='Approved' AND ((s.submitted_by!=NEW.classified_by AND NEW.owner_exception_event_id IS NULL) OR (s.submitted_by=NEW.classified_by AND EXISTS(SELECT 1 FROM owner_approval_current o WHERE o.owner_id=NEW.classified_by AND o.id=NEW.owner_exception_event_id)))) BEGIN SELECT RAISE(ABORT,'Independent approved work or authorized owner exception required'); END");
  Exec(c,t,@"CREATE TRIGGER invoice_approval_independent BEFORE INSERT ON invoice_draft_decisions WHEN NOT EXISTS(SELECT 1 FROM invoice_drafts d WHERE d.id=NEW.draft_id AND ((NEW.decision='Cancelled' AND NEW.owner_exception_event_id IS NULL) OR (NEW.decision='Approved' AND ((d.created_by!=NEW.actor_id AND NEW.owner_exception_event_id IS NULL) OR (d.created_by=NEW.actor_id AND EXISTS(SELECT 1 FROM owner_approval_current o WHERE o.owner_id=NEW.actor_id AND o.id=NEW.owner_exception_event_id)))))) BEGIN SELECT RAISE(ABORT,'Independent invoice approval or authorized owner exception required'); END");
  Exec(c,t,"PRAGMA user_version=22");
 }
 static void UpgradeToV23(SqliteConnection c,SqliteTransaction t)
 {
  foreach(var grant in new[]{"Compliance.View","Compliance.Record"}){
   Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES($p)",("$p",grant));
   Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,$p,1 FROM roles WHERE name='Administrator'",("$p",grant));
  }
  Exec(c,t,@"CREATE TABLE project_conflict_reviews(id INTEGER PRIMARY KEY,project_id INTEGER NOT NULL REFERENCES projects(id) ON DELETE RESTRICT,proposal_hash TEXT NOT NULL CHECK(length(proposal_hash)=64),jurisdiction TEXT NOT NULL CHECK(length(trim(jurisdiction)) BETWEEN 1 AND 300),restricted_jurisdiction TEXT NOT NULL CHECK(restricted_jurisdiction IN ('No','Yes','Unknown')),public_duty_overlap TEXT NOT NULL CHECK(public_duty_overlap IN ('No','Yes','Unknown')),public_resources TEXT NOT NULL CHECK(public_resources IN ('No','Yes','Unknown')),other_conflict TEXT NOT NULL CHECK(other_conflict IN ('No','Yes','Unknown')),evidence TEXT NOT NULL CHECK(length(trim(evidence)) BETWEEN 1 AND 4000),reviewed_by INTEGER NOT NULL REFERENCES users(id),reviewed_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE INDEX ix_conflict_project ON project_conflict_reviews(project_id,id)");
  Exec(c,t,"CREATE TRIGGER conflict_immutable BEFORE UPDATE ON project_conflict_reviews BEGIN SELECT RAISE(ABORT,'Conflict review immutable'); END");
  Exec(c,t,"CREATE TRIGGER conflict_no_delete BEFORE DELETE ON project_conflict_reviews BEGIN SELECT RAISE(ABORT,'Conflict review retained'); END");
  Exec(c,t,@"CREATE VIEW project_conflict_current AS SELECT r.*,CASE WHEN r.restricted_jurisdiction='No' AND r.public_duty_overlap='No' AND r.public_resources='No' AND r.other_conflict='No' THEN 'Clear' ELSE 'Hold' END AS disposition FROM project_conflict_reviews r WHERE r.id=(SELECT max(x.id) FROM project_conflict_reviews x WHERE x.project_id=r.project_id)");
  Exec(c,t,@"CREATE VIEW project_conflict_cleared AS SELECT p.id AS project_id,r.id AS review_id FROM projects p JOIN engagements e ON e.id=p.engagement_id JOIN proposals s ON s.id=e.proposal_id JOIN project_conflict_current r ON r.project_id=p.id AND r.proposal_hash=s.snapshot_hash WHERE r.disposition='Clear' AND s.state='Accepted'");
  Exec(c,t,@"CREATE TRIGGER conflict_start_guard BEFORE INSERT ON project_start_authorizations WHEN NOT EXISTS(SELECT 1 FROM project_conflict_cleared WHERE project_id=NEW.project_id) BEGIN SELECT RAISE(ABORT,'Current conflict review required'); END");
  Exec(c,t,@"CREATE TRIGGER conflict_task_start_guard BEFORE UPDATE OF state ON project_tasks WHEN NEW.state='InProgress' AND NOT EXISTS(SELECT 1 FROM project_phases h JOIN project_conflict_cleared r ON r.project_id=h.project_id WHERE h.id=OLD.phase_id) BEGIN SELECT RAISE(ABORT,'Current conflict review required'); END");
  Exec(c,t,@"CREATE TRIGGER conflict_scope_guard BEFORE INSERT ON project_scope_decisions WHEN NEW.decision='Authorized' AND NOT EXISTS(SELECT 1 FROM project_scope_changes s JOIN project_conflict_cleared r ON r.project_id=s.project_id WHERE s.id=NEW.change_id) BEGIN SELECT RAISE(ABORT,'Current conflict review required'); END");
  Exec(c,t,"PRAGMA user_version=23");
 }
 static void UpgradeToV24(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,@"CREATE TABLE proposal_conflict_reviews(id INTEGER PRIMARY KEY,proposal_id INTEGER NOT NULL REFERENCES proposals(id) ON DELETE RESTRICT,revision INTEGER NOT NULL CHECK(revision>=1),snapshot_hash TEXT NOT NULL CHECK(length(snapshot_hash)=64),jurisdiction TEXT NOT NULL CHECK(length(trim(jurisdiction)) BETWEEN 1 AND 300),restricted_jurisdiction TEXT NOT NULL CHECK(restricted_jurisdiction IN ('No','Yes','Unknown')),public_duty_overlap TEXT NOT NULL CHECK(public_duty_overlap IN ('No','Yes','Unknown')),public_resources TEXT NOT NULL CHECK(public_resources IN ('No','Yes','Unknown')),other_conflict TEXT NOT NULL CHECK(other_conflict IN ('No','Yes','Unknown')),evidence TEXT NOT NULL CHECK(length(trim(evidence)) BETWEEN 1 AND 4000),reviewed_by INTEGER NOT NULL REFERENCES users(id),reviewed_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE INDEX ix_proposal_conflict ON proposal_conflict_reviews(proposal_id,id)");
  Exec(c,t,"CREATE TRIGGER proposal_conflict_immutable BEFORE UPDATE ON proposal_conflict_reviews BEGIN SELECT RAISE(ABORT,'Proposal conflict review immutable'); END");
  Exec(c,t,"CREATE TRIGGER proposal_conflict_no_delete BEFORE DELETE ON proposal_conflict_reviews BEGIN SELECT RAISE(ABORT,'Proposal conflict review retained'); END");
  Exec(c,t,@"CREATE VIEW proposal_conflict_current AS SELECT r.*,CASE WHEN r.restricted_jurisdiction='No' AND r.public_duty_overlap='No' AND r.public_resources='No' AND r.other_conflict='No' THEN 'Clear' ELSE 'Hold' END AS disposition FROM proposal_conflict_reviews r WHERE r.id=(SELECT max(x.id) FROM proposal_conflict_reviews x WHERE x.proposal_id=r.proposal_id)");
  Exec(c,t,@"CREATE TRIGGER proposal_conflict_issue_guard BEFORE UPDATE OF state ON proposals WHEN OLD.state='Draft' AND NEW.state='Issued' AND NOT EXISTS(SELECT 1 FROM proposal_conflict_current r WHERE r.proposal_id=OLD.id AND r.revision=OLD.revision AND r.snapshot_hash=NEW.snapshot_hash AND r.disposition='Clear') BEGIN SELECT RAISE(ABORT,'Current proposal conflict review required'); END");
  Exec(c,t,"PRAGMA user_version=24");
 }
 static void UpgradeToV25(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES('Compliance.Policy')");
  Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,'Compliance.Policy',1 FROM roles WHERE name='Administrator'");
  Exec(c,t,@"CREATE TABLE jurisdiction_policy_events(id INTEGER PRIMARY KEY,jurisdiction TEXT NOT NULL COLLATE NOCASE CHECK(length(trim(jurisdiction)) BETWEEN 1 AND 300 AND jurisdiction=trim(jurisdiction)),decision TEXT NOT NULL CHECK(decision IN ('EligibleForScreening','Restricted','Unverified')),evidence TEXT NOT NULL CHECK(length(trim(evidence)) BETWEEN 1 AND 4000),recorded_by INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE INDEX ix_jurisdiction_policy ON jurisdiction_policy_events(jurisdiction,id)");
  Exec(c,t,"CREATE TRIGGER jurisdiction_policy_immutable BEFORE UPDATE ON jurisdiction_policy_events BEGIN SELECT RAISE(ABORT,'Jurisdiction policy history immutable'); END");
  Exec(c,t,"CREATE TRIGGER jurisdiction_policy_no_delete BEFORE DELETE ON jurisdiction_policy_events BEGIN SELECT RAISE(ABORT,'Jurisdiction policy history retained'); END");
  Exec(c,t,@"CREATE VIEW jurisdiction_policy_current AS SELECT e.* FROM jurisdiction_policy_events e WHERE e.id=(SELECT max(x.id) FROM jurisdiction_policy_events x WHERE x.jurisdiction=e.jurisdiction COLLATE NOCASE)");
  foreach(var table in new[]{"project_conflict_reviews","proposal_conflict_reviews"})Exec(c,t,$"ALTER TABLE {table} ADD COLUMN jurisdiction_event_id INTEGER REFERENCES jurisdiction_policy_events(id) ON DELETE RESTRICT");
  Exec(c,t,"DROP TRIGGER proposal_conflict_issue_guard; DROP VIEW project_conflict_cleared; DROP VIEW project_conflict_current; DROP VIEW proposal_conflict_current");
  // Recorded disposition and current authority are different. A superseded
  // policy event never authorizes new work, even if the name later becomes eligible.
  var criteria="r.restricted_jurisdiction='No' AND r.public_duty_overlap='No' AND r.public_resources='No' AND r.other_conflict='No' AND EXISTS(SELECT 1 FROM jurisdiction_policy_events j WHERE j.id=r.jurisdiction_event_id AND j.jurisdiction=r.jurisdiction COLLATE NOCASE AND j.decision='EligibleForScreening')";
  foreach(var (prefix,key) in new[]{("project","project_id"),("proposal","proposal_id")}){
   Exec(c,t,$"CREATE VIEW {prefix}_conflict_current AS SELECT r.*,CASE WHEN {criteria} THEN 'Clear' ELSE 'Hold' END AS disposition FROM {prefix}_conflict_reviews r WHERE r.id=(SELECT max(x.id) FROM {prefix}_conflict_reviews x WHERE x.{key}=r.{key})");
   Exec(c,t,$"CREATE TRIGGER {prefix}_conflict_policy_guard BEFORE INSERT ON {prefix}_conflict_reviews WHEN NEW.jurisdiction_event_id IS NOT (SELECT id FROM jurisdiction_policy_current WHERE jurisdiction=NEW.jurisdiction COLLATE NOCASE) BEGIN SELECT RAISE(ABORT,'Current jurisdiction policy required'); END");
  }
  Exec(c,t,@"CREATE VIEW project_conflict_cleared AS SELECT p.id AS project_id,r.id AS review_id FROM projects p JOIN engagements e ON e.id=p.engagement_id JOIN proposals s ON s.id=e.proposal_id JOIN project_conflict_current r ON r.project_id=p.id AND r.proposal_hash=s.snapshot_hash JOIN jurisdiction_policy_current j ON j.id=r.jurisdiction_event_id WHERE r.disposition='Clear' AND s.state='Accepted'");
  Exec(c,t,@"CREATE TRIGGER proposal_conflict_issue_guard BEFORE UPDATE OF state ON proposals WHEN OLD.state='Draft' AND NEW.state='Issued' AND NOT EXISTS(SELECT 1 FROM proposal_conflict_current r JOIN jurisdiction_policy_current j ON j.id=r.jurisdiction_event_id WHERE r.proposal_id=OLD.id AND r.revision=OLD.revision AND r.snapshot_hash=NEW.snapshot_hash AND r.disposition='Clear') BEGIN SELECT RAISE(ABORT,'Current proposal conflict review required'); END");
  Exec(c,t,"PRAGMA user_version=25");
 }
 static void UpgradeToV26(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES('Engagements.Export')");
  Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,'Engagements.Export',1 FROM roles WHERE name='Administrator'");
  Exec(c,t,@"CREATE TABLE generated_review_documents(id INTEGER PRIMARY KEY,proposal_id INTEGER REFERENCES proposals(id) ON DELETE RESTRICT,invoice_draft_id INTEGER REFERENCES invoice_drafts(id) ON DELETE RESTRICT,source_hash TEXT NOT NULL CHECK(length(source_hash)=64),generator TEXT NOT NULL CHECK(generator='ReviewDocx-v1'),file_name TEXT NOT NULL CHECK(length(file_name) BETWEEN 1 AND 180),file_bytes BLOB NOT NULL CHECK(length(file_bytes) BETWEEN 1 AND 2097152),file_hash TEXT NOT NULL CHECK(length(file_hash)=64),created_by INTEGER NOT NULL REFERENCES users(id),created_utc TEXT NOT NULL,CHECK((proposal_id IS NULL)!=(invoice_draft_id IS NULL)))");
  Exec(c,t,"CREATE UNIQUE INDEX ux_generated_proposal ON generated_review_documents(proposal_id,source_hash,generator) WHERE proposal_id IS NOT NULL");
  Exec(c,t,"CREATE UNIQUE INDEX ux_generated_invoice ON generated_review_documents(invoice_draft_id,source_hash,generator) WHERE invoice_draft_id IS NOT NULL");
  Exec(c,t,"CREATE TRIGGER generated_review_immutable BEFORE UPDATE ON generated_review_documents BEGIN SELECT RAISE(ABORT,'Generated evidence immutable'); END");
  Exec(c,t,"CREATE TRIGGER generated_review_no_delete BEFORE DELETE ON generated_review_documents BEGIN SELECT RAISE(ABORT,'Generated evidence retained'); END");
  Exec(c,t,"PRAGMA user_version=26");
 }
 static void UpgradeToV27(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES('Administration.LegacyCrmImport')");
  Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,'Administration.LegacyCrmImport',1 FROM roles WHERE name='Administrator'");
  Exec(c,t,"CREATE TABLE legacy_crm_batches(id INTEGER PRIMARY KEY CHECK(id=1),source_hash TEXT NOT NULL CHECK(length(source_hash)=64),client_count INTEGER NOT NULL CHECK(client_count>0),contact_count INTEGER NOT NULL CHECK(contact_count>=0),review_note TEXT NOT NULL CHECK(length(trim(review_note)) BETWEEN 1 AND 1000),imported_by INTEGER NOT NULL REFERENCES users(id),imported_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE TABLE legacy_client_map(legacy_id TEXT PRIMARY KEY COLLATE NOCASE,legacy_number TEXT NOT NULL,client_id INTEGER NOT NULL UNIQUE REFERENCES clients(id) ON DELETE RESTRICT,batch_id INTEGER NOT NULL REFERENCES legacy_crm_batches(id))");
  Exec(c,t,"CREATE TABLE legacy_contact_map(legacy_id TEXT PRIMARY KEY COLLATE NOCASE,legacy_client_id TEXT NOT NULL COLLATE NOCASE REFERENCES legacy_client_map(legacy_id),contact_id INTEGER NOT NULL UNIQUE REFERENCES contacts(id) ON DELETE RESTRICT,batch_id INTEGER NOT NULL REFERENCES legacy_crm_batches(id))");
  foreach(var table in new[]{"legacy_crm_batches","legacy_client_map","legacy_contact_map"}){
   Exec(c,t,$"CREATE TRIGGER {table}_immutable BEFORE UPDATE ON {table} BEGIN SELECT RAISE(ABORT,'Legacy migration evidence immutable'); END");
   Exec(c,t,$"CREATE TRIGGER {table}_no_delete BEFORE DELETE ON {table} BEGIN SELECT RAISE(ABORT,'Legacy migration evidence retained'); END");
  }
  Exec(c,t,"PRAGMA user_version=27");
 }
 static void UpgradeToV28(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,@"CREATE TABLE accounting_wire_assessments(attempt_id INTEGER PRIMARY KEY REFERENCES accounting_wire_attempts(id) ON DELETE RESTRICT,source_hash TEXT NOT NULL CHECK(length(source_hash)=64),send_entered INTEGER NOT NULL CHECK(send_entered IN (0,1)),status_code INTEGER CHECK(status_code BETWEEN 100 AND 599),complete_response INTEGER NOT NULL CHECK(complete_response IN (0,1)),returned_key TEXT CHECK(length(returned_key)=36),matched_key TEXT CHECK(length(matched_key)=36),recovery_finding TEXT NOT NULL,assessment_state TEXT NOT NULL CHECK(assessment_state IN ('Uncertain','ConfirmationForReview')),reason TEXT NOT NULL,recorded_by INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL,CHECK(assessment_state!='ConfirmationForReview' OR (send_entered=1 AND status_code IS NOT NULL AND status_code=201 AND complete_response=1 AND matched_key IS NOT NULL AND (returned_key IS NULL OR returned_key=matched_key) AND recovery_finding='MatchedForReview')))");
  Exec(c,t,"CREATE TRIGGER wire_assessment_immutable BEFORE UPDATE ON accounting_wire_assessments BEGIN SELECT RAISE(ABORT,'Simulation assessment immutable'); END");
  Exec(c,t,"CREATE TRIGGER wire_assessment_no_delete BEFORE DELETE ON accounting_wire_assessments BEGIN SELECT RAISE(ABORT,'Simulation assessment retained'); END");
  Exec(c,t,@"CREATE TRIGGER wire_assessment_insert_guard BEFORE INSERT ON accounting_wire_assessments WHEN NOT EXISTS(SELECT 1 FROM accounting_wire_attempts a JOIN accounting_wire_drafts d ON d.id=a.draft_id WHERE a.id=NEW.attempt_id AND a.state='Witnessed' AND d.payload_hash=NEW.source_hash) BEGIN SELECT RAISE(ABORT,'Assessment source mismatch'); END");
  Exec(c,t,@"CREATE TRIGGER wire_assessment_transition_guard BEFORE UPDATE OF state ON accounting_wire_attempts WHEN (NEW.state='ConfirmationForReview' OR NEW.state='ReviewedSimulation' OR (OLD.state='Witnessed' AND NEW.state='Uncertain')) AND NOT EXISTS(SELECT 1 FROM accounting_wire_assessments e JOIN accounting_wire_drafts d ON d.id=OLD.draft_id WHERE e.attempt_id=OLD.id AND e.source_hash=d.payload_hash AND e.assessment_state=CASE WHEN NEW.state='ReviewedSimulation' THEN 'ConfirmationForReview' ELSE NEW.state END) BEGIN SELECT RAISE(ABORT,'Durable simulation assessment required'); END");
  Exec(c,t,"PRAGMA user_version=28");
 }
 static void UpgradeToV29(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,@"CREATE TABLE overhead_time(id INTEGER PRIMARY KEY,operation_key TEXT NOT NULL UNIQUE CHECK(length(operation_key)=36),employee_id INTEGER NOT NULL REFERENCES employees(id) ON DELETE RESTRICT,work_date TEXT NOT NULL CHECK(length(work_date)=10),minutes INTEGER NOT NULL CHECK(typeof(minutes)='integer' AND minutes BETWEEN 1 AND 1440),category TEXT NOT NULL CHECK(category IN ('Administration','Marketing','BusinessDevelopment','Proposals','Management','Training','Other')),description TEXT NOT NULL CHECK(length(trim(description)) BETWEEN 1 AND 1000),submitted_by INTEGER NOT NULL REFERENCES users(id),submitted_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE INDEX ix_overhead_employee_date ON overhead_time(employee_id,work_date)");
  Exec(c,t,@"CREATE TABLE overhead_reviews(submission_id INTEGER PRIMARY KEY REFERENCES overhead_time(id) ON DELETE RESTRICT,decision TEXT NOT NULL CHECK(decision IN ('Approved','Rejected')),note TEXT NOT NULL CHECK(length(trim(note)) BETWEEN 1 AND 1000),reviewed_by INTEGER NOT NULL REFERENCES users(id),reviewed_utc TEXT NOT NULL,owner_exception_event_id INTEGER REFERENCES owner_approval_events(id) ON DELETE RESTRICT)");
  foreach(var table in new[]{"overhead_time","overhead_reviews"}){
   Exec(c,t,$"CREATE TRIGGER {table}_immutable BEFORE UPDATE ON {table} BEGIN SELECT RAISE(ABORT,'Overhead evidence immutable'); END");
   Exec(c,t,$"CREATE TRIGGER {table}_no_delete BEFORE DELETE ON {table} BEGIN SELECT RAISE(ABORT,'Overhead evidence retained'); END");
  }
  Exec(c,t,@"CREATE VIEW combined_daily_time AS SELECT employee_id,work_date,sum(minutes) minutes FROM (
   SELECT s.employee_id,s.work_date,s.minutes FROM work_submissions s LEFT JOIN work_reviews r ON r.submission_id=s.id WHERE s.kind='Time' AND coalesce(r.decision,'Submitted')!='Rejected'
   UNION ALL SELECT s.employee_id,s.work_date,s.minutes FROM overhead_time s LEFT JOIN overhead_reviews r ON r.submission_id=s.id WHERE coalesce(r.decision,'Submitted')!='Rejected'
  ) GROUP BY employee_id,work_date");
  Exec(c,t,@"CREATE TRIGGER overhead_time_insert_guard BEFORE INSERT ON overhead_time WHEN EXISTS(SELECT 1 FROM work_submissions WHERE operation_key=NEW.operation_key) OR coalesce((SELECT minutes FROM combined_daily_time WHERE employee_id=NEW.employee_id AND work_date=NEW.work_date),0)+NEW.minutes>1440 BEGIN SELECT RAISE(ABORT,'Duplicate operation or combined daily time limit'); END");
  Exec(c,t,@"CREATE TRIGGER project_overhead_time_guard BEFORE INSERT ON work_submissions WHEN EXISTS(SELECT 1 FROM overhead_time WHERE operation_key=NEW.operation_key) OR (NEW.kind='Time' AND coalesce((SELECT minutes FROM combined_daily_time WHERE employee_id=NEW.employee_id AND work_date=NEW.work_date),0)+NEW.minutes>1440) BEGIN SELECT RAISE(ABORT,'Duplicate operation or combined daily time limit'); END");
  Exec(c,t,@"CREATE TRIGGER overhead_review_guard BEFORE INSERT ON overhead_reviews WHEN NOT EXISTS(SELECT 1 FROM overhead_time s WHERE s.id=NEW.submission_id AND ((s.submitted_by!=NEW.reviewed_by AND NEW.owner_exception_event_id IS NULL) OR (s.submitted_by=NEW.reviewed_by AND NEW.decision='Approved' AND EXISTS(SELECT 1 FROM owner_approval_current o WHERE o.owner_id=NEW.reviewed_by AND o.id=NEW.owner_exception_event_id)))) BEGIN SELECT RAISE(ABORT,'Independent review or authorized owner exception required'); END");
  Exec(c,t,"PRAGMA user_version=29");
 }
 static void UpgradeToV30(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,@"CREATE TABLE project_parties(id INTEGER PRIMARY KEY,project_id INTEGER NOT NULL REFERENCES projects(id) ON DELETE RESTRICT,client_id INTEGER NOT NULL REFERENCES clients(id) ON DELETE RESTRICT,contact_id INTEGER REFERENCES contacts(id) ON DELETE RESTRICT,role TEXT NOT NULL CHECK(role IN ('Client','Owner','Architect','Designer','Contractor','Consultant','Other')),party_name TEXT NOT NULL,contact_name TEXT NOT NULL,proposal_hash TEXT NOT NULL CHECK(length(proposal_hash)=64),note TEXT NOT NULL CHECK(length(trim(note)) BETWEEN 1 AND 1000),recorded_by INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE INDEX ix_project_parties_project ON project_parties(project_id,id)");
  Exec(c,t,@"CREATE TABLE project_party_retirements(party_id INTEGER PRIMARY KEY REFERENCES project_parties(id) ON DELETE RESTRICT,note TEXT NOT NULL CHECK(length(trim(note)) BETWEEN 1 AND 1000),recorded_by INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL)");
  foreach(var table in new[]{"project_parties","project_party_retirements"}){
   Exec(c,t,$"CREATE TRIGGER {table}_immutable BEFORE UPDATE ON {table} BEGIN SELECT RAISE(ABORT,'Party evidence immutable'); END");
   Exec(c,t,$"CREATE TRIGGER {table}_no_delete BEFORE DELETE ON {table} BEGIN SELECT RAISE(ABORT,'Party evidence retained'); END");
  }
  Exec(c,t,@"CREATE TRIGGER project_party_insert_guard BEFORE INSERT ON project_parties WHEN NOT EXISTS(SELECT 1 FROM clients c WHERE c.id=NEW.client_id AND c.status='Active') OR (NEW.contact_id IS NOT NULL AND NOT EXISTS(SELECT 1 FROM contacts c WHERE c.id=NEW.contact_id AND c.client_id=NEW.client_id)) OR NOT EXISTS(SELECT 1 FROM projects p JOIN engagements e ON e.id=p.engagement_id JOIN proposals s ON s.id=e.proposal_id WHERE p.id=NEW.project_id AND s.state='Accepted' AND s.snapshot_hash=NEW.proposal_hash AND (NEW.role!='Client' OR s.client_id=NEW.client_id)) OR EXISTS(SELECT 1 FROM project_parties p WHERE p.project_id=NEW.project_id AND p.client_id=NEW.client_id AND p.contact_id IS NEW.contact_id AND p.role=NEW.role AND NOT EXISTS(SELECT 1 FROM project_party_retirements r WHERE r.party_id=p.id)) BEGIN SELECT RAISE(ABORT,'Invalid or duplicate project party'); END");
  Exec(c,t,"PRAGMA user_version=30");
 }
 static void UpgradeToV31(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,@"CREATE TABLE party_declaration_reviews(id INTEGER PRIMARY KEY,party_id INTEGER NOT NULL REFERENCES project_parties(id) ON DELETE RESTRICT,document_id INTEGER NOT NULL REFERENCES project_documents(id) ON DELETE RESTRICT,document_hash TEXT NOT NULL CHECK(length(document_hash)=64),decision TEXT NOT NULL CHECK(decision IN ('ReviewedNoConflict','Concern','Unverified')),note TEXT NOT NULL CHECK(length(trim(note)) BETWEEN 1 AND 4000),reviewed_by INTEGER NOT NULL REFERENCES users(id),reviewed_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE INDEX ix_party_declaration ON party_declaration_reviews(party_id,id)");
  Exec(c,t,"CREATE TRIGGER party_declaration_immutable BEFORE UPDATE ON party_declaration_reviews BEGIN SELECT RAISE(ABORT,'Declaration review immutable'); END");
  Exec(c,t,"CREATE TRIGGER party_declaration_no_delete BEFORE DELETE ON party_declaration_reviews BEGIN SELECT RAISE(ABORT,'Declaration evidence retained'); END");
  Exec(c,t,@"CREATE TRIGGER party_declaration_insert_guard BEFORE INSERT ON party_declaration_reviews WHEN NOT EXISTS(SELECT 1 FROM project_parties p JOIN project_documents d ON d.project_id=p.project_id WHERE p.id=NEW.party_id AND d.id=NEW.document_id AND d.file_hash=NEW.document_hash AND d.classification='Restricted' AND d.category='Contracts' AND lower(substr(d.file_name,-4))='.pdf' AND substr(d.file_bytes,1,5)=X'255044462D' AND NOT EXISTS(SELECT 1 FROM project_documents x WHERE x.supersedes_id=d.id) AND NOT EXISTS(SELECT 1 FROM project_party_retirements r WHERE r.party_id=p.id)) BEGIN SELECT RAISE(ABORT,'Current restricted declaration PDF and active party required'); END");
  Exec(c,t,@"CREATE VIEW project_party_evidence_revision AS SELECT p.id AS project_id,(SELECT count(*) FROM project_parties a WHERE a.project_id=p.id)+(SELECT count(*) FROM project_party_retirements r JOIN project_parties a ON a.id=r.party_id WHERE a.project_id=p.id)+(SELECT count(*) FROM party_declaration_reviews d JOIN project_parties a ON a.id=d.party_id WHERE a.project_id=p.id) AS revision FROM projects p");
  Exec(c,t,@"CREATE VIEW party_declaration_current AS SELECT r.*,CASE WHEN EXISTS(SELECT 1 FROM project_documents d WHERE d.id=r.document_id AND d.file_hash=r.document_hash AND NOT EXISTS(SELECT 1 FROM project_documents x WHERE x.supersedes_id=d.id)) THEN r.decision ELSE 'Superseded' END AS current_status FROM party_declaration_reviews r WHERE r.id=(SELECT max(x.id) FROM party_declaration_reviews x WHERE x.party_id=r.party_id)");
  Exec(c,t,"ALTER TABLE project_conflict_reviews ADD COLUMN party_revision INTEGER NOT NULL DEFAULT 0 CHECK(party_revision>=0)");
  Exec(c,t,@"CREATE TRIGGER conflict_party_revision_guard BEFORE INSERT ON project_conflict_reviews WHEN NEW.party_revision IS NOT (SELECT revision FROM project_party_evidence_revision WHERE project_id=NEW.project_id) BEGIN SELECT RAISE(ABORT,'Current party evidence revision required'); END");
  Exec(c,t,"DROP VIEW project_conflict_cleared");
  Exec(c,t,@"CREATE VIEW project_conflict_cleared AS SELECT p.id AS project_id,r.id AS review_id FROM projects p JOIN engagements e ON e.id=p.engagement_id JOIN proposals s ON s.id=e.proposal_id JOIN project_conflict_current r ON r.project_id=p.id AND r.proposal_hash=s.snapshot_hash JOIN jurisdiction_policy_current j ON j.id=r.jurisdiction_event_id JOIN project_party_evidence_revision v ON v.project_id=p.id AND v.revision=r.party_revision WHERE r.disposition='Clear' AND s.state='Accepted' AND NOT EXISTS(SELECT 1 FROM project_parties a LEFT JOIN party_declaration_current d ON d.party_id=a.id WHERE a.project_id=p.id AND NOT EXISTS(SELECT 1 FROM project_party_retirements x WHERE x.party_id=a.id) AND ((a.role IN ('Architect','Designer','Contractor') AND coalesce(d.current_status,'Missing')!='ReviewedNoConflict') OR (d.id IS NOT NULL AND d.current_status!='ReviewedNoConflict')))");
  Exec(c,t,"PRAGMA user_version=31");
 }
 static void UpgradeToV32(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES('Projects.Closeout')");
  Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,'Projects.Closeout',1 FROM roles WHERE name='Administrator'");
  Exec(c,t,@"CREATE TABLE project_lifecycle_events(id INTEGER PRIMARY KEY,project_id INTEGER NOT NULL REFERENCES projects(id) ON DELETE RESTRICT,state TEXT NOT NULL CHECK(state IN ('OperationalClosed','Active')),note TEXT NOT NULL CHECK(length(trim(note)) BETWEEN 1 AND 1000),actor_id INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE INDEX ix_project_lifecycle ON project_lifecycle_events(project_id,id)");
  Exec(c,t,"CREATE TRIGGER project_lifecycle_immutable BEFORE UPDATE ON project_lifecycle_events BEGIN SELECT RAISE(ABORT,'Lifecycle history immutable'); END");
  Exec(c,t,"CREATE TRIGGER project_lifecycle_no_delete BEFORE DELETE ON project_lifecycle_events BEGIN SELECT RAISE(ABORT,'Lifecycle history retained'); END");
  Exec(c,t,@"CREATE VIEW project_operational_state AS SELECT p.id AS project_id,coalesce((SELECT x.state FROM project_lifecycle_events x WHERE x.project_id=p.id ORDER BY x.id DESC LIMIT 1),p.state) AS state FROM projects p");
  Exec(c,t,@"CREATE TRIGGER project_lifecycle_insert_guard BEFORE INSERT ON project_lifecycle_events WHEN NOT EXISTS(SELECT 1 FROM projects p JOIN project_operational_state v ON v.project_id=p.id JOIN project_start_authorizations a ON a.project_id=p.id JOIN project_agreements g ON g.id=a.agreement_id AND g.project_id=p.id JOIN engagements e ON e.id=p.engagement_id JOIN proposals s ON s.id=e.proposal_id JOIN clients cl ON cl.id=s.client_id JOIN project_conflict_cleared r ON r.project_id=p.id WHERE p.id=NEW.project_id AND p.state='Active' AND g.issued_hash=s.snapshot_hash AND ((NEW.state='OperationalClosed' AND v.state='Active' AND (SELECT count(*) FROM project_setup_items x WHERE x.project_id=p.id AND x.complete=1)=4 AND NOT EXISTS(SELECT 1 FROM project_tasks w JOIN project_phases h ON h.id=w.phase_id WHERE h.project_id=p.id AND w.state!='Completed') AND NOT EXISTS(SELECT 1 FROM project_quality_items i WHERE i.project_id=p.id AND NOT EXISTS(SELECT 1 FROM project_quality_closures x WHERE x.item_id=i.id)) AND NOT EXISTS(SELECT 1 FROM project_scope_changes s WHERE s.project_id=p.id AND NOT EXISTS(SELECT 1 FROM project_scope_decisions d WHERE d.change_id=s.id)) AND NOT EXISTS(SELECT 1 FROM work_submissions s JOIN project_tasks w ON w.id=s.task_id JOIN project_phases h ON h.id=w.phase_id WHERE h.project_id=p.id AND NOT EXISTS(SELECT 1 FROM work_reviews r WHERE r.submission_id=s.id))) OR (NEW.state='Active' AND v.state='OperationalClosed' AND cl.status='Active'))) BEGIN SELECT RAISE(ABORT,'Invalid project lifecycle transition'); END");
  Exec(c,t,@"CREATE TRIGGER lifecycle_phase_insert_guard BEFORE INSERT ON project_phases WHEN EXISTS(SELECT 1 FROM project_operational_state v WHERE v.project_id=NEW.project_id AND v.state='OperationalClosed') BEGIN SELECT RAISE(ABORT,'Operationally closed project requires reopening'); END");
  Exec(c,t,@"CREATE TRIGGER lifecycle_phase_update_guard BEFORE UPDATE ON project_phases WHEN EXISTS(SELECT 1 FROM project_operational_state v WHERE v.project_id=OLD.project_id AND v.state='OperationalClosed') BEGIN SELECT RAISE(ABORT,'Operationally closed project requires reopening'); END");
  Exec(c,t,@"CREATE TRIGGER lifecycle_task_insert_guard BEFORE INSERT ON project_tasks WHEN EXISTS(SELECT 1 FROM project_operational_state v WHERE v.project_id=(SELECT project_id FROM project_phases WHERE id=NEW.phase_id) AND v.state='OperationalClosed') BEGIN SELECT RAISE(ABORT,'Operationally closed project requires reopening'); END");
  Exec(c,t,@"CREATE TRIGGER lifecycle_task_update_guard BEFORE UPDATE ON project_tasks WHEN EXISTS(SELECT 1 FROM project_operational_state v WHERE v.project_id=(SELECT project_id FROM project_phases WHERE id=OLD.phase_id) AND v.state='OperationalClosed') BEGIN SELECT RAISE(ABORT,'Operationally closed project requires reopening'); END");
  Exec(c,t,@"CREATE TRIGGER lifecycle_work_insert_guard BEFORE INSERT ON work_submissions WHEN EXISTS(SELECT 1 FROM project_operational_state v WHERE v.project_id=(SELECT h.project_id FROM project_tasks w JOIN project_phases h ON h.id=w.phase_id WHERE w.id=NEW.task_id) AND v.state='OperationalClosed') BEGIN SELECT RAISE(ABORT,'Operationally closed project requires reopening'); END");
  Exec(c,t,@"CREATE TRIGGER lifecycle_scope_authorize_guard BEFORE INSERT ON project_scope_decisions WHEN NEW.decision='Authorized' AND EXISTS(SELECT 1 FROM project_operational_state v WHERE v.project_id=(SELECT project_id FROM project_scope_changes WHERE id=NEW.change_id) AND v.state='OperationalClosed') BEGIN SELECT RAISE(ABORT,'Operationally closed project requires reopening'); END");
  Exec(c,t,"PRAGMA user_version=32");
 }
 static void UpgradeToV33(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,@"CREATE TABLE task_cancellations(task_id INTEGER PRIMARY KEY REFERENCES project_tasks(id) ON DELETE RESTRICT,plan_revision INTEGER NOT NULL CHECK(plan_revision>=1),reason TEXT NOT NULL CHECK(length(trim(reason)) BETWEEN 1 AND 1000),actor_id INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE TRIGGER task_cancellation_immutable BEFORE UPDATE ON task_cancellations BEGIN SELECT RAISE(ABORT,'Cancellation history immutable'); END");
  Exec(c,t,"CREATE TRIGGER task_cancellation_no_delete BEFORE DELETE ON task_cancellations BEGIN SELECT RAISE(ABORT,'Cancellation history retained'); END");
  Exec(c,t,@"CREATE TRIGGER task_cancellation_insert_guard BEFORE INSERT ON task_cancellations WHEN NOT EXISTS(SELECT 1 FROM project_tasks w JOIN project_phases h ON h.id=w.phase_id JOIN project_operational_state v ON v.project_id=h.project_id WHERE w.id=NEW.task_id AND w.revision=NEW.plan_revision AND w.state='Planned' AND v.state IN ('Pending','Active') AND NOT EXISTS(SELECT 1 FROM work_submissions s WHERE s.task_id=w.id)) BEGIN SELECT RAISE(ABORT,'Current unstarted task required'); END");
  Exec(c,t,@"CREATE TRIGGER cancelled_task_update_guard BEFORE UPDATE ON project_tasks WHEN EXISTS(SELECT 1 FROM task_cancellations z WHERE z.task_id=OLD.id) BEGIN SELECT RAISE(ABORT,'Cancelled task immutable'); END");
  Exec(c,t,@"CREATE TRIGGER cancelled_task_work_guard BEFORE INSERT ON work_submissions WHEN EXISTS(SELECT 1 FROM task_cancellations z WHERE z.task_id=NEW.task_id) BEGIN SELECT RAISE(ABORT,'Cancelled task cannot receive work'); END");
  Exec(c,t,"DROP TRIGGER project_lifecycle_insert_guard");
  Exec(c,t,@"CREATE TRIGGER project_lifecycle_insert_guard BEFORE INSERT ON project_lifecycle_events WHEN NOT EXISTS(SELECT 1 FROM projects p JOIN project_operational_state v ON v.project_id=p.id JOIN project_start_authorizations a ON a.project_id=p.id JOIN project_agreements g ON g.id=a.agreement_id AND g.project_id=p.id JOIN engagements e ON e.id=p.engagement_id JOIN proposals s ON s.id=e.proposal_id JOIN clients cl ON cl.id=s.client_id JOIN project_conflict_cleared r ON r.project_id=p.id WHERE p.id=NEW.project_id AND p.state='Active' AND g.issued_hash=s.snapshot_hash AND ((NEW.state='OperationalClosed' AND v.state='Active' AND (SELECT count(*) FROM project_setup_items x WHERE x.project_id=p.id AND x.complete=1)=4 AND NOT EXISTS(SELECT 1 FROM project_tasks w JOIN project_phases h ON h.id=w.phase_id WHERE h.project_id=p.id AND w.state!='Completed' AND NOT EXISTS(SELECT 1 FROM task_cancellations z WHERE z.task_id=w.id)) AND NOT EXISTS(SELECT 1 FROM project_quality_items i WHERE i.project_id=p.id AND NOT EXISTS(SELECT 1 FROM project_quality_closures x WHERE x.item_id=i.id)) AND NOT EXISTS(SELECT 1 FROM project_scope_changes s WHERE s.project_id=p.id AND NOT EXISTS(SELECT 1 FROM project_scope_decisions d WHERE d.change_id=s.id)) AND NOT EXISTS(SELECT 1 FROM work_submissions s JOIN project_tasks w ON w.id=s.task_id JOIN project_phases h ON h.id=w.phase_id WHERE h.project_id=p.id AND NOT EXISTS(SELECT 1 FROM work_reviews r WHERE r.submission_id=s.id))) OR (NEW.state='Active' AND v.state='OperationalClosed' AND cl.status='Active'))) BEGIN SELECT RAISE(ABORT,'Invalid project lifecycle transition'); END");
  Exec(c,t,"PRAGMA user_version=33");
 }
 static void UpgradeToV34(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,@"CREATE TABLE task_discontinuations(task_id INTEGER PRIMARY KEY REFERENCES project_tasks(id) ON DELETE RESTRICT,task_revision INTEGER NOT NULL CHECK(task_revision>=1),stopped_on TEXT NOT NULL CHECK(length(stopped_on)=10 AND date(stopped_on,'+0 days') IS stopped_on),reason TEXT NOT NULL CHECK(length(trim(reason)) BETWEEN 1 AND 1000),actor_id INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE TRIGGER task_discontinuation_immutable BEFORE UPDATE ON task_discontinuations BEGIN SELECT RAISE(ABORT,'Discontinuation history immutable'); END");
  Exec(c,t,"CREATE TRIGGER task_discontinuation_no_delete BEFORE DELETE ON task_discontinuations BEGIN SELECT RAISE(ABORT,'Discontinuation history retained'); END");
  Exec(c,t,@"CREATE TRIGGER task_discontinuation_insert_guard BEFORE INSERT ON task_discontinuations WHEN NEW.stopped_on!=date('now','localtime') OR NOT EXISTS(SELECT 1 FROM project_tasks w JOIN project_phases h ON h.id=w.phase_id JOIN project_operational_state v ON v.project_id=h.project_id JOIN project_start_authorizations a ON a.project_id=h.project_id WHERE w.id=NEW.task_id AND w.revision=NEW.task_revision AND w.state='InProgress' AND v.state='Active' AND NOT EXISTS(SELECT 1 FROM task_cancellations z WHERE z.task_id=w.id)) BEGIN SELECT RAISE(ABORT,'Current started task and local stop date required'); END");
  Exec(c,t,@"CREATE TRIGGER discontinued_task_update_guard BEFORE UPDATE ON project_tasks WHEN EXISTS(SELECT 1 FROM task_discontinuations d WHERE d.task_id=OLD.id) BEGIN SELECT RAISE(ABORT,'Discontinued task immutable'); END");
  Exec(c,t,@"CREATE TRIGGER discontinued_task_work_guard BEFORE INSERT ON work_submissions WHEN EXISTS(SELECT 1 FROM task_discontinuations d WHERE d.task_id=NEW.task_id AND NEW.work_date>d.stopped_on) BEGIN SELECT RAISE(ABORT,'Work date after task discontinuation'); END");
  Exec(c,t,"DROP TRIGGER project_lifecycle_insert_guard");
  Exec(c,t,@"CREATE TRIGGER project_lifecycle_insert_guard BEFORE INSERT ON project_lifecycle_events WHEN NOT EXISTS(SELECT 1 FROM projects p JOIN project_operational_state v ON v.project_id=p.id JOIN project_start_authorizations a ON a.project_id=p.id JOIN project_agreements g ON g.id=a.agreement_id AND g.project_id=p.id JOIN engagements e ON e.id=p.engagement_id JOIN proposals s ON s.id=e.proposal_id JOIN clients cl ON cl.id=s.client_id JOIN project_conflict_cleared r ON r.project_id=p.id WHERE p.id=NEW.project_id AND p.state='Active' AND g.issued_hash=s.snapshot_hash AND ((NEW.state='OperationalClosed' AND v.state='Active' AND (SELECT count(*) FROM project_setup_items x WHERE x.project_id=p.id AND x.complete=1)=4 AND NOT EXISTS(SELECT 1 FROM project_tasks w JOIN project_phases h ON h.id=w.phase_id WHERE h.project_id=p.id AND w.state!='Completed' AND NOT EXISTS(SELECT 1 FROM task_cancellations z WHERE z.task_id=w.id) AND NOT EXISTS(SELECT 1 FROM task_discontinuations d WHERE d.task_id=w.id)) AND NOT EXISTS(SELECT 1 FROM project_quality_items i WHERE i.project_id=p.id AND NOT EXISTS(SELECT 1 FROM project_quality_closures x WHERE x.item_id=i.id)) AND NOT EXISTS(SELECT 1 FROM project_scope_changes s WHERE s.project_id=p.id AND NOT EXISTS(SELECT 1 FROM project_scope_decisions d WHERE d.change_id=s.id)) AND NOT EXISTS(SELECT 1 FROM work_submissions s JOIN project_tasks w ON w.id=s.task_id JOIN project_phases h ON h.id=w.phase_id WHERE h.project_id=p.id AND NOT EXISTS(SELECT 1 FROM work_reviews r WHERE r.submission_id=s.id))) OR (NEW.state='Active' AND v.state='OperationalClosed' AND cl.status='Active'))) BEGIN SELECT RAISE(ABORT,'Invalid project lifecycle transition'); END");
  Exec(c,t,"PRAGMA user_version=34");
 }
 static void UpgradeToV35(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"ALTER TABLE work_submissions ADD COLUMN replaces_submission_id INTEGER REFERENCES work_submissions(id) ON DELETE RESTRICT");
  Exec(c,t,"CREATE UNIQUE INDEX ix_work_replacement ON work_submissions(replaces_submission_id) WHERE replaces_submission_id IS NOT NULL");
  Exec(c,t,@"CREATE TRIGGER work_replacement_insert_guard BEFORE INSERT ON work_submissions WHEN NEW.replaces_submission_id IS NOT NULL AND NOT EXISTS(SELECT 1 FROM work_submissions s JOIN work_reviews r ON r.submission_id=s.id JOIN employees e ON e.id=s.employee_id JOIN project_tasks w ON w.id=s.task_id JOIN project_phases h ON h.id=w.phase_id JOIN project_operational_state v ON v.project_id=h.project_id JOIN project_start_authorizations a ON a.project_id=h.project_id WHERE s.id=NEW.replaces_submission_id AND r.decision='Rejected' AND s.employee_id=NEW.employee_id AND s.task_id=NEW.task_id AND s.kind=NEW.kind AND e.active=1 AND e.user_id=NEW.submitted_by AND w.employee_id=NEW.employee_id AND w.state IN ('InProgress','Completed') AND v.state='Active' AND NEW.work_date BETWEEN w.start_on AND w.end_on AND NEW.work_date<=date('now','localtime') AND date(NEW.work_date,'+0 days') IS NEW.work_date AND NOT EXISTS(SELECT 1 FROM work_billing_classifications b WHERE b.submission_id=s.id) AND NOT EXISTS(SELECT 1 FROM invoice_draft_lines l WHERE l.source_id=s.id)) BEGIN SELECT RAISE(ABORT,'Rejected own work replacement required'); END");
  Exec(c,t,@"CREATE TRIGGER work_replacement_order_guard AFTER INSERT ON work_submissions WHEN NEW.replaces_submission_id IS NOT NULL AND NEW.id<=NEW.replaces_submission_id BEGIN SELECT RAISE(ABORT,'Replacement must follow original'); END");
  Exec(c,t,"PRAGMA user_version=35");
 }
 static void UpgradeToV36(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"ALTER TABLE overhead_time ADD COLUMN replaces_submission_id INTEGER REFERENCES overhead_time(id) ON DELETE RESTRICT");
  Exec(c,t,"CREATE UNIQUE INDEX ix_overhead_replacement ON overhead_time(replaces_submission_id) WHERE replaces_submission_id IS NOT NULL");
  Exec(c,t,@"CREATE TRIGGER overhead_replacement_insert_guard BEFORE INSERT ON overhead_time WHEN NEW.replaces_submission_id IS NOT NULL AND NOT EXISTS(SELECT 1 FROM overhead_time s JOIN overhead_reviews r ON r.submission_id=s.id JOIN employees e ON e.id=s.employee_id WHERE s.id=NEW.replaces_submission_id AND r.decision='Rejected' AND s.employee_id=NEW.employee_id AND e.active=1 AND e.user_id=NEW.submitted_by AND NEW.work_date>='1900-01-01' AND NEW.work_date<=date('now','localtime') AND date(NEW.work_date,'+0 days') IS NEW.work_date) BEGIN SELECT RAISE(ABORT,'Rejected own overhead replacement required'); END");
  Exec(c,t,@"CREATE TRIGGER overhead_replacement_order_guard AFTER INSERT ON overhead_time WHEN NEW.replaces_submission_id IS NOT NULL AND NEW.id<=NEW.replaces_submission_id BEGIN SELECT RAISE(ABORT,'Replacement must follow original'); END");
  Exec(c,t,"PRAGMA user_version=36");
 }
 static void UpgradeToV37(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES('Work.Correct')");
  Exec(c,t,"INSERT OR IGNORE INTO role_permissions(role_id,permission_code,allowed) SELECT id,'Work.Correct',1 FROM roles WHERE name='Administrator'");
  Exec(c,t,@"CREATE TABLE work_invalidations(submission_id INTEGER PRIMARY KEY REFERENCES work_submissions(id) ON DELETE RESTRICT,reason TEXT NOT NULL CHECK(length(trim(reason)) BETWEEN 1 AND 1000),actor_id INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE TRIGGER work_invalidation_immutable BEFORE UPDATE ON work_invalidations BEGIN SELECT RAISE(ABORT,'Invalidation history immutable'); END");
  Exec(c,t,"CREATE TRIGGER work_invalidation_no_delete BEFORE DELETE ON work_invalidations BEGIN SELECT RAISE(ABORT,'Invalidation history retained'); END");
  Exec(c,t,@"CREATE TRIGGER work_invalidation_insert_guard BEFORE INSERT ON work_invalidations WHEN NOT EXISTS(SELECT 1 FROM work_submissions s JOIN work_reviews r ON r.submission_id=s.id JOIN employees e ON e.id=s.employee_id JOIN project_tasks w ON w.id=s.task_id JOIN project_phases h ON h.id=w.phase_id JOIN project_operational_state v ON v.project_id=h.project_id WHERE s.id=NEW.submission_id AND r.decision='Approved' AND s.submitted_by!=NEW.actor_id AND (e.user_id IS NULL OR e.user_id!=NEW.actor_id) AND v.state='Active' AND NOT EXISTS(SELECT 1 FROM invoice_draft_lines l WHERE l.source_id=s.id)) BEGIN SELECT RAISE(ABORT,'Independent approved unallocated active-project work required'); END");
  Exec(c,t,@"CREATE TRIGGER invalidated_work_classify_guard BEFORE INSERT ON work_billing_classifications WHEN EXISTS(SELECT 1 FROM work_invalidations i WHERE i.submission_id=NEW.submission_id) BEGIN SELECT RAISE(ABORT,'Invalidated work cannot be classified'); END");
  Exec(c,t,@"CREATE TRIGGER invalidated_work_invoice_guard BEFORE INSERT ON invoice_draft_lines WHEN EXISTS(SELECT 1 FROM work_invalidations i WHERE i.submission_id=NEW.source_id) BEGIN SELECT RAISE(ABORT,'Invalidated work cannot be allocated'); END");
  Exec(c,t,"DROP TRIGGER work_replacement_insert_guard");
  Exec(c,t,@"CREATE TRIGGER work_replacement_insert_guard BEFORE INSERT ON work_submissions WHEN NEW.replaces_submission_id IS NOT NULL AND NOT EXISTS(SELECT 1 FROM work_submissions s JOIN work_reviews r ON r.submission_id=s.id JOIN employees e ON e.id=s.employee_id JOIN project_tasks w ON w.id=s.task_id JOIN project_phases h ON h.id=w.phase_id JOIN project_operational_state v ON v.project_id=h.project_id JOIN project_start_authorizations a ON a.project_id=h.project_id WHERE s.id=NEW.replaces_submission_id AND (r.decision='Rejected' OR EXISTS(SELECT 1 FROM work_invalidations i WHERE i.submission_id=s.id)) AND s.employee_id=NEW.employee_id AND s.task_id=NEW.task_id AND s.kind=NEW.kind AND e.active=1 AND e.user_id=NEW.submitted_by AND w.employee_id=NEW.employee_id AND w.state IN ('InProgress','Completed') AND v.state='Active' AND NEW.work_date BETWEEN w.start_on AND w.end_on AND NEW.work_date<=date('now','localtime') AND date(NEW.work_date,'+0 days') IS NEW.work_date AND (r.decision='Approved' OR NOT EXISTS(SELECT 1 FROM work_billing_classifications b WHERE b.submission_id=s.id)) AND NOT EXISTS(SELECT 1 FROM invoice_draft_lines l WHERE l.source_id=s.id)) BEGIN SELECT RAISE(ABORT,'Rejected own work replacement required'); END");
  Exec(c,t,"DROP VIEW combined_daily_time");
  Exec(c,t,@"CREATE VIEW combined_daily_time AS SELECT employee_id,work_date,sum(minutes) minutes FROM (
   SELECT s.employee_id,s.work_date,s.minutes FROM work_submissions s LEFT JOIN work_reviews r ON r.submission_id=s.id WHERE s.kind='Time' AND coalesce(r.decision,'Submitted')!='Rejected' AND NOT EXISTS(SELECT 1 FROM work_invalidations i WHERE i.submission_id=s.id)
   UNION ALL SELECT s.employee_id,s.work_date,s.minutes FROM overhead_time s LEFT JOIN overhead_reviews r ON r.submission_id=s.id WHERE coalesce(r.decision,'Submitted')!='Rejected'
  ) GROUP BY employee_id,work_date");
  Exec(c,t,"PRAGMA user_version=37");
 }
 static void UpgradeToV38(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,@"CREATE TABLE overhead_invalidations(submission_id INTEGER PRIMARY KEY REFERENCES overhead_time(id) ON DELETE RESTRICT,reason TEXT NOT NULL CHECK(length(trim(reason)) BETWEEN 1 AND 1000),actor_id INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE TRIGGER overhead_invalidation_immutable BEFORE UPDATE ON overhead_invalidations BEGIN SELECT RAISE(ABORT,'Overhead invalidation history immutable'); END");
  Exec(c,t,"CREATE TRIGGER overhead_invalidation_no_delete BEFORE DELETE ON overhead_invalidations BEGIN SELECT RAISE(ABORT,'Overhead invalidation history retained'); END");
  Exec(c,t,@"CREATE TRIGGER overhead_invalidation_insert_guard BEFORE INSERT ON overhead_invalidations WHEN NOT EXISTS(SELECT 1 FROM overhead_time s JOIN overhead_reviews r ON r.submission_id=s.id JOIN employees e ON e.id=s.employee_id WHERE s.id=NEW.submission_id AND r.decision='Approved' AND s.submitted_by!=NEW.actor_id AND (e.user_id IS NULL OR e.user_id!=NEW.actor_id)) BEGIN SELECT RAISE(ABORT,'Independent approved overhead required'); END");
  Exec(c,t,"DROP TRIGGER overhead_replacement_insert_guard");
  Exec(c,t,@"CREATE TRIGGER overhead_replacement_insert_guard BEFORE INSERT ON overhead_time WHEN NEW.replaces_submission_id IS NOT NULL AND NOT EXISTS(SELECT 1 FROM overhead_time s JOIN overhead_reviews r ON r.submission_id=s.id JOIN employees e ON e.id=s.employee_id WHERE s.id=NEW.replaces_submission_id AND (r.decision='Rejected' OR EXISTS(SELECT 1 FROM overhead_invalidations i WHERE i.submission_id=s.id)) AND s.employee_id=NEW.employee_id AND e.active=1 AND e.user_id=NEW.submitted_by AND NEW.work_date>='1900-01-01' AND NEW.work_date<=date('now','localtime') AND date(NEW.work_date,'+0 days') IS NEW.work_date) BEGIN SELECT RAISE(ABORT,'Rejected or invalidated own overhead replacement required'); END");
  Exec(c,t,"DROP VIEW combined_daily_time");
  Exec(c,t,@"CREATE VIEW combined_daily_time AS SELECT employee_id,work_date,sum(minutes) minutes FROM (
   SELECT s.employee_id,s.work_date,s.minutes FROM work_submissions s LEFT JOIN work_reviews r ON r.submission_id=s.id WHERE s.kind='Time' AND coalesce(r.decision,'Submitted')!='Rejected' AND NOT EXISTS(SELECT 1 FROM work_invalidations i WHERE i.submission_id=s.id)
   UNION ALL SELECT s.employee_id,s.work_date,s.minutes FROM overhead_time s LEFT JOIN overhead_reviews r ON r.submission_id=s.id WHERE coalesce(r.decision,'Submitted')!='Rejected' AND NOT EXISTS(SELECT 1 FROM overhead_invalidations i WHERE i.submission_id=s.id)
  ) GROUP BY employee_id,work_date");
  Exec(c,t,"PRAGMA user_version=38");
 }
 static void UpgradeToV39(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,@"CREATE TABLE attendance_corrections(id INTEGER PRIMARY KEY,session_id INTEGER NOT NULL REFERENCES employee_attendance(id) ON DELETE RESTRICT,expected_correction_id INTEGER REFERENCES attendance_corrections(id) ON DELETE RESTRICT,clock_in INTEGER NOT NULL CHECK(typeof(clock_in)='integer' AND clock_in>=-2208988800),clock_out INTEGER NOT NULL CHECK(typeof(clock_out)='integer' AND clock_out>=clock_in),reason TEXT NOT NULL CHECK(length(trim(reason)) BETWEEN 1 AND 1000),actor_id INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL)");
  Exec(c,t,"CREATE INDEX ix_attendance_correction ON attendance_corrections(session_id,id)");
  Exec(c,t,@"CREATE VIEW effective_attendance AS SELECT a.id,a.employee_id,a.actor_id,a.clock_in original_in,a.clock_out original_out,coalesce(k.clock_in,a.clock_in) clock_in,coalesce(k.clock_out,a.clock_out) clock_out,k.id correction_id FROM employee_attendance a LEFT JOIN attendance_corrections k ON k.id=(SELECT max(z.id) FROM attendance_corrections z WHERE z.session_id=a.id)");
  Exec(c,t,"CREATE TRIGGER attendance_correction_immutable BEFORE UPDATE ON attendance_corrections BEGIN SELECT RAISE(ABORT,'Attendance correction history immutable'); END");
  Exec(c,t,"CREATE TRIGGER attendance_correction_no_delete BEFORE DELETE ON attendance_corrections BEGIN SELECT RAISE(ABORT,'Attendance correction history retained'); END");
  Exec(c,t,@"CREATE TRIGGER attendance_correction_insert_guard BEFORE INSERT ON attendance_corrections WHEN NEW.clock_out>unixepoch() OR NOT EXISTS(SELECT 1 FROM effective_attendance a JOIN employees e ON e.id=a.employee_id WHERE a.id=NEW.session_id AND a.correction_id IS NEW.expected_correction_id AND a.actor_id!=NEW.actor_id AND (e.user_id IS NULL OR e.user_id!=NEW.actor_id) AND NOT EXISTS(SELECT 1 FROM effective_attendance b WHERE b.employee_id=a.employee_id AND b.id!=a.id AND NEW.clock_in<coalesce(b.clock_out,9223372036854775807) AND NEW.clock_out>b.clock_in)) BEGIN SELECT RAISE(ABORT,'Independent current nonoverlapping attendance correction required'); END");
  Exec(c,t,"CREATE TRIGGER attendance_correction_order_guard AFTER INSERT ON attendance_corrections WHEN NEW.expected_correction_id IS NOT NULL AND NEW.id<=NEW.expected_correction_id BEGIN SELECT RAISE(ABORT,'Correction must follow prior revision'); END");
  Exec(c,t,"DROP INDEX ux_open_attendance");
  Exec(c,t,@"CREATE TRIGGER effective_attendance_insert_guard BEFORE INSERT ON employee_attendance WHEN NEW.clock_out IS NOT NULL OR typeof(NEW.clock_in)!='integer' OR NEW.clock_in< -2208988800 OR NEW.clock_in>unixepoch() OR EXISTS(SELECT 1 FROM effective_attendance a WHERE a.employee_id=NEW.employee_id AND (a.clock_out IS NULL OR a.clock_out>NEW.clock_in)) BEGIN SELECT RAISE(ABORT,'Open attendance or clock review required'); END");
  Exec(c,t,@"CREATE TRIGGER effective_attendance_close_guard BEFORE UPDATE OF clock_out ON employee_attendance WHEN typeof(NEW.clock_out)!='integer' OR NEW.clock_out>unixepoch() OR EXISTS(SELECT 1 FROM attendance_corrections k WHERE k.session_id=OLD.id) OR EXISTS(SELECT 1 FROM effective_attendance a WHERE a.employee_id=OLD.employee_id AND a.id!=OLD.id AND OLD.clock_in<coalesce(a.clock_out,9223372036854775807) AND NEW.clock_out>a.clock_in) BEGIN SELECT RAISE(ABORT,'Corrected attendance or overlap requires review'); END");
  Exec(c,t,"PRAGMA user_version=39");
 }
 static void UpgradeToV40(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"ALTER TABLE employee_attendance ADD COLUMN entry_source TEXT NOT NULL DEFAULT 'Clock' CHECK(entry_source IN ('Clock','Manual'))");
  Exec(c,t,"ALTER TABLE employee_attendance ADD COLUMN manual_operation TEXT");
  Exec(c,t,"ALTER TABLE employee_attendance ADD COLUMN manual_reason TEXT");
  Exec(c,t,"ALTER TABLE employee_attendance ADD COLUMN manual_recorded_utc TEXT");
  Exec(c,t,"CREATE UNIQUE INDEX ux_manual_attendance_operation ON employee_attendance(manual_operation) WHERE manual_operation IS NOT NULL");
  Exec(c,t,@"CREATE TABLE attendance_voids(session_id INTEGER PRIMARY KEY REFERENCES employee_attendance(id) ON DELETE RESTRICT,correction_id INTEGER REFERENCES attendance_corrections(id) ON DELETE RESTRICT,reason TEXT NOT NULL CHECK(length(trim(reason)) BETWEEN 1 AND 1000),actor_id INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL)");
  Exec(c,t,"DROP TRIGGER attendance_correction_insert_guard");
  Exec(c,t,"DROP TRIGGER effective_attendance_insert_guard");
  Exec(c,t,"DROP TRIGGER effective_attendance_close_guard");
  Exec(c,t,"DROP VIEW effective_attendance");
  Exec(c,t,@"CREATE VIEW attendance_history AS SELECT a.id,a.employee_id,a.actor_id,a.clock_in original_in,a.clock_out original_out,coalesce(k.clock_in,a.clock_in) clock_in,coalesce(k.clock_out,a.clock_out) clock_out,k.id correction_id,a.entry_source,a.manual_reason,a.manual_recorded_utc,CASE WHEN v.session_id IS NOT NULL THEN 'Voided' WHEN coalesce(k.clock_out,a.clock_out) IS NULL THEN 'Open' ELSE 'Closed' END state FROM employee_attendance a LEFT JOIN attendance_corrections k ON k.id=(SELECT max(z.id) FROM attendance_corrections z WHERE z.session_id=a.id) LEFT JOIN attendance_voids v ON v.session_id=a.id");
  Exec(c,t,"CREATE VIEW effective_attendance AS SELECT * FROM attendance_history WHERE state!='Voided'");
  Exec(c,t,"CREATE TRIGGER attendance_origin_immutable BEFORE UPDATE OF entry_source,manual_operation,manual_reason,manual_recorded_utc ON employee_attendance BEGIN SELECT RAISE(ABORT,'Attendance origin immutable'); END");
  Exec(c,t,"CREATE TRIGGER attendance_void_immutable BEFORE UPDATE ON attendance_voids BEGIN SELECT RAISE(ABORT,'Attendance void evidence immutable'); END");
  Exec(c,t,"CREATE TRIGGER attendance_void_no_delete BEFORE DELETE ON attendance_voids BEGIN SELECT RAISE(ABORT,'Attendance void evidence retained'); END");
  Exec(c,t,@"CREATE TRIGGER attendance_void_insert_guard BEFORE INSERT ON attendance_voids WHEN NOT EXISTS(SELECT 1 FROM effective_attendance a JOIN employees e ON e.id=a.employee_id WHERE a.id=NEW.session_id AND a.clock_out IS NOT NULL AND a.correction_id IS NEW.correction_id AND (a.entry_source='Manual' OR a.actor_id!=NEW.actor_id) AND (e.user_id IS NULL OR e.user_id!=NEW.actor_id)) BEGIN SELECT RAISE(ABORT,'Independent current closed attendance required'); END");
  Exec(c,t,@"CREATE TRIGGER effective_attendance_insert_guard BEFORE INSERT ON employee_attendance WHEN typeof(NEW.clock_in)!='integer' OR NEW.clock_in< -2208988800 OR NEW.clock_in>unixepoch() OR (NEW.entry_source='Clock' AND (NEW.clock_out IS NOT NULL OR NEW.manual_operation IS NOT NULL OR NEW.manual_reason IS NOT NULL OR NEW.manual_recorded_utc IS NOT NULL OR EXISTS(SELECT 1 FROM effective_attendance a WHERE a.employee_id=NEW.employee_id AND (a.clock_out IS NULL OR a.clock_out>NEW.clock_in)))) OR (NEW.entry_source='Manual' AND (typeof(NEW.clock_out)!='integer' OR NEW.clock_out<=NEW.clock_in OR NEW.clock_out>unixepoch() OR NEW.manual_operation IS NULL OR length(NEW.manual_operation)!=36 OR NEW.manual_reason IS NULL OR length(trim(NEW.manual_reason)) NOT BETWEEN 1 AND 1000 OR NEW.manual_recorded_utc IS NULL OR length(trim(NEW.manual_recorded_utc))=0 OR NOT EXISTS(SELECT 1 FROM employees e WHERE e.id=NEW.employee_id AND (e.user_id IS NULL OR e.user_id!=NEW.actor_id)) OR EXISTS(SELECT 1 FROM effective_attendance a WHERE a.employee_id=NEW.employee_id AND NEW.clock_in<coalesce(a.clock_out,9223372036854775807) AND NEW.clock_out>a.clock_in))) BEGIN SELECT RAISE(ABORT,'Valid independent attendance origin and nonoverlapping interval required'); END");
  Exec(c,t,@"CREATE TRIGGER attendance_correction_insert_guard BEFORE INSERT ON attendance_corrections WHEN NEW.clock_out>unixepoch() OR NOT EXISTS(SELECT 1 FROM effective_attendance a JOIN employees e ON e.id=a.employee_id WHERE a.id=NEW.session_id AND a.correction_id IS NEW.expected_correction_id AND (a.entry_source='Manual' OR a.actor_id!=NEW.actor_id) AND (e.user_id IS NULL OR e.user_id!=NEW.actor_id) AND NOT EXISTS(SELECT 1 FROM effective_attendance b WHERE b.employee_id=a.employee_id AND b.id!=a.id AND NEW.clock_in<coalesce(b.clock_out,9223372036854775807) AND NEW.clock_out>b.clock_in)) BEGIN SELECT RAISE(ABORT,'Independent current nonoverlapping attendance correction required'); END");
  Exec(c,t,@"CREATE TRIGGER effective_attendance_close_guard BEFORE UPDATE OF clock_out ON employee_attendance WHEN EXISTS(SELECT 1 FROM attendance_voids v WHERE v.session_id=OLD.id) OR typeof(NEW.clock_out)!='integer' OR NEW.clock_out>unixepoch() OR EXISTS(SELECT 1 FROM attendance_corrections k WHERE k.session_id=OLD.id) OR EXISTS(SELECT 1 FROM effective_attendance a WHERE a.employee_id=OLD.employee_id AND a.id!=OLD.id AND OLD.clock_in<coalesce(a.clock_out,9223372036854775807) AND NEW.clock_out>a.clock_in) BEGIN SELECT RAISE(ABORT,'Corrected attendance or overlap requires review'); END");
  Exec(c,t,"PRAGMA user_version=40");
 }
 static void UpgradeToV41(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,@"CREATE TABLE project_closure_dates(event_id INTEGER PRIMARY KEY REFERENCES project_lifecycle_events(id) ON DELETE RESTRICT,closed_on TEXT NOT NULL CHECK(length(closed_on)=10 AND date(closed_on,'+0 days') IS closed_on),inferred INTEGER NOT NULL CHECK(inferred IN (0,1)))");
  Exec(c,t,@"INSERT INTO project_closure_dates(event_id,closed_on,inferred) SELECT id,date(recorded_utc,'localtime'),1 FROM project_lifecycle_events WHERE state='OperationalClosed' AND date(recorded_utc,'localtime') IS NOT NULL");
  Exec(c,t,"CREATE TRIGGER closure_date_immutable BEFORE UPDATE ON project_closure_dates BEGIN SELECT RAISE(ABORT,'Closure date evidence immutable'); END");
  Exec(c,t,"CREATE TRIGGER closure_date_no_delete BEFORE DELETE ON project_closure_dates BEGIN SELECT RAISE(ABORT,'Closure date evidence retained'); END");
  Exec(c,t,@"CREATE TRIGGER closure_date_insert_guard BEFORE INSERT ON project_closure_dates WHEN NEW.inferred!=0 OR NEW.closed_on!=date('now','localtime') OR NOT EXISTS(SELECT 1 FROM project_lifecycle_events l WHERE l.id=NEW.event_id AND l.state='OperationalClosed' AND l.id=(SELECT max(x.id) FROM project_lifecycle_events x WHERE x.project_id=l.project_id) AND date(l.recorded_utc,'localtime')=NEW.closed_on) BEGIN SELECT RAISE(ABORT,'Current closure date required'); END");
  Exec(c,t,@"CREATE TRIGGER lifecycle_record_closure_date AFTER INSERT ON project_lifecycle_events WHEN NEW.state='OperationalClosed' BEGIN INSERT INTO project_closure_dates(event_id,closed_on,inferred) VALUES(NEW.id,date(NEW.recorded_utc,'localtime'),0); END");
  Exec(c,t,"ALTER TABLE work_submissions ADD COLUMN historical_closure_id INTEGER REFERENCES project_closure_dates(event_id) ON DELETE RESTRICT");
  Exec(c,t,"ALTER TABLE work_submissions ADD COLUMN historical_reason TEXT");
  Exec(c,t,"DROP TRIGGER lifecycle_work_insert_guard");
  Exec(c,t,@"CREATE TRIGGER lifecycle_work_insert_guard BEFORE INSERT ON work_submissions WHEN NEW.historical_closure_id IS NULL AND (NEW.historical_reason IS NOT NULL OR EXISTS(SELECT 1 FROM project_operational_state v WHERE v.project_id=(SELECT h.project_id FROM project_tasks w JOIN project_phases h ON h.id=w.phase_id WHERE w.id=NEW.task_id) AND v.state='OperationalClosed')) BEGIN SELECT RAISE(ABORT,'Operationally closed project requires explicit historical reporting or reopening'); END");
  Exec(c,t,@"CREATE TRIGGER historical_work_insert_guard BEFORE INSERT ON work_submissions WHEN NEW.historical_closure_id IS NOT NULL AND (NEW.replaces_submission_id IS NOT NULL OR NEW.historical_reason IS NULL OR length(trim(NEW.historical_reason)) NOT BETWEEN 1 AND 1000 OR NOT EXISTS(SELECT 1 FROM project_tasks w JOIN project_phases h ON h.id=w.phase_id JOIN projects p ON p.id=h.project_id JOIN project_start_authorizations a ON a.project_id=p.id JOIN project_operational_state v ON v.project_id=p.id JOIN project_lifecycle_events l ON l.project_id=p.id JOIN project_closure_dates d ON d.event_id=l.id JOIN employees e ON e.id=w.employee_id WHERE w.id=NEW.task_id AND w.employee_id=NEW.employee_id AND e.active=1 AND e.user_id=NEW.submitted_by AND w.state IN ('InProgress','Completed') AND NOT EXISTS(SELECT 1 FROM task_cancellations z WHERE z.task_id=w.id) AND p.state='Active' AND v.state='OperationalClosed' AND l.id=NEW.historical_closure_id AND l.state='OperationalClosed' AND l.id=(SELECT max(x.id) FROM project_lifecycle_events x WHERE x.project_id=p.id) AND NEW.work_date BETWEEN w.start_on AND w.end_on AND date(NEW.work_date,'+0 days') IS NEW.work_date AND NEW.work_date<=d.closed_on AND NEW.work_date<=date('now','localtime') AND NOT EXISTS(SELECT 1 FROM task_discontinuations z WHERE z.task_id=w.id AND NEW.work_date>z.stopped_on))) BEGIN SELECT RAISE(ABORT,'Current closure and historical own task evidence required'); END");
  Exec(c,t,"PRAGMA user_version=41");
 }
 static void UpgradeToV42(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"ALTER TABLE work_invalidations ADD COLUMN closure_id INTEGER REFERENCES project_closure_dates(event_id) ON DELETE RESTRICT");
  Exec(c,t,"DROP TRIGGER work_invalidation_insert_guard");
  Exec(c,t,@"CREATE TRIGGER work_invalidation_insert_guard BEFORE INSERT ON work_invalidations WHEN NOT EXISTS(SELECT 1 FROM work_submissions s JOIN work_reviews r ON r.submission_id=s.id JOIN employees e ON e.id=s.employee_id JOIN project_tasks w ON w.id=s.task_id JOIN project_phases h ON h.id=w.phase_id JOIN project_operational_state v ON v.project_id=h.project_id WHERE s.id=NEW.submission_id AND r.decision='Approved' AND s.submitted_by!=NEW.actor_id AND (e.user_id IS NULL OR e.user_id!=NEW.actor_id) AND ((NEW.closure_id IS NULL AND v.state='Active') OR (NEW.closure_id IS NOT NULL AND v.state='OperationalClosed' AND EXISTS(SELECT 1 FROM project_lifecycle_events l JOIN project_closure_dates d ON d.event_id=l.id WHERE l.project_id=h.project_id AND l.id=NEW.closure_id AND l.id=(SELECT max(x.id) FROM project_lifecycle_events x WHERE x.project_id=h.project_id) AND l.state='OperationalClosed' AND s.work_date<=d.closed_on))) AND NOT EXISTS(SELECT 1 FROM invoice_draft_lines l WHERE l.source_id=s.id)) BEGIN SELECT RAISE(ABORT,'Independent approved unallocated current-project work required'); END");
  Exec(c,t,"DROP TRIGGER work_replacement_insert_guard");
  Exec(c,t,@"CREATE TRIGGER work_replacement_insert_guard BEFORE INSERT ON work_submissions WHEN NEW.replaces_submission_id IS NOT NULL AND NOT EXISTS(SELECT 1 FROM work_submissions s JOIN work_reviews r ON r.submission_id=s.id JOIN employees e ON e.id=s.employee_id JOIN project_tasks w ON w.id=s.task_id JOIN project_phases h ON h.id=w.phase_id JOIN project_operational_state v ON v.project_id=h.project_id JOIN project_start_authorizations a ON a.project_id=h.project_id WHERE s.id=NEW.replaces_submission_id AND (r.decision='Rejected' OR EXISTS(SELECT 1 FROM work_invalidations i WHERE i.submission_id=s.id)) AND s.employee_id=NEW.employee_id AND s.task_id=NEW.task_id AND s.kind=NEW.kind AND e.active=1 AND e.user_id=NEW.submitted_by AND w.employee_id=NEW.employee_id AND w.state IN ('InProgress','Completed') AND ((v.state='Active' AND NEW.historical_closure_id IS NULL) OR (v.state='OperationalClosed' AND NEW.historical_closure_id IS NOT NULL AND NEW.work_date=s.work_date)) AND NEW.work_date BETWEEN w.start_on AND w.end_on AND NEW.work_date<=date('now','localtime') AND date(NEW.work_date,'+0 days') IS NEW.work_date AND (r.decision='Approved' OR NOT EXISTS(SELECT 1 FROM work_billing_classifications b WHERE b.submission_id=s.id)) AND NOT EXISTS(SELECT 1 FROM invoice_draft_lines l WHERE l.source_id=s.id)) BEGIN SELECT RAISE(ABORT,'Rejected own work replacement required'); END");
  Exec(c,t,"DROP TRIGGER historical_work_insert_guard");
  Exec(c,t,@"CREATE TRIGGER historical_work_insert_guard BEFORE INSERT ON work_submissions WHEN NEW.historical_closure_id IS NOT NULL AND (NEW.historical_reason IS NULL OR length(trim(NEW.historical_reason)) NOT BETWEEN 1 AND 1000 OR NOT EXISTS(SELECT 1 FROM project_tasks w JOIN project_phases h ON h.id=w.phase_id JOIN projects p ON p.id=h.project_id JOIN project_start_authorizations a ON a.project_id=p.id JOIN project_operational_state v ON v.project_id=p.id JOIN project_lifecycle_events l ON l.project_id=p.id JOIN project_closure_dates d ON d.event_id=l.id JOIN employees e ON e.id=w.employee_id WHERE w.id=NEW.task_id AND w.employee_id=NEW.employee_id AND e.active=1 AND e.user_id=NEW.submitted_by AND w.state IN ('InProgress','Completed') AND NOT EXISTS(SELECT 1 FROM task_cancellations z WHERE z.task_id=w.id) AND p.state='Active' AND v.state='OperationalClosed' AND l.id=NEW.historical_closure_id AND l.state='OperationalClosed' AND l.id=(SELECT max(x.id) FROM project_lifecycle_events x WHERE x.project_id=p.id) AND NEW.work_date BETWEEN w.start_on AND w.end_on AND date(NEW.work_date,'+0 days') IS NEW.work_date AND NEW.work_date<=d.closed_on AND NEW.work_date<=date('now','localtime') AND NOT EXISTS(SELECT 1 FROM task_discontinuations z WHERE z.task_id=w.id AND NEW.work_date>z.stopped_on))) BEGIN SELECT RAISE(ABORT,'Current closure and historical own task evidence required'); END");
  Exec(c,t,"PRAGMA user_version=42");
 }
 static void UpgradeToV43(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,"ALTER TABLE work_invalidations ADD COLUMN allocation_review_hash TEXT CHECK(allocation_review_hash IS NULL OR (length(allocation_review_hash)=64 AND allocation_review_hash NOT GLOB '*[^0-9a-f]*'))");
  Exec(c,t,"DROP TRIGGER work_invalidation_insert_guard");
  Exec(c,t,@"CREATE TRIGGER work_invalidation_insert_guard BEFORE INSERT ON work_invalidations WHEN NOT EXISTS(SELECT 1 FROM work_submissions s JOIN work_reviews r ON r.submission_id=s.id JOIN employees e ON e.id=s.employee_id JOIN project_tasks w ON w.id=s.task_id JOIN project_phases h ON h.id=w.phase_id JOIN project_operational_state v ON v.project_id=h.project_id WHERE s.id=NEW.submission_id AND r.decision='Approved' AND s.submitted_by!=NEW.actor_id AND (e.user_id IS NULL OR e.user_id!=NEW.actor_id) AND ((NEW.closure_id IS NULL AND v.state='Active') OR (NEW.closure_id IS NOT NULL AND v.state='OperationalClosed' AND EXISTS(SELECT 1 FROM project_lifecycle_events l JOIN project_closure_dates d ON d.event_id=l.id WHERE l.project_id=h.project_id AND l.id=NEW.closure_id AND l.id=(SELECT max(x.id) FROM project_lifecycle_events x WHERE x.project_id=h.project_id) AND l.state='OperationalClosed' AND s.work_date<=d.closed_on))) AND ((NEW.allocation_review_hash IS NULL AND NOT EXISTS(SELECT 1 FROM invoice_draft_lines l WHERE l.source_id=s.id)) OR (NEW.allocation_review_hash IS NOT NULL AND EXISTS(SELECT 1 FROM invoice_draft_lines l WHERE l.source_id=s.id) AND NOT EXISTS(SELECT 1 FROM invoice_draft_lines l LEFT JOIN invoice_draft_decisions d ON d.draft_id=l.draft_id WHERE l.source_id=s.id AND (coalesce(d.decision,'Draft')!='Cancelled' OR EXISTS(SELECT 1 FROM generated_review_documents g WHERE g.invoice_draft_id=l.draft_id) OR EXISTS(SELECT 1 FROM audit_events u WHERE u.entity='InvoiceDraft' AND u.entity_id=l.draft_id AND u.action='PrepareManualExport')))))) BEGIN SELECT RAISE(ABORT,'Independent approved unallocated or reconciled current-project work required'); END");
  Exec(c,t,"DROP TRIGGER work_replacement_insert_guard");
  Exec(c,t,@"CREATE TRIGGER work_replacement_insert_guard BEFORE INSERT ON work_submissions WHEN NEW.replaces_submission_id IS NOT NULL AND NOT EXISTS(SELECT 1 FROM work_submissions s JOIN work_reviews r ON r.submission_id=s.id JOIN employees e ON e.id=s.employee_id JOIN project_tasks w ON w.id=s.task_id JOIN project_phases h ON h.id=w.phase_id JOIN project_operational_state v ON v.project_id=h.project_id JOIN project_start_authorizations a ON a.project_id=h.project_id WHERE s.id=NEW.replaces_submission_id AND (r.decision='Rejected' OR EXISTS(SELECT 1 FROM work_invalidations i WHERE i.submission_id=s.id)) AND s.employee_id=NEW.employee_id AND s.task_id=NEW.task_id AND s.kind=NEW.kind AND e.active=1 AND e.user_id=NEW.submitted_by AND w.employee_id=NEW.employee_id AND w.state IN ('InProgress','Completed') AND ((v.state='Active' AND NEW.historical_closure_id IS NULL) OR (v.state='OperationalClosed' AND NEW.historical_closure_id IS NOT NULL AND NEW.work_date=s.work_date)) AND NEW.work_date BETWEEN w.start_on AND w.end_on AND NEW.work_date<=date('now','localtime') AND date(NEW.work_date,'+0 days') IS NEW.work_date AND (r.decision='Approved' OR NOT EXISTS(SELECT 1 FROM work_billing_classifications b WHERE b.submission_id=s.id)) AND (NOT EXISTS(SELECT 1 FROM invoice_draft_lines l WHERE l.source_id=s.id) OR EXISTS(SELECT 1 FROM work_invalidations z WHERE z.submission_id=s.id AND z.allocation_review_hash IS NOT NULL))) BEGIN SELECT RAISE(ABORT,'Rejected own work replacement required'); END");
  Exec(c,t,"PRAGMA user_version=43");
 }
 static void UpgradeToV44(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,@"CREATE TABLE approved_invoice_holds(draft_id INTEGER PRIMARY KEY REFERENCES invoice_drafts(id) ON DELETE RESTRICT,payload_hash TEXT NOT NULL CHECK(length(payload_hash)=64),reason TEXT NOT NULL CHECK(length(trim(reason)) BETWEEN 1 AND 1000),actor_id INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL)");
  Exec(c,t,@"CREATE TRIGGER approved_invoice_hold_guard BEFORE INSERT ON approved_invoice_holds WHEN NOT EXISTS(SELECT 1 FROM invoice_drafts d JOIN invoice_draft_decisions x ON x.draft_id=d.id WHERE d.id=NEW.draft_id AND d.payload_hash=NEW.payload_hash AND x.decision='Approved') BEGIN SELECT RAISE(ABORT,'Exact approved internal draft required'); END");
  Exec(c,t,"CREATE TRIGGER approved_invoice_hold_immutable BEFORE UPDATE ON approved_invoice_holds BEGIN SELECT RAISE(ABORT,'Hold evidence immutable'); END");
  Exec(c,t,"CREATE TRIGGER approved_invoice_hold_no_delete BEFORE DELETE ON approved_invoice_holds BEGIN SELECT RAISE(ABORT,'Hold evidence retained'); END");
  Exec(c,t,@"CREATE TRIGGER held_invoice_document_guard BEFORE INSERT ON generated_review_documents WHEN EXISTS(SELECT 1 FROM approved_invoice_holds h WHERE h.draft_id=NEW.invoice_draft_id) BEGIN SELECT RAISE(ABORT,'Held draft cannot generate export'); END");
  Exec(c,t,@"CREATE TRIGGER held_invoice_export_audit_guard BEFORE INSERT ON audit_events WHEN (NEW.entity='InvoiceDraft' AND NEW.action='PrepareManualExport' AND EXISTS(SELECT 1 FROM approved_invoice_holds h WHERE h.draft_id=NEW.entity_id)) OR (NEW.entity='GeneratedReviewDocument' AND NEW.action='RetrieveReviewDocument' AND EXISTS(SELECT 1 FROM generated_review_documents g JOIN approved_invoice_holds h ON h.draft_id=g.invoice_draft_id WHERE g.id=NEW.entity_id)) BEGIN SELECT RAISE(ABORT,'Held draft cannot export'); END");
  Exec(c,t,"PRAGMA user_version=44");
 }
 static void UpgradeToV45(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,@"CREATE TABLE invoice_hold_events(event_id INTEGER PRIMARY KEY,draft_id INTEGER NOT NULL REFERENCES invoice_drafts(id) ON DELETE RESTRICT,payload_hash TEXT NOT NULL CHECK(length(payload_hash)=64),kind TEXT NOT NULL CHECK(kind IN ('Hold','Release')),prior_event_id INTEGER REFERENCES invoice_hold_events(event_id) ON DELETE RESTRICT,reason TEXT NOT NULL CHECK(length(trim(reason)) BETWEEN 1 AND 1000),evidence_reference TEXT,actor_id INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL,CHECK((kind='Hold' AND evidence_reference IS NULL) OR (kind='Release' AND prior_event_id IS NOT NULL AND evidence_reference IS NOT NULL AND length(trim(evidence_reference)) BETWEEN 1 AND 500)))");
  Exec(c,t,"CREATE INDEX ix_invoice_hold_events ON invoice_hold_events(draft_id,event_id)");
  Exec(c,t,@"INSERT INTO invoice_hold_events(draft_id,payload_hash,kind,reason,actor_id,recorded_utc) SELECT draft_id,payload_hash,'Hold',reason,actor_id,recorded_utc FROM approved_invoice_holds ORDER BY draft_id");
  Exec(c,t,@"CREATE VIEW current_approved_invoice_holds AS SELECT h.* FROM invoice_hold_events h WHERE h.kind='Hold' AND h.event_id=(SELECT max(z.event_id) FROM invoice_hold_events z WHERE z.draft_id=h.draft_id)");
  Exec(c,t,"CREATE TRIGGER legacy_invoice_hold_frozen BEFORE INSERT ON approved_invoice_holds BEGIN SELECT RAISE(ABORT,'Legacy hold archive frozen'); END");
  Exec(c,t,"CREATE TRIGGER invoice_hold_event_immutable BEFORE UPDATE ON invoice_hold_events BEGIN SELECT RAISE(ABORT,'Hold event immutable'); END");
  Exec(c,t,"CREATE TRIGGER invoice_hold_event_no_delete BEFORE DELETE ON invoice_hold_events BEGIN SELECT RAISE(ABORT,'Hold event retained'); END");
  Exec(c,t,@"CREATE TRIGGER invoice_hold_event_insert_guard BEFORE INSERT ON invoice_hold_events WHEN NOT EXISTS(SELECT 1 FROM invoice_drafts d JOIN invoice_draft_decisions x ON x.draft_id=d.id JOIN users u ON u.id=NEW.actor_id WHERE d.id=NEW.draft_id AND d.payload_hash=NEW.payload_hash AND x.decision='Approved' AND u.active=1 AND NEW.prior_event_id IS (SELECT max(z.event_id) FROM invoice_hold_events z WHERE z.draft_id=d.id) AND ((NEW.kind='Hold' AND NOT EXISTS(SELECT 1 FROM current_approved_invoice_holds h WHERE h.draft_id=d.id)) OR (NEW.kind='Release' AND NEW.actor_id!=d.created_by AND NEW.actor_id!=x.actor_id AND EXISTS(SELECT 1 FROM current_approved_invoice_holds h WHERE h.draft_id=d.id AND h.event_id=NEW.prior_event_id AND h.actor_id!=NEW.actor_id))) AND NOT EXISTS(SELECT 1 FROM permissions p WHERE p.code IN ('Clients.View','Projects.View','Billing.Invoices.View','Billing.Invoices.Edit','Billing.Invoices.Approve') AND NOT EXISTS(SELECT 1 FROM role_permissions rp WHERE rp.role_id=u.role_id AND rp.permission_code=p.code AND rp.allowed=1))) BEGIN SELECT RAISE(ABORT,'Exact authorized current hold transition and independent release required'); END");
  Exec(c,t,"CREATE TRIGGER invoice_hold_event_order_guard AFTER INSERT ON invoice_hold_events WHEN NEW.prior_event_id IS NOT NULL AND NEW.event_id<=NEW.prior_event_id BEGIN SELECT RAISE(ABORT,'Hold event must follow prior event'); END");
  Exec(c,t,"DROP TRIGGER held_invoice_document_guard");
  Exec(c,t,"DROP TRIGGER held_invoice_export_audit_guard");
  Exec(c,t,@"CREATE TRIGGER held_invoice_document_guard BEFORE INSERT ON generated_review_documents WHEN EXISTS(SELECT 1 FROM current_approved_invoice_holds h WHERE h.draft_id=NEW.invoice_draft_id) BEGIN SELECT RAISE(ABORT,'Held draft cannot generate export'); END");
  Exec(c,t,@"CREATE TRIGGER held_invoice_export_audit_guard BEFORE INSERT ON audit_events WHEN (NEW.entity='InvoiceDraft' AND NEW.action='PrepareManualExport' AND EXISTS(SELECT 1 FROM current_approved_invoice_holds h WHERE h.draft_id=NEW.entity_id)) OR (NEW.entity='GeneratedReviewDocument' AND NEW.action='RetrieveReviewDocument' AND EXISTS(SELECT 1 FROM generated_review_documents g JOIN current_approved_invoice_holds h ON h.draft_id=g.invoice_draft_id WHERE g.id=NEW.entity_id)) BEGIN SELECT RAISE(ABORT,'Held draft cannot export'); END");
  Exec(c,t,"PRAGMA user_version=45");
 }
 static void UpgradeToV46(SqliteConnection c,SqliteTransaction t)
 {
  Exec(c,t,@"CREATE TABLE invoice_candidate_observations(id INTEGER PRIMARY KEY,draft_id INTEGER NOT NULL REFERENCES invoice_drafts(id) ON DELETE RESTRICT,payload_hash TEXT NOT NULL CHECK(length(payload_hash)=64),business_name TEXT NOT NULL CHECK(business_name='CRC ACCOUNTING TEST'),marker_key TEXT NOT NULL CHECK(length(marker_key)=36),profile_revision TEXT NOT NULL CHECK(length(profile_revision)>0),customer_key TEXT NOT NULL CHECK(length(customer_key)=36),invoice_key TEXT NOT NULL CHECK(length(invoice_key)=36),reference TEXT NOT NULL CHECK(length(trim(reference)) BETWEEN 1 AND 180 AND reference=trim(reference)),issue_date TEXT NOT NULL CHECK(date(issue_date,'+0 days') IS issue_date),total_cents INTEGER NOT NULL CHECK(typeof(total_cents)='integer' AND total_cents>0 AND total_cents<=999999999999),outstanding_cents INTEGER NOT NULL CHECK(typeof(outstanding_cents)='integer' AND outstanding_cents BETWEEN 0 AND total_cents),observed_utc TEXT NOT NULL CHECK(julianday(observed_utc) IS NOT NULL),actor_id INTEGER NOT NULL REFERENCES users(id))");
  Exec(c,t,"CREATE INDEX ix_invoice_candidate_observations ON invoice_candidate_observations(draft_id,id)");
  Exec(c,t,"CREATE TRIGGER invoice_candidate_observation_immutable BEFORE UPDATE ON invoice_candidate_observations BEGIN SELECT RAISE(ABORT,'Observation evidence immutable'); END");
  Exec(c,t,"CREATE TRIGGER invoice_candidate_observation_no_delete BEFORE DELETE ON invoice_candidate_observations BEGIN SELECT RAISE(ABORT,'Observation evidence retained'); END");
  Exec(c,t,@"CREATE TRIGGER invoice_candidate_observation_guard BEFORE INSERT ON invoice_candidate_observations WHEN NOT EXISTS(SELECT 1 FROM invoice_drafts d JOIN invoice_draft_decisions x ON x.draft_id=d.id JOIN projects p ON p.id=d.project_id JOIN engagements e ON e.id=p.engagement_id JOIN proposals s ON s.id=e.proposal_id AND s.state='Accepted' JOIN users u ON u.id=NEW.actor_id JOIN accounting_profiles f ON f.user_id=u.id AND f.revision=NEW.profile_revision JOIN accounting_business_marker m ON m.id=1 AND m.marker_key=NEW.marker_key JOIN accounting_directory_scopes q ON q.user_id=u.id AND q.revision=f.revision AND q.marker_key=m.marker_key AND q.business_name=NEW.business_name JOIN accounting_link_scopes b ON b.user_id=u.id AND b.revision=f.revision AND b.business_name=NEW.business_name JOIN accounting_customer_links l ON l.user_id=u.id AND l.revision=f.revision AND l.client_id=s.client_id AND l.customer_key=NEW.customer_key JOIN accounting_customer_directory z ON z.user_id=l.user_id AND z.revision=l.revision AND z.customer_key=l.customer_key AND z.present=1 JOIN clients k ON k.id=l.client_id AND k.status='Active' WHERE d.id=NEW.draft_id AND d.payload_hash=NEW.payload_hash AND x.decision='Approved' AND d.total_cents=NEW.total_cents AND d.invoice_date=NEW.issue_date AND u.active=1 AND u.force_password_change=0 AND NOT EXISTS(SELECT 1 FROM permissions g WHERE g.code IN ('Clients.View','Projects.View','Billing.Invoices.View','Billing.Invoices.Edit','Reports.Financial','Accounting.Identity.Manage','Accounting.Connection.Test','Accounting.Connection.Manage','Accounting.Customers.Map','Accounting.Directory.Sync') AND NOT EXISTS(SELECT 1 FROM role_permissions rp WHERE rp.role_id=u.role_id AND rp.permission_code=g.code AND rp.allowed=1)) AND julianday(NEW.observed_utc)<=julianday('now','+5 seconds')) BEGIN SELECT RAISE(ABORT,'Exact current synthetic invoice observation scope required'); END");
  Exec(c,t,"PRAGMA user_version=46");
 }
 void RequireAcceptanceStorageRoot(string path)
 {
  if(configuredAcceptanceRoot==null)return;
  var normalized=LocalStoragePath.Normalize(path);
  if(!normalized.StartsWith(configuredAcceptanceRoot+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Synthetic configured acceptance storage must remain within its session directory.");
 }
 SqliteConnection Open()
 {
  if(integratedWorkspace!=null)integratedWorkspace.RevalidateExisting(integratedProfile!);
  if(productionFixtureLayout!=null)ProductionWorkspaceIdentityCandidate.VerifyMarkerAndLayout(productionFixtureLayout,productionFixtureIdentity!);
  var c=new SqliteConnection(connectionString);
  try
  {
   c.Open();
   // Connection-local controls must be configured before any application SQL.
   Exec(c,null,"PRAGMA trusted_schema=OFF");
   if(Convert.ToInt64(Scalar(c,null,"PRAGMA foreign_keys"))!=1||
      Scalar(c,null,"PRAGMA trusted_schema") is not long trusted||trusted!=0)
    throw new InvalidOperationException("Required SQLite connection safeguards unavailable.");
   if(productionFixtureLayout!=null)
   {
    ProductionWorkspaceIdentityCandidate.VerifyConnectionIdentity(c,null,productionFixtureIdentity!,qualifiedSchema53,qualifiedSchema54);
    if(qualifiedSchema54&&Convert.ToInt64(Scalar(c,null,"PRAGMA user_version"))!=54)throw new ArgumentException("Exact schema-54 qualification required.");
    ProductionWorkspaceIdentityCandidate.VerifyConfiguredRoots(c,null,productionFixtureLayout);
   }
   else if(Convert.ToInt64(Scalar(c,null,"PRAGMA application_id")) is ProductionWorkspaceIdentityCandidate.ApplicationId or ProductionWorkspaceIdentityCandidate.RecoveryApplicationId)
    throw new InvalidOperationException("Production identity candidate cannot be opened by the development application.");
   if(integratedWorkspace!=null&&(Convert.ToInt64(Scalar(c,null,"PRAGMA user_version"))!=54||Convert.ToInt64(Scalar(c,null,"PRAGMA application_id"))!=0||Convert.ToInt64(Scalar(c,null,"SELECT count(*) FROM sqlite_schema WHERE name IN ('production_workspace_identity','production_storage_settings')"))!=0))throw new InvalidOperationException("Integrated acceptance identity changed.");
   return c;
  }
  catch{c.Dispose();throw;}
 }
 static SqliteCommand Command(SqliteConnection c,SqliteTransaction? t,string sql,params (string,object?)[] args){var q=c.CreateCommand();q.Transaction=t;q.CommandText=sql;foreach(var (key,value) in args)q.Parameters.AddWithValue(key,value??DBNull.Value);return q;}
 static object? Scalar(SqliteConnection c,SqliteTransaction? t,string sql,params (string,object?)[] args){using var q=Command(c,t,sql,args);return q.ExecuteScalar();}
 static int Exec(SqliteConnection c,SqliteTransaction? t,string sql,params (string,object?)[] args){using var q=Command(c,t,sql,args);return q.ExecuteNonQuery();}
 static long Last(SqliteConnection c,SqliteTransaction t)=>Convert.ToInt64(Scalar(c,t,"SELECT last_insert_rowid()"));
 public bool IsInitialized(){using var c=Open();return Convert.ToInt64(Scalar(c,null,"SELECT count(*) FROM firms"))==1;}
 public string FirmName(){using var c=Open();using var t=c.BeginTransaction();RequireAuthenticatedSession(c,t);return Convert.ToString(Scalar(c,t,"SELECT name FROM firms WHERE id=1"))??"";}
 public void Bootstrap(string firm,string username,string password,string prefix){if(qualifiedSchema53||qualifiedSchema54||integratedWorkspace!=null)throw new ArgumentException("Select Standard or Enhanced screening for a new company.");BootstrapCore(firm,username,password,prefix,null);}
 public string SuggestedInitialAdministrativeRoot()
 {
  if(productionFixtureLayout==null||IsInitialized())throw new ArgumentException("New configured workspace required.");
  return Path.Combine(Path.GetDirectoryName(productionFixtureLayout.ProjectRoot)!,"Administration");
 }
 public (string Projects,string Administration,string Backups) SuggestedInitialStorageLocations()
 {
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException("Configured first-run workspace required.");
  return(layout.ProjectRoot,SuggestedInitialAdministrativeRoot(),layout.BackupRoot);
 }
 public void BootstrapConfiguredFirm(string firm,string username,string password,string prefix,string mode,bool automaticProjectFolders=false,string? administrativeRoot=null,bool automaticAdministrativeFolders=true,string? initialProjectRoot=null,string? initialBackupRoot=null,bool initialOrganizeByYear=true)
 {
  if(productionFixtureLayout==null&&integratedWorkspace==null)throw new UnauthorizedAccessException("Configured first-run workspace required.");
  if(mode is not ("Standard" or "Enhanced"))throw new ArgumentException("Select a compliance policy.");
  if(automaticProjectFolders&&productionFixtureLayout==null)throw new ArgumentException("Configured project storage is required for automatic folders.");
  if(administrativeRoot!=null&&productionFixtureLayout==null)throw new ArgumentException("Configured automatic folders required.");
  if((initialProjectRoot!=null||initialBackupRoot!=null)&&(productionFixtureLayout==null||string.IsNullOrWhiteSpace(initialProjectRoot)||string.IsNullOrWhiteSpace(initialBackupRoot)||string.IsNullOrWhiteSpace(administrativeRoot)))throw new ArgumentException("Enter all three initial storage locations.");
  BootstrapCore(firm,username,password,prefix,mode,automaticProjectFolders,administrativeRoot,automaticAdministrativeFolders,initialProjectRoot,initialBackupRoot,initialOrganizeByYear);
 }
 private void BootstrapCore(string firm,string username,string password,string prefix,string? complianceMode,bool automaticProjectFolders=false,string? administrativeRoot=null,bool automaticAdministrativeFolders=true,string? initialProjectRoot=null,string? initialBackupRoot=null,bool initialOrganizeByYear=true){firm=Validation.Text(firm,150,"Company",true);var normalized=Validation.Username(username);prefix=Validation.Text(prefix,10,"Client prefix",true).ToUpperInvariant();if(prefix.Any(x=>!char.IsAsciiLetterOrDigit(x)))throw new ArgumentException("Prefix must be alphanumeric.");var hash=PasswordCodec.Hash(password);using var c=Open();using var t=c.BeginTransaction(deferred:false);if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM firms"))!=0)throw new ArgumentException("Company already initialized.");Exec(c,t,"INSERT INTO firms(id,name,client_prefix) VALUES(1,$n,$p)",("$n",firm),("$p",prefix));Exec(c,t,"INSERT INTO roles(id,name) VALUES(1,'Administrator')");Exec(c,t,"INSERT OR IGNORE INTO roles(name) VALUES('Engineer'),('Administrative'),('Project Manager'),('Financial / Accounting')");foreach(var grant in Grants){Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES($g)",("$g",grant));Exec(c,t,"INSERT INTO role_permissions VALUES(1,$g,1)",("$g",grant));}Exec(c,t,"INSERT INTO users(username,normalized_username,password_hash,role_id,active) VALUES($u,$n,$h,1,1)",("$u",username.Trim()),("$n",normalized),("$h",hash));var id=Last(c,t);Exec(c,t,"INSERT INTO sequences VALUES('Client',1)");Audit(c,t,id,"Bootstrap","Firm",1);if(qualifiedSchema53||qualifiedSchema54)SeedSuggestedRoles(c,t,id);if(automaticProjectFolders)Audit(c,t,id,"InitializeAutomaticProjectFolders","Firm",1);if(complianceMode!=null)InitializeFirmCompliance(c,t,id,complianceMode,qualifiedSchema53,integratedWorkspace!=null||qualifiedSchema54,qualifiedSchema54);if(budgetAcceptance||documentAcceptance)_=EffortBudgetMigrationCandidate.Apply(c,t);if(documentAcceptance)_=DocumentRegisterMigrationCandidate.Apply(c,t);if(initialProjectRoot!=null&&initialBackupRoot!=null&&administrativeRoot!=null){_=SaveUnifiedStorageSettingsCore(c,t,id,0,0,initialProjectRoot,administrativeRoot,initialBackupRoot,automaticProjectFolders,automaticAdministrativeFolders,initialOrganizeByYear);return;}if(administrativeRoot!=null){_=SaveAdministrativeFolderSettingsCore(c,t,id,0,administrativeRoot,automaticAdministrativeFolders);return;}t.Commit();}
 public bool Login(string username,string password)=>Authenticate(username,password,false)==SignInResult.Authenticated;
 public SignInResult InteractiveSignIn(string username,string password)=>Authenticate(username,password,true);
 private SignInResult Authenticate(string username,string password,bool allowPasswordChange){Logout();string n;try{n=Validation.Username(username);}catch(ArgumentException){return SignInResult.Denied;}using var c=Open();using var t=c.BeginTransaction(deferred:false);long id,locked,attempts,revision;string hash;bool active,force;using(var q=Command(c,t,"SELECT id,password_hash,active,failed_attempts,locked_until,force_password_change,credential_revision FROM users WHERE normalized_username=$n",("$n",n)))using(var r=q.ExecuteReader()){if(!r.Read())return SignInResult.Denied;id=r.GetInt64(0);hash=r.GetString(1);active=r.GetInt64(2)==1;attempts=r.GetInt64(3);locked=r.GetInt64(4);force=r.GetInt64(5)==1;revision=r.GetInt64(6);}var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();if(!active||(!allowPasswordChange&&force)||locked>now)return SignInResult.Denied;if(!PasswordCodec.Verify(password,hash)){attempts=locked>0&&locked<=now?1:attempts+1;Exec(c,t,"UPDATE users SET failed_attempts=$a,locked_until=$l WHERE id=$i",("$a",attempts),("$l",attempts>=5?now+300:0),("$i",id));Audit(c,t,id,"LoginFailed","User",id);t.Commit();return SignInResult.Denied;}if(force){t.Commit();return SignInResult.PasswordChangeRequired;}Exec(c,t,"UPDATE users SET failed_attempts=0,locked_until=0 WHERE id=$i",("$i",id));Audit(c,t,id,"Login","User",id);t.Commit();userId=id;sessionCredentialRevision=revision;sessionStarted=sessionLastActivity=Stopwatch.GetTimestamp();expires=DateTimeOffset.UtcNow.AddHours(8);return SignInResult.Authenticated;}
 public void Logout(){userId=null;sessionCredentialRevision=0;sessionStarted=sessionLastActivity=0;expires=default;sessionGeneration++;}
 private long SessionActor()
 {
  if(userId is not long id||DateTimeOffset.UtcNow>=expires||Stopwatch.GetElapsedTime(sessionStarted)>=TimeSpan.FromHours(8)||
     Stopwatch.GetElapsedTime(sessionLastActivity)>=TimeSpan.FromMinutes(15))
   throw new UnauthorizedAccessException("Sign in again.");
  return id;
 }
 private long RequireAuthenticatedSession(SqliteConnection c,SqliteTransaction t)
 {
  var id=SessionActor();
  if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM users WHERE id=$i AND active=1 AND force_password_change=0 AND credential_revision=$v",("$i",id),("$v",sessionCredentialRevision)))!=1)
   throw new UnauthorizedAccessException("Sign in again.");
  return id;
 }
 // Only an explicit desktop input event renews the inactivity clock.
 // Service calls, timers and background reads never renew it.
 public void RegisterSessionActivity(){SessionActor();sessionLastActivity=Stopwatch.GetTimestamp();}
 public string ReadSessionAccessStamp()
 {
  using var c=Open();using var t=c.BeginTransaction();var actor=RequireAuthenticatedSession(c,t);
  var role=Convert.ToInt64(Scalar(c,t,"SELECT role_id FROM users WHERE id=$i",("$i",actor)));
  var grants=new List<string>();
  using(var q=Command(c,t,"SELECT permission_code FROM role_permissions WHERE role_id=$r AND allowed=1 ORDER BY permission_code COLLATE BINARY",("$r",role)))
  using(var r=q.ExecuteReader())while(r.Read())grants.Add(r.GetString(0));
  var bytes=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new{Actor=actor,Role=role,Revision=sessionCredentialRevision,Grants=grants});
  return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
 }
 long Require(SqliteConnection c,SqliteTransaction t,string permission){if((integratedWorkspace!=null||qualifiedSchema54)&&(permission is "Administration.LegacyCrmImport" or "Administration.HistoricalProjectImport" || permission.StartsWith("Accounting.",StringComparison.Ordinal)&&!(IsReleaseBoundSchema54&&integratedWorkspace==null&&IsInstalledReadOnlyAccountingPermission(permission))))throw new UnauthorizedAccessException("This accounting or historical import capability is not available in this workspace.");var id=SessionActor();var allowed=Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM users u JOIN role_permissions rp ON rp.role_id=u.role_id WHERE u.id=$i AND u.active=1 AND u.force_password_change=0 AND u.credential_revision=$v AND rp.permission_code=$p AND rp.allowed=1",("$i",id),("$p",permission),("$v",sessionCredentialRevision)));if(allowed!=1)throw new UnauthorizedAccessException("Permission denied.");return id;}
 public bool Can(string permission){using var c=Open();using var t=c.BeginTransaction();try{Require(c,t,permission);return true;}catch(UnauthorizedAccessException){return false;}}
 // Accounting permissions are separate from CRM permissions and checked for each operation.
 public bool CanTestAccountingConnection()=>Can("Accounting.Connection.Test");
 public bool CanManageAccountingConnection()=>Can("Accounting.Connection.Manage");
 public async Task<AccountingProbeResult> TestAccountingConnectionAsync(string endpoint,string secret,CancellationToken cancellationToken=default)
 {
  var actor=userId;var generation=sessionGeneration;
  if(!CanTestAccountingConnection())throw new UnauthorizedAccessException("Accounting connection diagnostic requires the accounting test permission.");
  var result=await new ManagerDesktopProbe().TestAsync(endpoint,secret,cancellationToken);
  if(userId!=actor||sessionGeneration!=generation||!CanTestAccountingConnection())throw new UnauthorizedAccessException("Accounting diagnostic session ended.");
  return result;
 }
 static void Audit(SqliteConnection c,SqliteTransaction t,long actor,string action,string entity,long id)=>Exec(c,t,"INSERT INTO audit_events(actor_id,action,entity,entity_id) VALUES($a,$x,$e,$i)",("$a",actor),("$x",action),("$e",entity),("$i",id));
 public long ReadClientCount(){using var c=Open();using var t=c.BeginTransaction(deferred:true);Require(c,t,"Clients.View");return Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM clients"));}
 public List<Client> SearchClients(string search){using var c=Open();using var t=c.BeginTransaction();Require(c,t,"Clients.View");var result=new List<Client>();using var q=Command(c,t,"SELECT id,client_no,client_type,company_name,first_name,last_name,email,phone,address1,address2,city,state,zip,notes,status FROM clients WHERE instr(lower(client_no||' '||company_name||' '||first_name||' '||last_name||' '||email),lower($s))>0 OR $s='' ORDER BY client_no,id",("$s",Validation.Text(search,150,"Search")));using var r=q.ExecuteReader();while(r.Read())result.Add(new Client(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetString(6),Validation.PhoneForDisplay(r.GetString(7)),r.GetString(8),r.GetString(9),r.GetString(10),r.GetString(11),r.GetString(12),r.GetString(13),r.GetString(14)));return result;}
 public long SaveClient(Client x){using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=Require(c,t,"Clients.Edit");Require(c,t,"Clients.View");if(!Validation.ClientTypes.Contains(x.Type)||x.Status is not ("Active" or "Inactive"))throw new ArgumentException("Invalid client type or status.");var company=Validation.Text(x.Company,150,"Company");var first=Validation.Text(x.First,60,"First name");var last=Validation.Text(x.Last,60,"Last name");if(company.Length+first.Length+last.Length==0)throw new ArgumentException("Client name required.");var p=new List<(string,object?)>{("$t",x.Type),("$co",company),("$f",first),("$l",last),("$e",Validation.Text(x.Email,150,"Email")),("$p",Validation.Phone(x.Phone)),("$a1",Validation.Text(x.Address1,150,"Address 1")),("$a2",Validation.Text(x.Address2,150,"Address 2")),("$city",Validation.Text(x.City,80,"City")),("$st",Validation.Text(x.State,30,"State")),("$z",Validation.Text(x.Zip,15,"ZIP")),("$n",Validation.Text(x.Notes,20000,"Notes")),("$s",x.Status)};long id=x.Id;if(id==0){var next=Convert.ToInt64(Scalar(c,t,"SELECT next_value FROM sequences WHERE name='Client'"));var prefix=Convert.ToString(Scalar(c,t,"SELECT client_prefix FROM firms WHERE id=1"));p.Add(("$no",$"{prefix}-{next:D6}"));Exec(c,t,"INSERT INTO clients(client_no,client_type,company_name,first_name,last_name,email,phone,address1,address2,city,state,zip,notes,status) VALUES($no,$t,$co,$f,$l,$e,$p,$a1,$a2,$city,$st,$z,$n,$s)",p.ToArray());id=Last(c,t);Exec(c,t,"UPDATE sequences SET next_value=next_value+1 WHERE name='Client'");}else{p.Add(("$id",id));if(Exec(c,t,"UPDATE clients SET client_type=$t,company_name=$co,first_name=$f,last_name=$l,email=$e,phone=$p,address1=$a1,address2=$a2,city=$city,state=$st,zip=$z,notes=$n,status=$s WHERE id=$id",p.ToArray())!=1)throw new ArgumentException("Client not found.");}Audit(c,t,actor,x.Id==0?"Create":"Update","Client",id);t.Commit();return id;}
 public List<Contact> Contacts(long clientId){using var c=Open();using var t=c.BeginTransaction();Require(c,t,"Clients.View");Require(c,t,"Contacts.View");var list=new List<Contact>();using var q=Command(c,t,"SELECT id,client_id,first_name,last_name,title,email,phone,is_primary FROM contacts WHERE client_id=$i ORDER BY is_primary DESC,last_name,first_name,id",("$i",clientId));using var r=q.ExecuteReader();while(r.Read())list.Add(new Contact(r.GetInt64(0),r.GetInt64(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),Validation.PhoneForDisplay(r.GetString(6)),r.GetInt64(7)==1));return list;}
 public long SaveContact(Contact x){using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=Require(c,t,"Contacts.Edit");Require(c,t,"Contacts.View");Require(c,t,"Clients.View");if(Convert.ToString(Scalar(c,t,"SELECT status FROM clients WHERE id=$i",("$i",x.ClientId)))!="Active")throw new ArgumentException("Select an active client.");var f=Validation.Text(x.First,60,"First name");var l=Validation.Text(x.Last,60,"Last name");if(f.Length+l.Length==0)throw new ArgumentException("Contact name required.");var p=new List<(string,object?)>{("$c",x.ClientId),("$f",f),("$l",l),("$t",Validation.Text(x.Title,80,"Title")),("$e",Validation.Text(x.Email,150,"Email")),("$p",Validation.Phone(x.Phone)),("$b",x.Primary?1:0)};if(x.Primary)Exec(c,t,"UPDATE contacts SET is_primary=0 WHERE client_id=$c AND is_primary=1",("$c",x.ClientId));long id=x.Id;if(id==0){Exec(c,t,"INSERT INTO contacts(client_id,first_name,last_name,title,email,phone,is_primary) VALUES($c,$f,$l,$t,$e,$p,$b)",p.ToArray());id=Last(c,t);}else{p.Add(("$i",id));if(Exec(c,t,"UPDATE contacts SET first_name=$f,last_name=$l,title=$t,email=$e,phone=$p,is_primary=$b WHERE id=$i AND client_id=$c",p.ToArray())!=1)throw new ArgumentException("Contact not found for selected client.");}Audit(c,t,actor,x.Id==0?"Create":"Update","Contact",id);t.Commit();return id;}
}
