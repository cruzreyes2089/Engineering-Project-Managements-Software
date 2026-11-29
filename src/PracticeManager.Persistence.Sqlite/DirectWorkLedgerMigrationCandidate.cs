using Microsoft.Data.Sqlite;
namespace PracticeManager.Persistence;

// Disposable schema-52 rehearsal only. A single work_submissions ledger keeps
// the original IDs and foreign keys. Never invoke from installed startup.
internal static class DirectWorkLedgerMigrationCandidate
{
 internal const int Version=52;
 const string LegacyColumns="id,operation_key,employee_id,task_id,kind,work_date,minutes,amount_cents,category,description,submitted_by,submitted_utc,replaces_submission_id,historical_closure_id,historical_reason";
 const string OldTask="task_id INTEGER NOT NULL REFERENCES project_tasks(id) ON DELETE RESTRICT";
 const string NewTask="task_id INTEGER REFERENCES project_tasks(id) ON DELETE RESTRICT,direct_activity_id INTEGER REFERENCES direct_work_activities(id) ON DELETE RESTRICT";
 internal const string Projection=@"CREATE VIEW direct_work_common_ledger AS SELECT s.id AS submission_id,s.operation_key,t.target_kind,t.target_id,t.project_id,s.employee_id,t.scope_change_id,t.activity,s.kind,s.work_date,s.minutes,s.amount_cents,s.description,s.submitted_by,CASE WHEN EXISTS(SELECT 1 FROM work_invalidations i WHERE i.submission_id=s.id) THEN 'Invalidated' ELSE coalesce(r.decision,'Submitted') END AS review_state,coalesce(b.classification,'Unclassified') AS classification FROM work_submissions s JOIN direct_work_target_projection t ON (s.task_id IS NOT NULL AND t.target_kind='Task' AND t.target_id=s.task_id) OR (s.direct_activity_id IS NOT NULL AND t.target_kind='DirectActivity' AND t.target_id=s.direct_activity_id) LEFT JOIN work_reviews r ON r.submission_id=s.id LEFT JOIN work_billing_classifications b ON b.submission_id=s.id";
 const string DirectGuard=@"CREATE TRIGGER direct_work_submission_guard BEFORE INSERT ON work_submissions WHEN NEW.direct_activity_id IS NOT NULL AND (NEW.kind!='Time' OR NEW.replaces_submission_id IS NOT NULL OR NEW.historical_closure_id IS NOT NULL OR NEW.historical_reason IS NOT NULL OR NOT EXISTS(SELECT 1 FROM direct_work_activities d JOIN direct_work_access_current g ON g.id=d.access_id JOIN employees e ON e.id=g.employee_id WHERE d.id=NEW.direct_activity_id AND e.id=NEW.employee_id AND e.user_id=NEW.submitted_by AND NEW.work_date BETWEEN g.valid_from AND coalesce(g.valid_until,'9999-12-31') AND NEW.work_date<=date('now','localtime') AND date(NEW.work_date,'+0 days') IS NEW.work_date AND date('now','localtime') BETWEEN g.valid_from AND coalesce(g.valid_until,'9999-12-31'))) BEGIN SELECT RAISE(ABORT,'Own authorized direct time and valid work date required'); END";
 // Preserve the exact legacy invoice guard until its replacement is verified.
 // Closeout remains explicitly held until correction and lifecycle integration.
 const string LegacyInvoiceGuard=@"CREATE TRIGGER invoice_source_guard BEFORE INSERT ON invoice_draft_lines WHEN NEW.source_id IS NOT NULL AND (NOT EXISTS(SELECT 1 FROM work_submissions s JOIN work_reviews r ON r.submission_id=s.id JOIN work_billing_classifications b ON b.submission_id=s.id JOIN project_tasks k ON k.id=s.task_id JOIN project_phases h ON h.id=k.phase_id JOIN invoice_drafts d ON d.id=NEW.draft_id WHERE s.id=NEW.source_id AND s.kind=NEW.line_type AND r.decision='Approved' AND b.classification='Billable' AND h.project_id=d.project_id AND k.scope_change_id IS NULL) OR EXISTS(SELECT 1 FROM invoice_draft_lines l LEFT JOIN invoice_draft_decisions x ON x.draft_id=l.draft_id WHERE l.source_id=NEW.source_id AND coalesce(x.decision,'Draft')!='Cancelled')) BEGIN SELECT RAISE(ABORT,'Unavailable billing source'); END";
 const string CommonInvoiceGuard=@"CREATE TRIGGER invoice_source_guard BEFORE INSERT ON invoice_draft_lines WHEN NEW.source_id IS NOT NULL AND (NOT EXISTS(SELECT 1 FROM direct_work_common_ledger s JOIN invoice_drafts d ON d.id=NEW.draft_id WHERE s.submission_id=NEW.source_id AND s.kind=NEW.line_type AND s.review_state='Approved' AND s.classification='Billable' AND s.project_id=d.project_id AND s.scope_change_id IS NULL) OR EXISTS(SELECT 1 FROM invoice_draft_lines l LEFT JOIN invoice_draft_decisions x ON x.draft_id=l.draft_id WHERE l.source_id=NEW.source_id AND coalesce(x.decision,'Draft')!='Cancelled')) BEGIN SELECT RAISE(ABORT,'Unavailable billing source'); END";
 const string CloseHold=@"CREATE TRIGGER direct_work_close_candidate_hold BEFORE INSERT ON project_lifecycle_events WHEN NEW.state='OperationalClosed' AND EXISTS(SELECT 1 FROM direct_work_common_ledger s WHERE s.project_id=NEW.project_id AND s.target_kind='DirectActivity') BEGIN SELECT RAISE(ABORT,'Direct work closeout not yet qualified'); END";
 static string Quote(string s)=>"\""+s.Replace("\"","\"\"")+"\"";
 static SqliteCommand Q(SqliteConnection c,SqliteTransaction? t,string sql){var q=c.CreateCommand();q.Transaction=t;q.CommandText=sql;return q;}
 static long Count(SqliteConnection c,SqliteTransaction? t,string sql){using var q=Q(c,t,sql);return Convert.ToInt64(q.ExecuteScalar());}
 static void Exec(SqliteConnection c,SqliteTransaction? t,string sql){using var q=Q(c,t,sql);q.ExecuteNonQuery();}
 static string Text(SqliteConnection c,SqliteTransaction t,string sql){using var q=Q(c,t,sql);return q.ExecuteScalar() as string??throw new InvalidOperationException("Expected schema definition.");}
 static List<(string Type,string Name,string Sql)> SavedObjects(SqliteConnection c,SqliteTransaction t)
 {
  using var q=Q(c,t,"SELECT type,name,sql FROM sqlite_schema WHERE type IN ('trigger','view') OR (type='index' AND tbl_name='work_submissions' AND sql IS NOT NULL) ORDER BY rowid");using var r=q.ExecuteReader();var rows=new List<(string,string,string)>();
  while(r.Read()){if(rows.Count>=4096||r.IsDBNull(2))throw new ArgumentException("Unexpected migration schema.");rows.Add((r.GetString(0),r.GetString(1),r.GetString(2)));}
  return rows;
 }
 static void CheckForeignKeys(SqliteConnection c,SqliteTransaction t)
 {
  using var q=Q(c,t,"PRAGMA foreign_key_check");using var r=q.ExecuteReader();if(r.Read())throw new InvalidOperationException("Direct work ledger foreign-key failure.");
 }
 internal static void Apply(SqliteConnection c)
 {
  if(Count(c,null,"PRAGMA application_id")!=0||Count(c,null,"PRAGMA user_version")!=51||Count(c,null,"PRAGMA foreign_keys")!=1)
   throw new ArgumentException("A closed disposable schema-51 fixture with foreign keys enabled is required.");
  // SQLite's documented table rebuild procedure requires disabling enforcement
  // on this connection outside the transaction. Check all FKs before/after,
  // restore enforcement in finally, and never run this against a live workspace.
  using(var pre=c.BeginTransaction(deferred:true)){DirectWorkTargetMigrationCandidate.Verify(c,pre);}
  Exec(c,null,"PRAGMA foreign_keys=OFF");
  try
  {
   if(Count(c,null,"PRAGMA foreign_keys")!=0)throw new InvalidOperationException("Migration connection not isolated.");
   using var t=c.BeginTransaction(deferred:false);
   if(Count(c,t,"PRAGMA user_version")!=51||Count(c,t,"PRAGMA application_id")!=0)throw new ArgumentException("Fixture changed.");
   DirectWorkTargetMigrationCandidate.Verify(c,t);
   CheckForeignKeys(c,t);
   var before=DatabasePreservationWitness.Capture(c,t,51,false,new HashSet<string>(StringComparer.Ordinal){"table:work_submissions","index:sqlite_autoindex_work_submissions_1","trigger:invoice_source_guard"});
   var old=Text(c,t,"SELECT sql FROM sqlite_schema WHERE type='table' AND name='work_submissions'");
   if(!old.StartsWith("CREATE TABLE work_submissions(",StringComparison.Ordinal)||old.Split(OldTask,StringSplitOptions.None).Length!=2||!old.EndsWith(")",StringComparison.Ordinal))throw new ArgumentException("Work ledger schema requires review.");
   var objects=SavedObjects(c,t);
   if(objects.Single(x=>x.Name=="invoice_source_guard").Sql!=LegacyInvoiceGuard)throw new InvalidOperationException("Legacy invoice guard differs; review migration.");
   // Drop views and triggers only in this transactional disposable rebuild;
   // recreate their exact SQL, including all unrelated guards, before commit.
   foreach(var item in objects.Where(x=>x.Type=="trigger"))Exec(c,t,"DROP TRIGGER "+Quote(item.Name));
   foreach(var item in objects.Where(x=>x.Type=="view"))Exec(c,t,"DROP VIEW "+Quote(item.Name));
   var ddl=old.Replace("CREATE TABLE work_submissions(","CREATE TABLE work_submissions_candidate(",StringComparison.Ordinal).Replace(OldTask,NewTask,StringComparison.Ordinal);
   ddl=ddl[..^1]+",CHECK((task_id IS NULL)!=(direct_activity_id IS NULL)))";
   Exec(c,t,ddl);
   Exec(c,t,$"INSERT INTO work_submissions_candidate({LegacyColumns}) SELECT {LegacyColumns} FROM work_submissions");
   if(Count(c,t,$"SELECT count(*) FROM (SELECT {LegacyColumns} FROM work_submissions EXCEPT SELECT {LegacyColumns} FROM work_submissions_candidate)")!=0||
      Count(c,t,$"SELECT count(*) FROM (SELECT {LegacyColumns} FROM work_submissions_candidate EXCEPT SELECT {LegacyColumns} FROM work_submissions)")!=0||
      Count(c,t,"SELECT count(*) FROM work_submissions_candidate WHERE direct_activity_id IS NOT NULL")!=0)
    throw new InvalidOperationException("Legacy work evidence changed during rebuild.");
   Exec(c,t,"DROP TABLE work_submissions; ALTER TABLE work_submissions_candidate RENAME TO work_submissions");
   foreach(var item in objects.Where(x=>x.Type=="index"))Exec(c,t,item.Sql);
   foreach(var item in objects.Where(x=>x.Type=="view"))Exec(c,t,item.Sql);
   foreach(var item in objects.Where(x=>x.Type=="trigger"&&x.Name!="invoice_source_guard"))Exec(c,t,item.Sql);
   foreach(var sql in new[]{Projection,DirectGuard,CommonInvoiceGuard,CloseHold})Exec(c,t,sql);
   Exec(c,t,"PRAGMA user_version=52");
   var excluded=new HashSet<string>(StringComparer.Ordinal){"table:work_submissions","index:sqlite_autoindex_work_submissions_1","view:direct_work_common_ledger","trigger:direct_work_submission_guard","trigger:invoice_source_guard","trigger:direct_work_close_candidate_hold"};
   if(DatabasePreservationWitness.Capture(c,t,Version,false,excluded)!=before)throw new InvalidOperationException("Migration changed unrelated database evidence.");
   Verify(c,t);t.Commit();
  }
  finally{Exec(c,null,"PRAGMA foreign_keys=ON");if(Count(c,null,"PRAGMA foreign_keys")!=1)throw new InvalidOperationException("Foreign-key enforcement could not be restored.");}
 }
 internal static void Verify(SqliteConnection c,SqliteTransaction t)
 {
  if(Count(c,t,"PRAGMA user_version")!=Version||Count(c,t,"PRAGMA application_id")!=0)throw new ArgumentException("Isolated direct ledger candidate required.");
  foreach(var (name,sql) in new[]{("direct_work_common_ledger",Projection),("direct_work_submission_guard",DirectGuard),("invoice_source_guard",CommonInvoiceGuard),("direct_work_close_candidate_hold",CloseHold)})
  {
   using var q=Q(c,t,"SELECT sql FROM sqlite_schema WHERE name=$n");q.Parameters.AddWithValue("$n",name);if(q.ExecuteScalar() is not string actual||actual!=sql)throw new InvalidOperationException("Direct ledger guard changed.");
  }
  if(Count(c,t,"SELECT count(*) FROM direct_work_common_ledger")!=Count(c,t,"SELECT count(*) FROM work_submissions")||
     Count(c,t,"SELECT coalesce(sum(minutes),0) FROM direct_work_common_ledger")!=Count(c,t,"SELECT coalesce(sum(minutes),0) FROM work_submissions")||
     Count(c,t,"SELECT coalesce(sum(amount_cents),0) FROM direct_work_common_ledger")!=Count(c,t,"SELECT coalesce(sum(amount_cents),0) FROM work_submissions"))
   throw new InvalidOperationException("Common ledger projection does not account for all actual work.");
  CheckForeignKeys(c,t);
 }
}
