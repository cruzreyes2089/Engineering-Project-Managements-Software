using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

// Internal synthetic schema-52 service; no installed or public UI entry point.
public sealed record DirectWorkChoice(long AccessId,long ProjectId,string ProjectNumber,long? ScopeChangeId,DateOnly From,DateOnly? Through)
{
 public string ProjectTitle{get;init;}="";
 public string Label=>ProjectNumber+" — "+ProjectTitle+(ScopeChangeId.HasValue?" (additional scope #"+ScopeChangeId.Value+")":"");
}
public sealed record DirectTimeInput(Guid OperationKey,long AccessId,string Activity,DateOnly Date,int Minutes,string Description);
public sealed record ProjectTimeAccess(long Id,long EmployeeId,string Employee,long? ScopeId,string Scope,DateOnly From,DateOnly? Through,string Status,string Reason,string? RevocationReason);
internal sealed record DirectTimeRow(long SubmissionId,long ProjectId,string Activity,DateOnly Date,int Minutes,string ReviewState);
internal sealed record DirectReviewRow(long SubmissionId,string ProjectNumber,string Employee,string Activity,DateOnly Date,int Minutes,string Description,string ReviewState,string? Classification);
public sealed partial class LocalPractice
{
 public bool SupportsDirectWork
 {
  get
  {
   using var c=Open();using var t=c.BeginTransaction(deferred:true);
   var schema=Convert.ToInt64(Scalar(c,t,"PRAGMA user_version"));
   if(schema==DirectExpenseMigrationCandidate.Version){if(productionFixtureLayout!=null&&!qualifiedSchema54)return false;RequireWeeklyDraftCandidate(c,t);return true;}
   if((productionFixtureLayout!=null&&!qualifiedSchema53)||schema is not (DirectWorkLedgerMigrationCandidate.Version or ProposalIntakeMigrationCandidate.Version))return false;
   RequireDirectLedgerCandidate(c,t);return true;
  }
 }
 void RequireDirectLedgerCandidate(SqliteConnection c,SqliteTransaction t)
 {
  if(Convert.ToInt64(Scalar(c,t,"PRAGMA user_version"))==DirectExpenseMigrationCandidate.Version){RequireWeeklyDraftCandidate(c,t);return;}
  if(productionFixtureLayout!=null&&!qualifiedSchema53)throw new UnauthorizedAccessException("Qualified direct work workspace required.");
  DirectWorkLedgerMigrationCandidate.Verify(c,t,qualifiedSchema53?ProductionWorkspaceIdentityCandidate.ApplicationId:0);
 }
 public long GrantDirectWorkCandidate(long project,long employee,long? scope,DateOnly from,DateOnly? through,string reason)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);RequireDirectLedgerCandidate(c,t);var actor=RequirePlan(c,t);
  if(from<DateOnly.FromDateTime(DateTime.Today)||(through.HasValue&&through.Value<from))throw new ArgumentException("Current or future access dates required.");
  var note=Validation.Text(reason,1000,"Project access reason",true);
  try{Exec(c,t,"INSERT INTO direct_work_access(project_id,employee_id,scope_change_id,valid_from,valid_until,reason,actor_id) VALUES($p,$e,$s,$f,$u,$n,$a)",("$p",project),("$e",employee),("$s",scope),("$f",PlanDate(from)),("$u",through.HasValue?PlanDate(through.Value):null),("$n",note),("$a",actor));}
  catch(SqliteException ex) when(ex.SqliteErrorCode==19){throw new ArgumentException("Project, employee, scope or access dates unavailable.",ex);}
  var id=Last(c,t);Audit(c,t,actor,"GrantDirectWork","DirectWorkAccess",id);t.Commit();return id;
 }
 public void RevokeDirectWorkCandidate(long access,string reason)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);RequireDirectLedgerCandidate(c,t);var actor=RequirePlan(c,t);
  var note=Validation.Text(reason,1000,"Revocation reason",true);
  try{Exec(c,t,"INSERT INTO direct_work_revocations(access_id,reason,actor_id) VALUES($i,$n,$a)",("$i",access),("$n",note),("$a",actor));}
  catch(SqliteException ex) when(ex.SqliteErrorCode==19){throw new ArgumentException("Access grant missing or already revoked.",ex);}
  Audit(c,t,actor,"RevokeDirectWork","DirectWorkAccess",access);t.Commit();
 }
 public IReadOnlyList<ProjectTimeAccess> ReadProjectTimeAccess(long project)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireDirectLedgerCandidate(c,t);RequirePlan(c,t);ProjectRow(c,t,project);
  using var q=Command(c,t,@"SELECT g.id,g.employee_id,trim(e.first_name||' '||e.last_name),g.scope_change_id,coalesce(s.title,'Base scope'),g.valid_from,g.valid_until,CASE WHEN r.access_id IS NOT NULL THEN 'Revoked' WHEN g.valid_until<date('now','localtime') THEN 'Expired' WHEN a.id IS NULL THEN 'On hold' WHEN g.valid_from>date('now','localtime') THEN 'Scheduled' ELSE 'Active' END,g.reason,r.reason FROM direct_work_access g JOIN employees e ON e.id=g.employee_id LEFT JOIN project_scope_changes s ON s.id=g.scope_change_id LEFT JOIN direct_work_revocations r ON r.access_id=g.id LEFT JOIN direct_work_access_current a ON a.id=g.id WHERE g.project_id=$p ORDER BY g.id DESC LIMIT 501",("$p",project));
  using var rows=q.ExecuteReader();var result=new List<ProjectTimeAccess>();while(rows.Read()){if(result.Count==500)throw new ArgumentException("Project access history exceeds review limit.");result.Add(new(rows.GetInt64(0),rows.GetInt64(1),rows.GetString(2),ReadOptionalId(rows,3),rows.GetString(4),ReadPlanDate(rows.GetString(5)),rows.IsDBNull(6)?null:ReadPlanDate(rows.GetString(6)),rows.GetString(7),rows.GetString(8),ReadCategory(rows,9)));}return result.AsReadOnly();
 }
 public IReadOnlyList<EmployeeRecord> ReadEligibleDirectWorkEmployees(long project)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireDirectLedgerCandidate(c,t);RequirePlan(c,t);ProjectRow(c,t,project);
  var ids=new HashSet<long>();
  using(var q=Command(c,t,@"SELECT e.id FROM employees e JOIN users u ON u.id=e.user_id JOIN role_permissions rp ON rp.role_id=u.role_id WHERE e.active=1 AND u.active=1 AND u.force_password_change=0 AND rp.permission_code='Work.Own' AND rp.allowed=1"))
  using(var rows=q.ExecuteReader())while(rows.Read())ids.Add(rows.GetInt64(0));
  t.Commit();return ReadEmployees().Where(e=>ids.Contains(e.Id)).ToArray();
 }
 public IReadOnlyList<string> ReadOwnActivitySuggestions()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);_=OwnEmployee(c,t);
  if(productionFixtureLayout==null)return PlanningSuggestions.Activities;
  return LoadFolderPreferences(c,t).Activities??PlanningSuggestions.Activities;
 }
 public IReadOnlyList<DirectWorkChoice> ReadOwnDirectWorkChoicesCandidate(DateOnly date)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireDirectLedgerCandidate(c,t);var employee=OwnEmployee(c,t);
  if(date==DateOnly.MinValue||date>DateOnly.FromDateTime(DateTime.Today))throw new ArgumentException("Valid work date required.");
  using var q=Command(c,t,@"SELECT g.id,g.project_id,p.project_no,g.scope_change_id,g.valid_from,g.valid_until,s.title FROM direct_work_access_current g JOIN projects p ON p.id=g.project_id JOIN engagements e ON e.id=p.engagement_id JOIN proposals s ON s.id=e.proposal_id WHERE g.employee_id=$e AND $d BETWEEN g.valid_from AND coalesce(g.valid_until,'9999-12-31') AND date('now','localtime') BETWEEN g.valid_from AND coalesce(g.valid_until,'9999-12-31') ORDER BY p.project_no,g.id LIMIT 501",("$e",employee),("$d",PlanDate(date)));
  using var r=q.ExecuteReader();var rows=new List<DirectWorkChoice>();
  while(r.Read()){if(rows.Count==500)throw new ArgumentException("Too many accessible projects.");rows.Add(new(r.GetInt64(0),r.GetInt64(1),r.GetString(2),ReadOptionalId(r,3),ReadPlanDate(r.GetString(4)),r.IsDBNull(5)?null:ReadPlanDate(r.GetString(5))){ProjectTitle=r.GetString(6)});}
  return rows.AsReadOnly();
 }
 public long SubmitDirectTimeCandidate(DirectTimeInput input)=>SubmitDirectTimeCandidateCore(input,null);
 public long ReplaceDirectTimeCandidate(long original,DirectTimeInput input)
 {
  if(original<=0)throw new ArgumentException("Select original direct work.");
  return SubmitDirectTimeCandidateCore(input,original);
 }
 long SubmitDirectTimeCandidateCore(DirectTimeInput input,long? original)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);RequireDirectLedgerCandidate(c,t);var employee=OwnEmployee(c,t);var actor=Require(c,t,"Work.Own");
  var result=SubmitDirectTimeCandidateCore(c,t,employee,actor,input,original);t.Commit();return result;
 }
 private long SubmitDirectTimeCandidateCore(SqliteConnection c,SqliteTransaction t,long employee,long actor,DirectTimeInput input,long? original)
 {
  if(input.OperationKey==Guid.Empty||input.Date==DateOnly.MinValue||input.Date>DateOnly.FromDateTime(DateTime.Today)||input.Minutes is <1 or >1440)throw new ArgumentException("Valid work date, operation and duration required.");
  var activity=Validation.Text(input.Activity,200,"Activity",true);var note=Validation.Text(input.Description,1000,"Work description",true);
  var key=input.OperationKey.ToString("D");var date=PlanDate(input.Date);
  using(var q=Command(c,t,@"SELECT s.id,s.employee_id,s.submitted_by,s.kind,s.work_date,s.minutes,s.description,d.access_id,d.activity,s.replaces_submission_id FROM work_submissions s LEFT JOIN direct_work_activities d ON d.id=s.direct_activity_id WHERE s.operation_key=$k",("$k",key)))
  using(var row=q.ExecuteReader())
  {
   if(row.Read())
   {
    if(row.IsDBNull(7)||row.GetInt64(1)!=employee||row.GetInt64(2)!=actor||row.GetString(3)!="Time"||row.GetString(4)!=date||row.GetInt32(5)!=input.Minutes||row.GetString(6)!=note||row.GetInt64(7)!=input.AccessId||!string.Equals(row.GetString(8),activity,StringComparison.OrdinalIgnoreCase)||ReadOptionalId(row,9)!=original)throw new ArgumentException("Operation conflict.");
    return row.GetInt64(0);
   }
  }
  if(Scalar(c,t,"SELECT id FROM overhead_time WHERE operation_key=$k",("$k",key))!=null)throw new ArgumentException("Operation conflict.");
  if(Convert.ToInt64(Scalar(c,t,@"SELECT count(*) FROM direct_work_access_current g WHERE g.id=$i AND g.employee_id=$e AND $d BETWEEN g.valid_from AND coalesce(g.valid_until,'9999-12-31') AND date('now','localtime') BETWEEN g.valid_from AND coalesce(g.valid_until,'9999-12-31')",("$i",input.AccessId),("$e",employee),("$d",date)))!=1)
   throw new ArgumentException("Select a currently authorized project and scope.");
  if(original.HasValue&&Convert.ToInt64(Scalar(c,t,@"SELECT count(*) FROM work_submissions s JOIN direct_work_activities d ON d.id=s.direct_activity_id JOIN work_reviews r ON r.submission_id=s.id WHERE s.id=$o AND s.employee_id=$e AND s.submitted_by=$a AND s.kind='Time' AND s.work_date=$d AND d.access_id=$i AND d.activity=$n COLLATE NOCASE AND (r.decision='Rejected' OR EXISTS(SELECT 1 FROM work_invalidations z WHERE z.submission_id=s.id)) AND (r.decision='Approved' OR NOT EXISTS(SELECT 1 FROM work_billing_classifications b WHERE b.submission_id=s.id)) AND NOT EXISTS(SELECT 1 FROM work_submissions x WHERE x.replaces_submission_id=s.id) AND (NOT EXISTS(SELECT 1 FROM invoice_draft_lines l WHERE l.source_id=s.id) OR EXISTS(SELECT 1 FROM work_invalidations z WHERE z.submission_id=s.id AND z.allocation_review_hash IS NOT NULL))",("$o",original),("$e",employee),("$a",actor),("$d",date),("$i",input.AccessId),("$n",activity)))!=1)throw new ArgumentException("Own rejected or invalidated direct work, original activity and date, and no prior replacement required.");
  var existing=Convert.ToInt64(Scalar(c,t,"SELECT coalesce((SELECT minutes FROM combined_daily_time WHERE employee_id=$e AND work_date=$d),0)",("$e",employee),("$d",date)));
  if(existing+input.Minutes>1440)throw new ArgumentException("Daily time exceeds 24 hours.");
  var target=Scalar(c,t,"SELECT id FROM direct_work_activities WHERE access_id=$i AND activity=$n COLLATE NOCASE",("$i",input.AccessId),("$n",activity));
  if(target==null){Exec(c,t,"INSERT INTO direct_work_activities(access_id,activity,actor_id) VALUES($i,$n,$a)",("$i",input.AccessId),("$n",activity),("$a",actor));target=Last(c,t);}
  Exec(c,t,@"INSERT INTO work_submissions(operation_key,employee_id,direct_activity_id,kind,work_date,minutes,description,submitted_by,submitted_utc,replaces_submission_id) VALUES($k,$e,$i,'Time',$d,$m,$n,$a,$u,$o)",("$k",key),("$e",employee),("$i",target),("$d",date),("$m",input.Minutes),("$n",note),("$a",actor),("$u",UtcNow()),("$o",original));
  var id=Last(c,t);Audit(c,t,actor,original.HasValue?"ReplaceDirectTime":"SubmitDirectTime","WorkSubmission",id);return id;
 }
 // Review and billing projections deliberately remain separately permissioned.
 internal IReadOnlyList<DirectReviewRow> ReadDirectReviewCandidate(DateOnly start,DateOnly end,bool pendingOnly=true)
  =>ReadDirectReviewerRows(start,end,pendingOnly,false);
 internal IReadOnlyList<DirectReviewRow> ReadDirectBillingCandidate(DateOnly start,DateOnly end,bool pendingOnly=true)
  =>ReadDirectReviewerRows(start,end,pendingOnly,true);
 IReadOnlyList<DirectReviewRow> ReadDirectReviewerRows(DateOnly start,DateOnly end,bool pendingOnly,bool billing)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireDirectLedgerCandidate(c,t);RequireWorkReview(c,t,billing?"Billing.Classify":"Work.Review");DateRange(start,end,366);
  var classification=billing?"s.classification":"NULL";
  var filter=billing?" AND s.review_state='Approved' AND ($pending=0 OR s.classification='Unclassified')":" AND ($pending=0 OR s.review_state='Submitted')";
  using var q=Command(c,t,"SELECT s.submission_id,p.project_no,trim(e.first_name||' '||e.last_name),s.activity,s.work_date,s.minutes,s.description,s.review_state,"+classification+" FROM direct_work_common_ledger s JOIN projects p ON p.id=s.project_id JOIN employees e ON e.id=s.employee_id WHERE s.target_kind='DirectActivity' AND s.kind='Time' AND s.work_date BETWEEN $s AND $d"+filter+" ORDER BY s.work_date,s.submission_id LIMIT 501",("$s",PlanDate(start)),("$d",PlanDate(end)),("$pending",pendingOnly?1:0));
  using var r=q.ExecuteReader();var rows=new List<DirectReviewRow>();while(r.Read()){if(rows.Count==500)throw new ArgumentException("Narrow date range.");rows.Add(new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),ReadPlanDate(r.GetString(4)),r.GetInt32(5),r.GetString(6),r.GetString(7),ReadCategory(r,8)));}return rows.AsReadOnly();
 }
 internal IReadOnlyList<DirectTimeRow> ReadOwnDirectTimeCandidate(DateOnly start,DateOnly end)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireDirectLedgerCandidate(c,t);var employee=OwnEmployee(c,t);DateRange(start,end,366);
  using var q=Command(c,t,"SELECT submission_id,project_id,activity,work_date,minutes,review_state FROM direct_work_common_ledger WHERE employee_id=$e AND target_kind='DirectActivity' AND kind='Time' AND work_date BETWEEN $s AND $d ORDER BY work_date DESC,submission_id DESC LIMIT 501",("$e",employee),("$s",PlanDate(start)),("$d",PlanDate(end)));
  using var r=q.ExecuteReader();var rows=new List<DirectTimeRow>();while(r.Read()){if(rows.Count==500)throw new ArgumentException("Narrow date range.");rows.Add(new(r.GetInt64(0),r.GetInt64(1),r.GetString(2),ReadPlanDate(r.GetString(3)),r.GetInt32(4),r.GetString(5)));}return rows.AsReadOnly();
 }
}
