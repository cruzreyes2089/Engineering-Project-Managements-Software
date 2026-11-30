using Microsoft.Data.Sqlite;
namespace PracticeManager.Persistence;

// Schema-54 rehearsal. Drafts are editable private working data, never
// payroll or billing facts. No installed startup entry point.
internal static class WeeklyDraftSchemaCandidate
{
 internal const string Table="CREATE TABLE weekly_time_drafts(employee_id INTEGER NOT NULL REFERENCES employees(id),week_monday TEXT NOT NULL CHECK(length(week_monday)=10 AND date(week_monday,'+0 days') IS week_monday AND strftime('%w',week_monday)='1'),revision INTEGER NOT NULL CHECK(typeof(revision)='integer' AND revision BETWEEN 1 AND 2147483647),payload TEXT NOT NULL CHECK(typeof(payload)='text' AND length(CAST(payload AS BLOB)) BETWEEN 2 AND 2097152),actor_id INTEGER NOT NULL REFERENCES users(id),recorded_utc TEXT NOT NULL,PRIMARY KEY(employee_id,week_monday))";
 internal const string Insert="CREATE TRIGGER weekly_time_drafts_insert_guard BEFORE INSERT ON weekly_time_drafts WHEN NEW.revision!=1 OR NOT EXISTS(SELECT 1 FROM employees e JOIN users u ON u.id=e.user_id WHERE e.id=NEW.employee_id AND e.active=1 AND u.active=1 AND u.id=NEW.actor_id) BEGIN SELECT RAISE(ABORT,'Own active draft required'); END";
 internal const string Update="CREATE TRIGGER weekly_time_drafts_update_guard BEFORE UPDATE ON weekly_time_drafts WHEN NEW.employee_id!=OLD.employee_id OR NEW.week_monday!=OLD.week_monday OR NEW.revision!=OLD.revision+1 OR NOT EXISTS(SELECT 1 FROM employees e JOIN users u ON u.id=e.user_id WHERE e.id=NEW.employee_id AND e.active=1 AND u.active=1 AND u.id=NEW.actor_id) BEGIN SELECT RAISE(ABORT,'Own current draft revision required'); END";
 internal const string Delete="CREATE TRIGGER weekly_time_drafts_no_delete BEFORE DELETE ON weekly_time_drafts BEGIN SELECT RAISE(ABORT,'Discard by saving an empty draft'); END";
 internal static readonly string[] Objects={"table:weekly_time_drafts","index:sqlite_autoindex_weekly_time_drafts_1","trigger:weekly_time_drafts_insert_guard","trigger:weekly_time_drafts_update_guard","trigger:weekly_time_drafts_no_delete"};
 internal static void Create(SqliteConnection c,SqliteTransaction t)
 {
  foreach(var sql in new[]{Table,Insert,Update,Delete}){using var q=c.CreateCommand();q.Transaction=t;q.CommandText=sql;q.ExecuteNonQuery();}
  Verify(c,t);
 }
 internal static void Verify(SqliteConnection c,SqliteTransaction t)
 {
  foreach(var (name,sql) in new[]{("weekly_time_drafts",Table),("weekly_time_drafts_insert_guard",Insert),("weekly_time_drafts_update_guard",Update),("weekly_time_drafts_no_delete",Delete)})
  {
   using var q=c.CreateCommand();q.Transaction=t;q.CommandText="SELECT sql FROM sqlite_schema WHERE name=$n";q.Parameters.AddWithValue("$n",name);
   if(q.ExecuteScalar() is not string actual||actual!=sql)throw new InvalidOperationException("Weekly draft schema changed.");
  }
 }
}
