using Microsoft.Data.Sqlite;
namespace PracticeManager.Persistence;

// Explicit disposable schema candidate only. No ordinary startup or live ledger
// write path is changed. Direct activities are not fabricated planned tasks.
internal static class DirectWorkTargetMigrationCandidate
{
 internal const int Version=51;
 const string Planner="EXISTS(SELECT 1 FROM users u WHERE u.id=NEW.actor_id AND u.active=1 AND u.force_password_change=0 AND (SELECT count(*) FROM role_permissions rp WHERE rp.role_id=u.role_id AND rp.allowed=1 AND rp.permission_code IN ('Projects.Plan','Projects.View','Clients.View','Employees.View'))=4)";
 const string EligibleProject="EXISTS(SELECT 1 FROM projects p JOIN project_operational_state v ON v.project_id=p.id JOIN project_start_authorizations a ON a.project_id=p.id JOIN project_conflict_cleared cr ON cr.project_id=p.id JOIN engagements e ON e.id=p.engagement_id JOIN proposals s ON s.id=e.proposal_id JOIN clients cl ON cl.id=s.client_id WHERE p.id=g.project_id AND p.state='Active' AND v.state='Active' AND cl.status='Active')";
 const string EligibleEmployee="EXISTS(SELECT 1 FROM employees e JOIN users u ON u.id=e.user_id JOIN role_permissions rp ON rp.role_id=u.role_id WHERE e.id=g.employee_id AND e.active=1 AND u.active=1 AND u.force_password_change=0 AND rp.permission_code='Work.Own' AND rp.allowed=1)";
 const string EligibleScope="(g.scope_change_id IS NULL OR EXISTS(SELECT 1 FROM project_scope_changes s JOIN project_scope_decisions d ON d.change_id=s.id WHERE s.id=g.scope_change_id AND s.project_id=g.project_id AND d.decision='Authorized'))";
 static IEnumerable<(string Name,string Sql)> Objects()
 {
  yield return ("direct_work_access",@"CREATE TABLE direct_work_access(id INTEGER PRIMARY KEY,project_id INTEGER NOT NULL REFERENCES projects(id),employee_id INTEGER NOT NULL REFERENCES employees(id),scope_change_id INTEGER REFERENCES project_scope_changes(id),valid_from TEXT NOT NULL CHECK(date(valid_from,'+0 days') IS valid_from),valid_until TEXT CHECK(valid_until IS NULL OR (date(valid_until,'+0 days') IS valid_until AND valid_until>=valid_from)),reason TEXT NOT NULL CHECK(length(trim(reason)) BETWEEN 1 AND 1000),actor_id INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL DEFAULT(strftime('%Y-%m-%dT%H:%M:%fZ','now')))");
  yield return ("direct_work_revocations",@"CREATE TABLE direct_work_revocations(access_id INTEGER PRIMARY KEY REFERENCES direct_work_access(id),reason TEXT NOT NULL CHECK(length(trim(reason)) BETWEEN 1 AND 1000),actor_id INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL DEFAULT(strftime('%Y-%m-%dT%H:%M:%fZ','now')))");
  yield return ("direct_work_activities",@"CREATE TABLE direct_work_activities(id INTEGER PRIMARY KEY,access_id INTEGER NOT NULL REFERENCES direct_work_access(id),activity TEXT NOT NULL COLLATE NOCASE CHECK(length(trim(activity)) BETWEEN 1 AND 200 AND trim(activity)=activity),actor_id INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL DEFAULT(strftime('%Y-%m-%dT%H:%M:%fZ','now')),UNIQUE(access_id,activity))");
  yield return ("direct_work_access_current",$@"CREATE VIEW direct_work_access_current AS SELECT g.* FROM direct_work_access g WHERE NOT EXISTS(SELECT 1 FROM direct_work_revocations r WHERE r.access_id=g.id) AND {EligibleProject} AND {EligibleEmployee} AND {EligibleScope}");
  yield return ("direct_work_access_guard",$@"CREATE TRIGGER direct_work_access_guard BEFORE INSERT ON direct_work_access WHEN NOT ({Planner}) OR NEW.valid_from<date('now','localtime') OR NOT EXISTS(SELECT 1 FROM (SELECT NEW.project_id AS project_id,NEW.employee_id AS employee_id,NEW.scope_change_id AS scope_change_id) g WHERE {EligibleProject} AND {EligibleEmployee} AND {EligibleScope}) OR EXISTS(SELECT 1 FROM direct_work_access g WHERE g.project_id=NEW.project_id AND g.employee_id=NEW.employee_id AND g.scope_change_id IS NEW.scope_change_id AND NOT EXISTS(SELECT 1 FROM direct_work_revocations r WHERE r.access_id=g.id) AND g.valid_from<=coalesce(NEW.valid_until,'9999-12-31') AND NEW.valid_from<=coalesce(g.valid_until,'9999-12-31')) BEGIN SELECT RAISE(ABORT,'Authorized active project, scope, employee and nonoverlapping access dates required'); END");
  yield return ("direct_work_revocation_guard",$"CREATE TRIGGER direct_work_revocation_guard BEFORE INSERT ON direct_work_revocations WHEN NOT ({Planner}) BEGIN SELECT RAISE(ABORT,'Project planning authorization required'); END");
  yield return ("direct_work_activity_guard",@"CREATE TRIGGER direct_work_activity_guard BEFORE INSERT ON direct_work_activities WHEN NOT EXISTS(SELECT 1 FROM direct_work_access_current g JOIN employees e ON e.id=g.employee_id WHERE g.id=NEW.access_id AND e.user_id=NEW.actor_id AND date('now','localtime') BETWEEN g.valid_from AND coalesce(g.valid_until,'9999-12-31')) BEGIN SELECT RAISE(ABORT,'Own current project activity access required'); END");
  foreach(var table in new[]{"direct_work_access","direct_work_revocations","direct_work_activities"})
   foreach(var operation in new[]{"UPDATE","DELETE"})
   {
    var name=table+"_no_"+operation.ToLowerInvariant();
    yield return (name,$"CREATE TRIGGER {name} BEFORE {operation} ON {table} BEGIN SELECT RAISE(ABORT,'Direct work evidence retained'); END");
   }
  yield return ("direct_work_target_projection",@"CREATE VIEW direct_work_target_projection AS SELECT 'Task' AS target_kind,w.id AS target_id,h.project_id,w.employee_id,w.scope_change_id,w.title AS activity FROM project_tasks w JOIN project_phases h ON h.id=w.phase_id UNION ALL SELECT 'DirectActivity',d.id,g.project_id,g.employee_id,g.scope_change_id,d.activity FROM direct_work_activities d JOIN direct_work_access g ON g.id=d.access_id");
  yield return ("direct_work_legacy_submission_projection",@"CREATE VIEW direct_work_legacy_submission_projection AS SELECT s.id AS submission_id,t.target_kind,t.target_id,t.project_id,s.employee_id,t.scope_change_id,t.activity,s.kind,s.work_date,s.minutes,s.amount_cents FROM work_submissions s JOIN direct_work_target_projection t ON t.target_kind='Task' AND t.target_id=s.task_id");
 }
 static SqliteCommand Q(SqliteConnection c,SqliteTransaction t,string sql){var q=c.CreateCommand();q.Transaction=t;q.CommandText=sql;return q;}
 static long Count(SqliteConnection c,SqliteTransaction t,string sql){using var q=Q(c,t,sql);return Convert.ToInt64(q.ExecuteScalar());}
 static void Exec(SqliteConnection c,SqliteTransaction t,string sql){using var q=Q(c,t,sql);q.ExecuteNonQuery();}
 internal static string Apply(SqliteConnection c,SqliteTransaction t,bool freshEmpty=false)
 {
  var version=Count(c,t,"PRAGMA user_version");
  if(version is not (47 or 50)||Count(c,t,"PRAGMA application_id")!=0||Count(c,t,"PRAGMA foreign_keys")!=1||(freshEmpty?(version!=47||Count(c,t,"SELECT count(*) FROM firms")!=0||Count(c,t,"SELECT count(*) FROM users")!=0||Count(c,t,"SELECT count(*) FROM audit_events")!=0||Count(c,t,"SELECT count(*) FROM proposals")!=0||Count(c,t,"SELECT count(*) FROM projects")!=0||Count(c,t,"SELECT count(*) FROM work_submissions")!=0):Count(c,t,"SELECT count(*) FROM firms WHERE id=1")!=1))
   throw new ArgumentException("Use a disposable initialized non-production schema-47 or schema-50 fixture.");
  if(version==50)_=LocalPractice.VerifyFirmComplianceLayout(c,t);
  if(Count(c,t,"SELECT count(*) FROM sqlite_schema WHERE name LIKE 'direct_work_%'")!=0)throw new ArgumentException("Unexpected existing direct work objects.");
  var before=DatabasePreservationWitness.Capture(c,t,(int)version,false);
  foreach(var (_,sql) in Objects())Exec(c,t,sql);
  Exec(c,t,"PRAGMA user_version=51");
  Verify(c,t);
  var excluded=new HashSet<string>(StringComparer.Ordinal);
  using(var q=Q(c,t,"SELECT type,name FROM sqlite_schema WHERE name LIKE 'direct_work_%' OR name LIKE 'sqlite_autoindex_direct_work_%'"))
  using(var rows=q.ExecuteReader())while(rows.Read())excluded.Add(rows.GetString(0)+":"+rows.GetString(1));
  if(DatabasePreservationWitness.Capture(c,t,Version,false,excluded)!=before)
   throw new InvalidOperationException("Direct work migration changed original database evidence.");
  return before;
 }
 internal static void Verify(SqliteConnection c,SqliteTransaction t)
 {
  if(Count(c,t,"PRAGMA user_version")!=Version||Count(c,t,"PRAGMA application_id")!=0)throw new ArgumentException("Direct work candidate identity required.");
  VerifyObjects(c,t);
  if(Count(c,t,"SELECT count(*) FROM direct_work_legacy_submission_projection")!=Count(c,t,"SELECT count(*) FROM work_submissions")||
     Count(c,t,"SELECT coalesce(sum(minutes),0) FROM direct_work_legacy_submission_projection")!=Count(c,t,"SELECT coalesce(sum(minutes),0) FROM work_submissions")||
     Count(c,t,"SELECT coalesce(sum(amount_cents),0) FROM direct_work_legacy_submission_projection")!=Count(c,t,"SELECT coalesce(sum(amount_cents),0) FROM work_submissions"))
   throw new InvalidOperationException("Existing work ledger projection changed.");
  using var fk=Q(c,t,"PRAGMA foreign_key_check");using var rows=fk.ExecuteReader();if(rows.Read())throw new InvalidOperationException("Direct work foreign-key integrity failed.");
 }
 internal static void VerifyObjects(SqliteConnection c,SqliteTransaction t)
 {
  foreach(var (name,sql) in Objects())
  {
   using var q=Q(c,t,"SELECT sql FROM sqlite_schema WHERE name=$n");q.Parameters.AddWithValue("$n",name);
   if(q.ExecuteScalar() is not string actual||actual!=sql)throw new InvalidOperationException("Direct work layout mismatch.");
  }
 }
}
