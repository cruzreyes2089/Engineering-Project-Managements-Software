using Microsoft.Data.Sqlite;
namespace PracticeManager.Persistence;

// Schema-54 disposable rehearsal only. Never invoke from installed startup.
// Keep the qualified schema-53 definitions immutable.
internal static class DirectExpenseMigrationCandidate
{
 internal const int Version=54;
 const string Submit="direct_work_submission_guard", Replace="direct_work_replacement_guard";
 static readonly HashSet<string> Changed=new(new[]{"trigger:"+Submit,"trigger:"+Replace}.Concat(WeeklyDraftSchemaCandidate.Objects),StringComparer.Ordinal);
 static SqliteCommand Q(SqliteConnection c,SqliteTransaction t,string sql){var q=c.CreateCommand();q.Transaction=t;q.CommandText=sql;return q;}
 static long Count(SqliteConnection c,SqliteTransaction t,string sql){using var q=Q(c,t,sql);return Convert.ToInt64(q.ExecuteScalar());}
 static void Exec(SqliteConnection c,SqliteTransaction t,string sql){using var q=Q(c,t,sql);q.ExecuteNonQuery();}
 static string Definition(SqliteConnection c,SqliteTransaction t,string name)
 {
  using var q=Q(c,t,"SELECT sql FROM sqlite_schema WHERE type='trigger' AND name=$n");q.Parameters.AddWithValue("$n",name);
  return q.ExecuteScalar() as string??throw new InvalidOperationException("Expected direct work trigger.");
 }
 static string ChangeOnce(string value,string from,string to)
 {
  if(value.Split(from,StringSplitOptions.None).Length!=2)throw new InvalidOperationException("Unexpected guard definition.");
  return value.Replace(from,to,StringComparison.Ordinal);
 }
 internal static string ExpenseSubmissionGuard(string sql)
 {
  var submit=ChangeOnce(sql,"NEW.kind!='Time'","(NEW.kind NOT IN ('Time','Expense') OR (NEW.kind='Expense' AND (NEW.minutes IS NOT NULL OR NEW.amount_cents IS NULL OR typeof(NEW.amount_cents)!='integer' OR NEW.amount_cents NOT BETWEEN 1 AND 999999999999 OR NEW.category IS NULL OR NEW.category NOT IN ('Travel','Meals','Supplies','Permit','Other'))))");
  submit=ChangeOnce(submit,"Own authorized direct time and valid work date required","Own authorized direct work and valid work date required");
  return submit;
 }
 internal static string ExpenseReplacementGuard(string sql)
 {
  return ChangeOnce(sql,"s.kind='Time' AND NEW.kind='Time'","s.kind=NEW.kind AND NEW.kind IN ('Time','Expense')");
 }
 internal static void Verify(SqliteConnection c,SqliteTransaction t,int expectedApplicationId=0)
 {
  if(Count(c,t,"PRAGMA user_version")!=Version||expectedApplicationId is not (0 or ProductionWorkspaceIdentityCandidate.RecoveryApplicationId or ProductionWorkspaceIdentityCandidate.ApplicationId)||Count(c,t,"PRAGMA application_id")!=expectedApplicationId||Count(c,t,"PRAGMA foreign_keys")!=1)throw new ArgumentException("Disposable or detached schema-54 fixture required.");
  DirectWorkLedgerMigrationCandidate.VerifyExpenseRehearsal(c,t,expectedApplicationId);
  WeeklyDraftSchemaCandidate.Verify(c,t);
 }
 internal static void Apply(SqliteConnection c)
 {
  using var t=c.BeginTransaction(deferred:false);
  if(Count(c,t,"PRAGMA application_id")!=0||Count(c,t,"PRAGMA user_version")!=53||Count(c,t,"PRAGMA foreign_keys")!=1)
   throw new ArgumentException("Disposable schema-53 fixture required; installed workspaces refused.");
  ProposalIntakeMigrationCandidate.Verify(c,t);
  DirectWorkLedgerMigrationCandidate.Verify(c,t);
  var before=DatabasePreservationWitness.Capture(c,t,53,false,Changed);
  // Permit expense facts only on the identical own authorized direct target.
  // Explicitly constrain USD cents, category and shape independently of UI.
  var submit=ExpenseSubmissionGuard(Definition(c,t,Submit));
  var replacement=ExpenseReplacementGuard(Definition(c,t,Replace));
  Exec(c,t,"DROP TRIGGER "+Submit);Exec(c,t,submit);
  Exec(c,t,"DROP TRIGGER "+Replace);Exec(c,t,replacement);
  WeeklyDraftSchemaCandidate.Create(c,t);
  Exec(c,t,"PRAGMA user_version=54");
  if(Definition(c,t,Submit)!=submit||Definition(c,t,Replace)!=replacement||
     DatabasePreservationWitness.Capture(c,t,Version,false,Changed)!=before)
   throw new InvalidOperationException("Direct expense migration altered unrelated evidence.");
  using(var q=Q(c,t,"PRAGMA foreign_key_check"))using(var r=q.ExecuteReader())if(r.Read())throw new InvalidOperationException("Direct expense foreign key failure.");
  Verify(c,t);t.Commit();
 }
}
