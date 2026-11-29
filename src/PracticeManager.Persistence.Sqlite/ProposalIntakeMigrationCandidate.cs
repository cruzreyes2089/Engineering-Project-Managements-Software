using Microsoft.Data.Sqlite;
namespace PracticeManager.Persistence;

// Isolated migration only. Existing installation is deliberately not opened.
internal static class ProposalIntakeMigrationCandidate
{
 internal const int Version=53;
 const string OldTable=@"CREATE TABLE proposals(id INTEGER PRIMARY KEY,proposal_no TEXT NOT NULL UNIQUE,client_id INTEGER NOT NULL REFERENCES clients(id) ON DELETE RESTRICT,title TEXT NOT NULL CHECK(length(trim(title)) BETWEEN 1 AND 200),site TEXT NOT NULL CHECK(length(trim(site)) BETWEEN 1 AND 300),scope TEXT NOT NULL CHECK(length(trim(scope)) BETWEEN 1 AND 20000),fee_cents INTEGER NOT NULL CHECK(fee_cents BETWEEN 0 AND 999999999999),revision INTEGER NOT NULL CHECK(revision>=1),state TEXT NOT NULL CHECK(state IN ('Draft','Issued','Accepted','Rejected')),snapshot TEXT,snapshot_hash TEXT,created_by INTEGER NOT NULL REFERENCES users(id),created_utc TEXT NOT NULL,issued_by INTEGER REFERENCES users(id),issued_utc TEXT,decision_by INTEGER REFERENCES users(id),decision_utc TEXT,decision_note TEXT,CHECK((state='Draft' AND snapshot IS NULL AND snapshot_hash IS NULL AND issued_by IS NULL AND issued_utc IS NULL AND decision_by IS NULL AND decision_utc IS NULL AND decision_note IS NULL) OR (state='Issued' AND snapshot IS NOT NULL AND length(snapshot_hash)=64 AND issued_by IS NOT NULL AND issued_utc IS NOT NULL AND decision_by IS NULL AND decision_utc IS NULL AND decision_note IS NULL) OR (state IN ('Accepted','Rejected') AND snapshot IS NOT NULL AND length(snapshot_hash)=64 AND issued_by IS NOT NULL AND issued_utc IS NOT NULL AND decision_by IS NOT NULL AND decision_utc IS NOT NULL AND length(trim(decision_note)) BETWEEN 1 AND 1000)))";
 const string OldFrozen=@"CREATE TRIGGER proposal_frozen BEFORE UPDATE OF title,site,scope,fee_cents,revision,snapshot,snapshot_hash,issued_by,issued_utc ON proposals WHEN OLD.state!='Draft' BEGIN SELECT RAISE(ABORT,'Issued proposal immutable'); END";
 const string OldState=@"CREATE TRIGGER proposal_state_guard BEFORE UPDATE ON proposals WHEN NOT ((OLD.state='Draft' AND NEW.state IN ('Draft','Issued')) OR (OLD.state='Issued' AND NEW.state IN ('Accepted','Rejected'))) BEGIN SELECT RAISE(ABORT,'Invalid proposal transition'); END";
 const string Columns="id,proposal_no,client_id,title,site,scope,fee_cents,revision,state,snapshot,snapshot_hash,created_by,created_utc,issued_by,issued_utc,decision_by,decision_utc,decision_note";
 const string Archive=@"CREATE TABLE proposal_issued_revisions(proposal_id INTEGER NOT NULL REFERENCES proposals(id) ON DELETE RESTRICT,revision INTEGER NOT NULL,snapshot TEXT NOT NULL,snapshot_hash TEXT NOT NULL CHECK(length(snapshot_hash)=64),issued_by INTEGER NOT NULL REFERENCES users(id),issued_utc TEXT NOT NULL,actor_id INTEGER NOT NULL REFERENCES users(id),reason TEXT NOT NULL CHECK(length(trim(reason)) BETWEEN 1 AND 1000),recorded_utc TEXT NOT NULL DEFAULT(strftime('%Y-%m-%dT%H:%M:%fZ','now')),PRIMARY KEY(proposal_id,revision))";
 const string ArchiveGuard=@"CREATE TRIGGER proposal_revision_archive_guard BEFORE INSERT ON proposal_issued_revisions WHEN NOT EXISTS(SELECT 1 FROM proposals p JOIN users u ON u.id=NEW.actor_id JOIN clients cl ON cl.id=p.client_id WHERE u.active=1 AND u.force_password_change=0 AND cl.status='Active' AND p.id=NEW.proposal_id AND p.state='Issued' AND p.revision=NEW.revision AND p.snapshot=NEW.snapshot AND p.snapshot_hash=NEW.snapshot_hash AND p.issued_by=NEW.issued_by AND p.issued_utc=NEW.issued_utc AND (SELECT count(*) FROM role_permissions rp WHERE rp.role_id=u.role_id AND rp.allowed=1 AND rp.permission_code IN ('Engagements.Edit','Engagements.View','Clients.View'))=3) BEGIN SELECT RAISE(ABORT,'Exact current issued revision and edit grant required'); END";
 const string NoUpdate=@"CREATE TRIGGER proposal_revision_no_update BEFORE UPDATE ON proposal_issued_revisions BEGIN SELECT RAISE(ABORT,'Issued revision history retained'); END";
 const string NoDelete=@"CREATE TRIGGER proposal_revision_no_delete BEFORE DELETE ON proposal_issued_revisions BEGIN SELECT RAISE(ABORT,'Issued revision history retained'); END";
 const string Reopen=@"(OLD.state='Issued' AND NEW.state='Draft' AND NEW.revision=OLD.revision+1 AND NEW.title=OLD.title AND NEW.site=OLD.site AND NEW.scope=OLD.scope AND NEW.fee_cents IS OLD.fee_cents AND NEW.snapshot IS NULL AND NEW.snapshot_hash IS NULL AND NEW.issued_by IS NULL AND NEW.issued_utc IS NULL AND EXISTS(SELECT 1 FROM proposal_issued_revisions a WHERE a.proposal_id=OLD.id AND a.revision=OLD.revision AND a.snapshot=OLD.snapshot AND a.snapshot_hash=OLD.snapshot_hash AND a.issued_by=OLD.issued_by AND a.issued_utc=OLD.issued_utc))";
 const string OldTaskState=@"CREATE TRIGGER task_state_guard BEFORE UPDATE OF state ON project_tasks WHEN NOT ((OLD.state='Planned' AND NEW.state='InProgress') OR (OLD.state='InProgress' AND NEW.state='Completed')) OR NOT EXISTS(SELECT 1 FROM project_phases h JOIN projects p ON p.id=h.project_id JOIN project_start_authorizations a ON a.project_id=p.id JOIN employees e ON e.id=OLD.employee_id WHERE h.id=OLD.phase_id AND p.state='Active' AND e.active=1) BEGIN SELECT RAISE(ABORT,'Authorized active project required'); END";
 const string TaskReopenTable=@"CREATE TABLE task_reopen_events(task_id INTEGER NOT NULL REFERENCES project_tasks(id) ON DELETE RESTRICT,completed_revision INTEGER NOT NULL CHECK(completed_revision>=1),reason TEXT NOT NULL CHECK(length(trim(reason)) BETWEEN 1 AND 1000),actor_id INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL DEFAULT(strftime('%Y-%m-%dT%H:%M:%fZ','now')),PRIMARY KEY(task_id,completed_revision))";
 const string TaskReopenGuard=@"CREATE TRIGGER task_reopen_insert_guard BEFORE INSERT ON task_reopen_events WHEN NOT EXISTS(SELECT 1 FROM project_tasks w JOIN project_phases h ON h.id=w.phase_id JOIN projects p ON p.id=h.project_id JOIN project_operational_state v ON v.project_id=p.id JOIN project_start_authorizations a ON a.project_id=p.id JOIN project_conflict_cleared cr ON cr.project_id=p.id JOIN engagements e ON e.id=p.engagement_id JOIN proposals s ON s.id=e.proposal_id JOIN clients cl ON cl.id=s.client_id JOIN employees emp ON emp.id=w.employee_id JOIN users u ON u.id=NEW.actor_id WHERE w.id=NEW.task_id AND w.state='Completed' AND w.revision=NEW.completed_revision AND p.state='Active' AND v.state='Active' AND cl.status='Active' AND emp.active=1 AND u.active=1 AND u.force_password_change=0 AND NOT EXISTS(SELECT 1 FROM task_cancellations z WHERE z.task_id=w.id) AND NOT EXISTS(SELECT 1 FROM task_discontinuations z WHERE z.task_id=w.id) AND (w.scope_change_id IS NULL OR EXISTS(SELECT 1 FROM project_scope_decisions d WHERE d.change_id=w.scope_change_id AND d.decision='Authorized')) AND (SELECT count(*) FROM role_permissions rp WHERE rp.role_id=u.role_id AND rp.allowed=1 AND rp.permission_code IN ('Projects.Plan','Projects.View','Clients.View','Employees.View'))=4) BEGIN SELECT RAISE(ABORT,'Current completed task and authorized project planner required'); END";
 const string TaskReopenApply=@"CREATE TRIGGER task_reopen_apply AFTER INSERT ON task_reopen_events BEGIN UPDATE project_tasks SET state='InProgress',revision=revision+1 WHERE id=NEW.task_id AND revision=NEW.completed_revision AND state='Completed'; SELECT CASE WHEN changes()!=1 THEN RAISE(ABORT,'Task reopen did not apply') END; END";
 const string TaskReopenNoUpdate=@"CREATE TRIGGER task_reopen_no_update BEFORE UPDATE ON task_reopen_events BEGIN SELECT RAISE(ABORT,'Task reopen history retained'); END";
 const string TaskReopenNoDelete=@"CREATE TRIGGER task_reopen_no_delete BEFORE DELETE ON task_reopen_events BEGIN SELECT RAISE(ABORT,'Task reopen history retained'); END";
 static string TaskState=>OldTaskState.Replace("(OLD.state='InProgress' AND NEW.state='Completed'))","(OLD.state='InProgress' AND NEW.state='Completed') OR (OLD.state='Completed' AND NEW.state='InProgress' AND NEW.revision=OLD.revision+1 AND EXISTS(SELECT 1 FROM task_reopen_events r WHERE r.task_id=OLD.id AND r.completed_revision=OLD.revision)))",StringComparison.Ordinal);
 static string Frozen=>OldFrozen.Replace("WHEN OLD.state!='Draft'","WHEN OLD.state!='Draft' AND NOT "+Reopen,StringComparison.Ordinal);
 static string State=>OldState.Replace("WHEN NOT ((","WHEN NOT ("+Reopen+" OR (",StringComparison.Ordinal);
 static string NewTable=>OldTable.Replace("site TEXT NOT NULL CHECK(length(trim(site)) BETWEEN 1 AND 300)","site TEXT NOT NULL CHECK(length(trim(site))<=300)",StringComparison.Ordinal).Replace("scope TEXT NOT NULL CHECK(length(trim(scope)) BETWEEN 1 AND 20000)","scope TEXT NOT NULL CHECK(length(trim(scope))<=20000)",StringComparison.Ordinal).Replace("fee_cents INTEGER NOT NULL CHECK(fee_cents BETWEEN 0 AND 999999999999)","fee_cents INTEGER CHECK(fee_cents BETWEEN 0 AND 999999999999)",StringComparison.Ordinal)[..^1]+",CHECK(state='Draft' OR (length(trim(site))>=1 AND fee_cents IS NOT NULL)))";
 static SqliteCommand Q(SqliteConnection c,SqliteTransaction? t,string sql){var q=c.CreateCommand();q.Transaction=t;q.CommandText=sql;return q;}
 static long Count(SqliteConnection c,SqliteTransaction? t,string sql){using var q=Q(c,t,sql);return Convert.ToInt64(q.ExecuteScalar());}
 static void Exec(SqliteConnection c,SqliteTransaction? t,string sql){using var q=Q(c,t,sql);q.ExecuteNonQuery();}
 static string Definition(SqliteConnection c,SqliteTransaction t,string name){using var q=Q(c,t,"SELECT sql FROM sqlite_schema WHERE name=$n");q.Parameters.AddWithValue("$n",name);return q.ExecuteScalar() as string??throw new ArgumentException("Missing proposal schema.");}
 static string Quote(string s)=>"\""+s.Replace("\"","\"\"")+"\"";
 static void CheckFk(SqliteConnection c,SqliteTransaction t){using var q=Q(c,t,"PRAGMA foreign_key_check");using var rows=q.ExecuteReader();if(rows.Read())throw new InvalidOperationException("Proposal migration foreign key failure.");}
 static HashSet<string> Excluded(bool next)
 {
  var x=new HashSet<string>(StringComparer.Ordinal){"table:proposals","index:sqlite_autoindex_proposals_1","trigger:proposal_frozen","trigger:proposal_state_guard","trigger:task_state_guard"};
  if(next)x.UnionWith(new[]{"table:proposal_issued_revisions","index:sqlite_autoindex_proposal_issued_revisions_1","trigger:proposal_revision_archive_guard","trigger:proposal_revision_no_update","trigger:proposal_revision_no_delete","table:task_reopen_events","index:sqlite_autoindex_task_reopen_events_1","trigger:task_reopen_insert_guard","trigger:task_reopen_apply","trigger:task_reopen_no_update","trigger:task_reopen_no_delete"});
  return x;
 }
 internal static void Apply(SqliteConnection c)
 {
  if(Count(c,null,"PRAGMA application_id")!=0||Count(c,null,"PRAGMA user_version")!=52||Count(c,null,"PRAGMA foreign_keys")!=1)throw new ArgumentException("Disposable schema-52 fixture required.");
  using(var pre=c.BeginTransaction(deferred:true))DirectWorkLedgerMigrationCandidate.Verify(c,pre);
  Exec(c,null,"PRAGMA foreign_keys=OFF");
  try
  {
   using var t=c.BeginTransaction(deferred:false);
   if(Count(c,t,"PRAGMA foreign_keys")!=0||Count(c,t,"PRAGMA user_version")!=52||Count(c,t,"PRAGMA application_id")!=0)throw new ArgumentException("Fixture changed.");
   if(Definition(c,t,"proposals")!=OldTable||Definition(c,t,"proposal_frozen")!=OldFrozen||Definition(c,t,"proposal_state_guard")!=OldState||Definition(c,t,"task_state_guard")!=OldTaskState)throw new ArgumentException("Unexpected proposal layout.");
   CheckFk(c,t);
   var before=DatabasePreservationWitness.Capture(c,t,52,false,Excluded(false));
   var objects=new List<(string Type,string Name,string Sql)>();
   using(var q=Q(c,t,"SELECT type,name,sql FROM sqlite_schema WHERE type IN ('trigger','view') OR (type='index' AND tbl_name='proposals' AND sql IS NOT NULL) ORDER BY rowid"))
   using(var rows=q.ExecuteReader())while(rows.Read()){if(objects.Count>=4096)throw new ArgumentException("Schema limit.");objects.Add((rows.GetString(0),rows.GetString(1),rows.GetString(2)));}
   foreach(var x in objects.Where(x=>x.Type=="trigger"))Exec(c,t,"DROP TRIGGER "+Quote(x.Name));
   foreach(var x in objects.Where(x=>x.Type=="view"))Exec(c,t,"DROP VIEW "+Quote(x.Name));
   Exec(c,t,NewTable.Replace("CREATE TABLE proposals(","CREATE TABLE proposals_candidate(",StringComparison.Ordinal));
   Exec(c,t,$"INSERT INTO proposals_candidate({Columns}) SELECT {Columns} FROM proposals");
   if(Count(c,t,$"SELECT count(*) FROM (SELECT {Columns} FROM proposals EXCEPT SELECT {Columns} FROM proposals_candidate)")!=0||Count(c,t,$"SELECT count(*) FROM (SELECT {Columns} FROM proposals_candidate EXCEPT SELECT {Columns} FROM proposals)")!=0)throw new InvalidOperationException("Original proposal evidence changed.");
   Exec(c,t,"DROP TABLE proposals; ALTER TABLE proposals_candidate RENAME TO proposals");
   foreach(var x in objects.Where(x=>x.Type=="index"))Exec(c,t,x.Sql);
   foreach(var x in objects.Where(x=>x.Type=="view"))Exec(c,t,x.Sql);
   foreach(var x in objects.Where(x=>x.Type=="trigger"&&x.Name is not ("proposal_frozen" or "proposal_state_guard" or "task_state_guard")))Exec(c,t,x.Sql);
   foreach(var sql in new[]{Archive,ArchiveGuard,NoUpdate,NoDelete,Frozen,State,TaskReopenTable,TaskReopenGuard,TaskReopenApply,TaskReopenNoUpdate,TaskReopenNoDelete,TaskState})Exec(c,t,sql);
   Exec(c,t,"PRAGMA user_version=53");
   if(DatabasePreservationWitness.Capture(c,t,Version,false,Excluded(true))!=before)throw new InvalidOperationException("Unrelated evidence changed.");
   Verify(c,t);t.Commit();
  }
  finally{Exec(c,null,"PRAGMA foreign_keys=ON");if(Count(c,null,"PRAGMA foreign_keys")!=1)throw new InvalidOperationException("Foreign keys unavailable.");}
 }
 internal static void Verify(SqliteConnection c,SqliteTransaction t)
 {
  if(Count(c,t,"PRAGMA user_version")!=Version||Count(c,t,"PRAGMA application_id")!=0)throw new ArgumentException("Isolated proposal intake candidate required.");
  if(Definition(c,t,"proposals")!=NewTable.Replace("CREATE TABLE proposals(","CREATE TABLE \"proposals\"(",StringComparison.Ordinal))throw new ArgumentException("Proposal layout mismatch.");
  foreach(var (name,sql) in new[]{("proposal_issued_revisions",Archive),("proposal_revision_archive_guard",ArchiveGuard),("proposal_revision_no_update",NoUpdate),("proposal_revision_no_delete",NoDelete),("proposal_frozen",Frozen),("proposal_state_guard",State),("task_reopen_events",TaskReopenTable),("task_reopen_insert_guard",TaskReopenGuard),("task_reopen_apply",TaskReopenApply),("task_reopen_no_update",TaskReopenNoUpdate),("task_reopen_no_delete",TaskReopenNoDelete),("task_state_guard",TaskState)})
   if(Definition(c,t,name)!=sql)throw new ArgumentException("Proposal history guard mismatch.");
  CheckFk(c,t);
 }
}
