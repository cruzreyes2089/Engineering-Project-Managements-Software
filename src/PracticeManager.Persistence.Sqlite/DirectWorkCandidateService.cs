using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

// Internal synthetic schema-52 service; no installed or public UI entry point.
internal sealed record DirectWorkChoice(long AccessId,long ProjectId,string ProjectNumber,long? ScopeChangeId,DateOnly From,DateOnly? Through);
internal sealed record DirectTimeInput(Guid OperationKey,long AccessId,string Activity,DateOnly Date,int Minutes,string Description);
internal sealed record DirectTimeRow(long SubmissionId,long ProjectId,string Activity,DateOnly Date,int Minutes,string ReviewState,string Classification);
public sealed partial class LocalPractice
{
 void RequireDirectLedgerCandidate(SqliteConnection c,SqliteTransaction t)
 {
  if(productionFixtureLayout!=null)throw new UnauthorizedAccessException("Disposable direct work candidate required.");
  DirectWorkLedgerMigrationCandidate.Verify(c,t);
 }
 internal long GrantDirectWorkCandidate(long project,long employee,long? scope,DateOnly from,DateOnly? through,string reason)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);RequireDirectLedgerCandidate(c,t);var actor=RequirePlan(c,t);
  if(from<DateOnly.FromDateTime(DateTime.Today)||(through.HasValue&&through.Value<from))throw new ArgumentException("Current or future access dates required.");
  var note=Validation.Text(reason,1000,"Project access reason",true);
  try{Exec(c,t,"INSERT INTO direct_work_access(project_id,employee_id,scope_change_id,valid_from,valid_until,reason,actor_id) VALUES($p,$e,$s,$f,$u,$n,$a)",("$p",project),("$e",employee),("$s",scope),("$f",PlanDate(from)),("$u",through.HasValue?PlanDate(through.Value):null),("$n",note),("$a",actor));}
  catch(SqliteException ex) when(ex.SqliteErrorCode==19){throw new ArgumentException("Project, employee, scope or access dates unavailable.",ex);}
  var id=Last(c,t);Audit(c,t,actor,"GrantDirectWork","DirectWorkAccess",id);t.Commit();return id;
 }
 internal void RevokeDirectWorkCandidate(long access,string reason)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);RequireDirectLedgerCandidate(c,t);var actor=RequirePlan(c,t);
  var note=Validation.Text(reason,1000,"Revocation reason",true);
  try{Exec(c,t,"INSERT INTO direct_work_revocations(access_id,reason,actor_id) VALUES($i,$n,$a)",("$i",access),("$n",note),("$a",actor));}
  catch(SqliteException ex) when(ex.SqliteErrorCode==19){throw new ArgumentException("Access grant missing or already revoked.",ex);}
  Audit(c,t,actor,"RevokeDirectWork","DirectWorkAccess",access);t.Commit();
 }
 internal IReadOnlyList<DirectWorkChoice> ReadOwnDirectWorkChoicesCandidate(DateOnly date)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireDirectLedgerCandidate(c,t);var employee=OwnEmployee(c,t);
  if(date==DateOnly.MinValue||date>DateOnly.FromDateTime(DateTime.Today))throw new ArgumentException("Valid work date required.");
  using var q=Command(c,t,@"SELECT g.id,g.project_id,p.project_no,g.scope_change_id,g.valid_from,g.valid_until FROM direct_work_access_current g JOIN projects p ON p.id=g.project_id WHERE g.employee_id=$e AND $d BETWEEN g.valid_from AND coalesce(g.valid_until,'9999-12-31') AND date('now','localtime') BETWEEN g.valid_from AND coalesce(g.valid_until,'9999-12-31') ORDER BY p.project_no,g.id LIMIT 501",("$e",employee),("$d",PlanDate(date)));
  using var r=q.ExecuteReader();var rows=new List<DirectWorkChoice>();
  while(r.Read()){if(rows.Count==500)throw new ArgumentException("Too many accessible projects.");rows.Add(new(r.GetInt64(0),r.GetInt64(1),r.GetString(2),ReadOptionalId(r,3),ReadPlanDate(r.GetString(4)),r.IsDBNull(5)?null:ReadPlanDate(r.GetString(5))));}
  return rows.AsReadOnly();
 }
 internal long SubmitDirectTimeCandidate(DirectTimeInput input)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);RequireDirectLedgerCandidate(c,t);var employee=OwnEmployee(c,t);var actor=Require(c,t,"Work.Own");
  if(input.OperationKey==Guid.Empty||input.Date==DateOnly.MinValue||input.Date>DateOnly.FromDateTime(DateTime.Today)||input.Minutes is <1 or >1440)throw new ArgumentException("Valid work date, operation and duration required.");
  var activity=Validation.Text(input.Activity,200,"Activity",true);var note=Validation.Text(input.Description,1000,"Work description",true);
  var key=input.OperationKey.ToString("D");var date=PlanDate(input.Date);
  using(var q=Command(c,t,@"SELECT s.id,s.employee_id,s.submitted_by,s.kind,s.work_date,s.minutes,s.description,d.access_id,d.activity FROM work_submissions s LEFT JOIN direct_work_activities d ON d.id=s.direct_activity_id WHERE s.operation_key=$k",("$k",key)))
  using(var row=q.ExecuteReader())
  {
   if(row.Read())
   {
    if(row.IsDBNull(7)||row.GetInt64(1)!=employee||row.GetInt64(2)!=actor||row.GetString(3)!="Time"||row.GetString(4)!=date||row.GetInt32(5)!=input.Minutes||row.GetString(6)!=note||row.GetInt64(7)!=input.AccessId||!string.Equals(row.GetString(8),activity,StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Operation conflict.");
    return row.GetInt64(0);
   }
  }
  if(Scalar(c,t,"SELECT id FROM overhead_time WHERE operation_key=$k",("$k",key))!=null)throw new ArgumentException("Operation conflict.");
  if(Convert.ToInt64(Scalar(c,t,@"SELECT count(*) FROM direct_work_access_current g WHERE g.id=$i AND g.employee_id=$e AND $d BETWEEN g.valid_from AND coalesce(g.valid_until,'9999-12-31') AND date('now','localtime') BETWEEN g.valid_from AND coalesce(g.valid_until,'9999-12-31')",("$i",input.AccessId),("$e",employee),("$d",date)))!=1)
   throw new ArgumentException("Select a currently authorized project and scope.");
  var existing=Convert.ToInt64(Scalar(c,t,"SELECT coalesce((SELECT minutes FROM combined_daily_time WHERE employee_id=$e AND work_date=$d),0)",("$e",employee),("$d",date)));
  if(existing+input.Minutes>1440)throw new ArgumentException("Daily time exceeds 24 hours.");
  var target=Scalar(c,t,"SELECT id FROM direct_work_activities WHERE access_id=$i AND activity=$n COLLATE NOCASE",("$i",input.AccessId),("$n",activity));
  if(target==null){Exec(c,t,"INSERT INTO direct_work_activities(access_id,activity,actor_id) VALUES($i,$n,$a)",("$i",input.AccessId),("$n",activity),("$a",actor));target=Last(c,t);}
  Exec(c,t,@"INSERT INTO work_submissions(operation_key,employee_id,direct_activity_id,kind,work_date,minutes,description,submitted_by,submitted_utc) VALUES($k,$e,$i,'Time',$d,$m,$n,$a,$u)",("$k",key),("$e",employee),("$i",target),("$d",date),("$m",input.Minutes),("$n",note),("$a",actor),("$u",UtcNow()));
  var id=Last(c,t);Audit(c,t,actor,"SubmitDirectTime","WorkSubmission",id);t.Commit();return id;
 }
 internal IReadOnlyList<DirectTimeRow> ReadOwnDirectTimeCandidate(DateOnly start,DateOnly end)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireDirectLedgerCandidate(c,t);var employee=OwnEmployee(c,t);DateRange(start,end,366);
  using var q=Command(c,t,"SELECT submission_id,project_id,activity,work_date,minutes,review_state,classification FROM direct_work_common_ledger WHERE employee_id=$e AND target_kind='DirectActivity' AND work_date BETWEEN $s AND $d ORDER BY work_date DESC,submission_id DESC LIMIT 501",("$e",employee),("$s",PlanDate(start)),("$d",PlanDate(end)));
  using var r=q.ExecuteReader();var rows=new List<DirectTimeRow>();while(r.Read()){if(rows.Count==500)throw new ArgumentException("Narrow date range.");rows.Add(new(r.GetInt64(0),r.GetInt64(1),r.GetString(2),ReadPlanDate(r.GetString(3)),r.GetInt32(4),r.GetString(5),r.GetString(6)));}return rows.AsReadOnly();
 }
}
