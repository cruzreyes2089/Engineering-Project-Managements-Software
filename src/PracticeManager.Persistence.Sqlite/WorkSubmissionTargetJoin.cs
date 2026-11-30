using Microsoft.Data.Sqlite;
namespace PracticeManager.Persistence;
public sealed partial class LocalPractice
{
 // Only the disposable common-ledger candidate uses the new target mapping.
 // Existing installed schemas continue resolving original planned tasks.
 // Alias h provides project_id, scope_change_id and title for actual facts.
 static string WorkSubmissionTargetJoin(SqliteConnection c,SqliteTransaction t)
 {
  var schema=Convert.ToInt64(Scalar(c,t,"PRAGMA user_version"));
  if(schema==DirectExpenseMigrationCandidate.Version)
  {
   var app=Convert.ToInt32(Scalar(c,t,"PRAGMA application_id"));
   if(app is not (0 or ProductionWorkspaceIdentityCandidate.ApplicationId))throw new ArgumentException("Unexpected work ledger identity.");
   DirectExpenseMigrationCandidate.Verify(c,t,app);
   return " JOIN direct_work_common_ledger h ON h.submission_id=s.id ";
  }
  if(schema is DirectWorkLedgerMigrationCandidate.Version or ProposalIntakeMigrationCandidate.Version)
  {
   if(Convert.ToInt64(Scalar(c,t,"PRAGMA application_id"))!=0&&(schema!=53||Convert.ToInt64(Scalar(c,t,"PRAGMA application_id"))!=ProductionWorkspaceIdentityCandidate.ApplicationId))throw new InvalidOperationException("Unexpected direct ledger identity.");
   return " JOIN direct_work_common_ledger h ON h.submission_id=s.id ";
  }
  return " JOIN (SELECT w.id AS task_id,p.project_id,w.scope_change_id,w.title AS activity FROM project_tasks w JOIN project_phases p ON p.id=w.phase_id) h ON h.task_id=s.task_id ";
 }
}
