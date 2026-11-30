using Microsoft.Data.Sqlite;
using PracticeManager.Core;
using PracticeManager.Persistence;
internal static class DirectWorkTargetCandidateTests
{
 public static void Run(string path,string standardPath,string pw,Action<bool,string> check)
 {
  var admin=new LocalPractice(path);admin.Bootstrap("Synthetic direct work firm","admin",pw,"CL");check(admin.Login("admin",pw),"direct work candidate fixture login");
  var role=admin.ReadStaffRoles().Single(x=>x.Name=="Engineer");admin.SetStaffGrant(role.Id,"Work.Own",true,false);
  var user=admin.CreateStaffAccount("direct-worker",role.Id,"Synthetic-direct-temp-0001");
  var employee=admin.CreateEmployee(new("Synthetic","Worker","","",true),user);
  var other=admin.CreateEmployee(new("Unlinked","Employee","","",true));
  var worker=new LocalPractice(path);
  check(worker.ChangeRequiredPassword("direct-worker","Synthetic-direct-temp-0001","Synthetic-direct-password-0001")&&worker.Login("direct-worker","Synthetic-direct-password-0001"),"direct work fixture employee authenticated");
  var client=admin.SaveClient(new Client(0,"","Business / Company","Synthetic Client","","","","","","","","","","","Active"));
  long Project(string name,bool start)
  {
   var proposal=admin.CreateProposal(new(client,name,"Site","Scope",100m));var hash=ConflictReviewTests.Issue(admin,proposal,1);
   var project=admin.RecordProposalDecision(proposal,hash,true,"Synthetic").ProjectId!.Value;
   if(start){var a=admin.RecordSignedAgreement(project,hash,"test.pdf","%PDF-1.7\nSynthetic\n%%EOF"u8.ToArray(),"Reviewed",true);ConflictReviewTests.Clear(admin,project);check(admin.AuthorizeProjectStart(project,hash,a.Id,a.PdfHash,true,"Synthetic")=="Active","direct work fixture active authorization");}
   return project;
  }
  var active=Project("Active",true);var pending=Project("Pending",false);
  var scope=admin.ProposeScopeChange(active,"Additional scope","Synthetic");
  var authorized=admin.ProposeScopeChange(active,"Authorized additional scope","Synthetic");
  check(admin.DecideScopeChange(active,authorized,true,"Synthetic signed authorization",true)=="Authorized","direct work scope fixture authorized");
  var day=DateOnly.FromDateTime(DateTime.Today);var phase=admin.CreateProjectPhase(active,"Design",day,day.AddDays(2));
  var task=admin.CreateProjectTask(active,new ProjectTaskPlan(phase,employee,"Legacy structural task",day,day.AddDays(2),120));
  worker.AdvanceMyTask(task,1,"InProgress");
  var submission=worker.SubmitWork(new WorkSubmissionInput(Guid.NewGuid(),task,day,"Time",60,null,null,"Synthetic actual time"));
  check(admin.ReviewWork(submission,true,"Synthetic approved legacy fact")=="Approved"&&admin.ClassifyWork(submission,true,"Synthetic billing classification")=="Billable","legacy approval and classification exist before common ledger migration");
  worker.Logout();admin.Logout();
  using(var db=new SqliteConnection($"Data Source={path};Foreign Keys=True;Pooling=False"))
  {
   db.Open();
   using var tx=db.BeginTransaction(deferred:false);
   long Count(string sql){using var q=db.CreateCommand();q.Transaction=tx;q.CommandText=sql;return Convert.ToInt64(q.ExecuteScalar());}
   void Exec(string sql){using var q=db.CreateCommand();q.Transaction=tx;q.CommandText=sql;q.ExecuteNonQuery();}
   void Refuse(string sql,string label){try{Exec(sql);throw new Exception("FAIL: "+label);}catch(SqliteException){check(true,label);}}
   _=DirectWorkTargetMigrationCandidate.Apply(db,tx);
   check(Count("PRAGMA user_version")==51&&Count($"SELECT count(*) FROM direct_work_legacy_submission_projection WHERE submission_id={submission} AND target_kind='Task' AND target_id={task} AND project_id={active} AND minutes=60")==1,"legacy work identity and minutes preserved by direct target projection");
   check(Count("SELECT count(*) FROM direct_work_access")==0,"migration never grants access implicitly");
   var actor=Count("SELECT id FROM users WHERE username='admin'");
   string Grant(long project,long emp,long? change,long by,string from="date('now','localtime')")=>$"INSERT INTO direct_work_access(project_id,employee_id,scope_change_id,valid_from,reason,actor_id) VALUES({project},{emp},{change?.ToString()??"NULL"},{from},'Synthetic grant',{by})";
   Refuse(Grant(pending,employee,null,actor),"pending project cannot receive direct work access");
   Refuse(Grant(active,other,null,actor),"unlinked employee cannot receive direct work access");
   Refuse(Grant(active,employee,scope,actor),"unapproved additional scope cannot receive direct work access");
   Refuse(Grant(active,employee,null,user),"ordinary employee cannot grant own direct work access");
   Refuse(Grant(active,employee,null,actor,"date('now','localtime','-1 day')"),"direct work access cannot be backdated");
   Exec(Grant(active,employee,null,actor));
   var grant=Count("SELECT id FROM direct_work_access");
   Refuse(Grant(active,employee,null,actor),"overlapping direct access refused");
   Exec(Grant(active,employee,authorized,actor));
   Refuse($"INSERT INTO direct_work_activities(access_id,activity,actor_id) VALUES({grant},'Structural design',{actor})","another account cannot create employee direct activity");
   Exec($"INSERT INTO direct_work_activities(access_id,activity,actor_id) VALUES({grant},'Structural design',{user})");
   check(Count($"SELECT count(*) FROM direct_work_target_projection WHERE target_kind='DirectActivity' AND project_id={active} AND employee_id={employee} AND activity='Structural design'")==1,"direct activity is distinct from task lifecycle");
   check(Count("SELECT count(*) FROM project_tasks")==1&&Count("SELECT count(*) FROM work_submissions")==1,"direct access and activity do not fabricate tasks or actual time");
   Refuse($"UPDATE direct_work_access SET reason='Changed' WHERE id={grant}","direct access history immutable");
   Refuse($"INSERT INTO direct_work_revocations(access_id,reason,actor_id) VALUES({grant},'Unauthorized',{user})","ordinary employee cannot revoke authorization");
   Exec($"INSERT INTO direct_work_revocations(access_id,reason,actor_id) VALUES({grant},'Synthetic revoke',{actor})");
   check(Count($"SELECT count(*) FROM direct_work_access_current WHERE id={grant}")==0,"revoked access no longer current");
   Refuse($"INSERT INTO direct_work_activities(access_id,activity,actor_id) VALUES({grant},'New activity',{user})","revoked access cannot create activity");
   DirectWorkTargetMigrationCandidate.Verify(db,tx);tx.Commit();
  }
  try{_=new LocalPractice(path);throw new Exception("FAIL: ordinary startup must reject unqualified direct work schema");}catch(InvalidOperationException){check(true,"ordinary startup rejects isolated direct work schema");}
  using(var db=new SqliteConnection($"Data Source={path};Foreign Keys=True;Pooling=False"))
  {
   db.Open();DirectWorkLedgerMigrationCandidate.Apply(db);
   using var tx=db.BeginTransaction(deferred:true);
   long Count(string sql){using var q=db.CreateCommand();q.Transaction=tx;q.CommandText=sql;return Convert.ToInt64(q.ExecuteScalar());}
   check(Count("PRAGMA user_version")==52&&Count("PRAGMA foreign_keys")==1,"common ledger rebuild restores foreign key enforcement");
   check(Count($"SELECT count(*) FROM direct_work_common_ledger WHERE submission_id={submission} AND target_kind='Task' AND review_state='Approved' AND classification='Billable' AND minutes=60")==1,"common ledger preserves old submission, approval and classification");
  }
  // Existing fixture service objects only; no ordinary opener for schema 52.
  check(admin.Login("admin",pw)&&worker.Login("direct-worker","Synthetic-direct-password-0001"),"existing synthetic sessions authenticate for direct ledger rehearsal");
  void Invalid(Action action,string label){try{action();}catch(ArgumentException){check(true,label);return;}throw new Exception("FAIL: "+label);}
  void Denied(Action action,string label){try{action();}catch(UnauthorizedAccessException){check(true,label);return;}throw new Exception("FAIL: "+label);}
  Denied(()=>worker.GrantDirectWorkCandidate(active,employee,null,day,null,"Synthetic"),"employee cannot grant direct project access");
  Invalid(()=>admin.GrantDirectWorkCandidate(pending,employee,null,day,null,"Synthetic"),"service denies pending project access");
  Invalid(()=>admin.GrantDirectWorkCandidate(active,employee,scope,day,null,"Synthetic"),"service denies unapproved scope");
  var baseAccess=admin.GrantDirectWorkCandidate(active,employee,null,day,null,"Synthetic base scope");
  check(worker.ReadOwnDirectWorkChoicesCandidate(day).Count==2&&worker.ReadOwnDirectWorkChoicesCandidate(day.AddDays(-1)).Count==0,"own choices include authorized base and additional scope without task assignment");
  var input=new DirectTimeInput(Guid.NewGuid(),baseAccess,"Engineering calculations",day,90,"Synthetic calculations");
  var direct=worker.SubmitDirectTimeCandidate(input);
  check(direct!=submission&&worker.SubmitDirectTimeCandidate(input)==direct,"direct time uses common submission ID and exact retry is idempotent");
  Invalid(()=>worker.SubmitDirectTimeCandidate(input with{Minutes=91}),"changed direct replay is refused");
  Invalid(()=>worker.SubmitDirectTimeCandidate(input with{OperationKey=Guid.NewGuid(),Minutes=1291}),"combined legacy and direct time cannot exceed 24 hours");
  Invalid(()=>worker.SubmitDirectTimeCandidate(input with{OperationKey=Guid.NewGuid(),Date=day.AddDays(-1)}),"direct actual time before grant refused");
  Denied(()=>worker.ReadDirectReviewCandidate(day,day),"ordinary employee cannot read direct reviewer register");
  Denied(()=>worker.ReadDirectBillingCandidate(day,day),"ordinary employee cannot read direct billing classifications");
  check(admin.ReadDirectReviewCandidate(day,day).Single().SubmissionId==direct&&admin.ReadDirectBillingCandidate(day,day).Count==0,"direct pending work appears for review only");
  Denied(()=>worker.ReviewWork(direct,true,"Unauthorized"),"ordinary employee cannot approve direct time");
  check(admin.ReviewWork(direct,true,"Synthetic independent approval")=="Approved"&&admin.ClassifyWork(direct,false,"Synthetic nonbillable")=="Nonbillable","existing independent approval and billing decisions use direct submission ID");
  check(worker.ReadOwnDirectTimeCandidate(day,day).Single().ReviewState=="Approved"&&admin.ReadDirectBillingCandidate(day,day,false).Single().Classification=="Nonbillable","direct work projection reads shared review and separately authorized classification");
  check(admin.ReadDirectReviewCandidate(day,day,false).Single().Classification==null&&admin.ReadDirectReviewCandidate(day,day).Count==0,"review projection does not expose billing or retain completed items in pending queue");
  admin.RevokeDirectWorkCandidate(baseAccess,"Synthetic revoke");
  Invalid(()=>worker.SubmitDirectTimeCandidate(input with{OperationKey=Guid.NewGuid()}),"revoked grant cannot submit new time");
  check(worker.SubmitDirectTimeCandidate(input)==direct,"revocation preserves exact original operation readback");
  using(var db=new SqliteConnection($"Data Source={path};Foreign Keys=True;Pooling=False"))
  {
   db.Open();using var tx=db.BeginTransaction(deferred:true);DirectWorkLedgerMigrationCandidate.Verify(db,tx);
   using var q=db.CreateCommand();q.Transaction=tx;q.CommandText="SELECT count(*) FROM project_tasks";check(Convert.ToInt64(q.ExecuteScalar())==1,"direct submission never creates artificial scheduled tasks");
   q.CommandText=$"SELECT minutes FROM combined_daily_time WHERE employee_id={employee} AND work_date='{day:yyyy-MM-dd}'";check(Convert.ToInt64(q.ExecuteScalar())==150,"combined daily total includes direct and planned time exactly once");
  }
  // Use existing financial APIs, not a parallel invoice ledger.
  var newAccess=admin.GrantDirectWorkCandidate(active,employee,null,day,null,"Synthetic regrant");
  var billable=worker.SubmitDirectTimeCandidate(new(Guid.NewGuid(),newAccess,"Design",day,30,"Synthetic hourly design"));
  var additionalAccess=worker.ReadOwnDirectWorkChoicesCandidate(day).Single(x=>x.ScopeChangeId==authorized).AccessId;
  var extra=worker.SubmitDirectTimeCandidate(new(Guid.NewGuid(),additionalAccess,"Additional design",day,15,"Synthetic extra scope"));
  admin.RecordEmployeeRate(new(employee,day.AddDays(-1),180m,36m));
  admin.RecordBillingPolicy(new(active,"Hourly",0m,500m,true,"Synthetic hourly contract"));
  check(admin.ReadInvoiceCandidates(active,day).Single().SourceId==submission,"unreviewed direct work and nonbillable direct work excluded from invoices");
  check(admin.ReadProjectCloseoutReview(active).PendingTimeSubmissions==2,"closeout review includes pending direct facts");
  foreach(var id in new[]{billable,extra})
   check(admin.ReviewWork(id,true,"Synthetic reviewed direct fact")=="Approved"&&admin.ClassifyWork(id,true,"Synthetic billable")=="Billable","direct approved billing classification");
  var eligible=admin.ReadInvoiceCandidates(active,day);
  check(eligible.Single(x=>x.SourceId==billable).Amount==90m&&eligible.Single(x=>x.SourceId==extra).Status=="Additional scope terms required","direct hourly rate and additional scope controls match existing contract rules");
  Denied(()=>worker.ReadInvoiceCandidates(active,day),"employee cannot read direct billing rates");
  Denied(()=>worker.ReadProjectFinancialReport(active,day,day),"employee cannot read financial report");
  var operations=admin.ReadProjectOperations(active,day,day);
  var finance=admin.ReadProjectFinancialReport(active,day,day);
  var times=admin.ReadEmployeeTimeReport(new(employee,active,day,day,"All"));
  check(operations.ApprovedMinutes==195&&operations.SubmittedMinutes==195&&operations.StartedTasks==1,"operations include direct actuals without inflating task counts");
  check(finance.ApprovedMinutes==195&&finance.BillableMinutes==105&&finance.NonbillableMinutes==90&&finance.EstimatedLaborCost==117m,"financial report includes both time targets exactly once");
  check(times.ApprovedMinutes==195&&times.Rows.Count==4&&times.Rows.Any(x=>x.SubmissionId==billable&&x.TaskOrCategory=="Design"),"employee operational report includes direct activity labels");
  var draftInput=new InvoiceDraftInput(Guid.NewGuid(),active,day,day.AddDays(30),Array.Empty<FixedFeeInput>(),new[]{submission,billable});
  Invalid(()=>admin.CreateInvoiceDraft(draftInput with{OperationKey=Guid.NewGuid(),Sources=new[]{extra}}),"additional scope cannot enter base invoice without terms");
  Invalid(()=>admin.CreateInvoiceDraft(draftInput with{OperationKey=Guid.NewGuid(),Sources=new[]{direct}}),"nonbillable direct work cannot be allocated");
  var draft=admin.CreateInvoiceDraft(draftInput);
  var detail=admin.ReadInvoiceDraft(active,draft);
  check(detail.Summary.Total==270m&&detail.Lines.Count==2&&detail.Lines.Any(x=>x.SourceId==billable)&&admin.CreateInvoiceDraft(draftInput)==draft,"shared invoice draft preserves source IDs, exact pricing and retry");
  Invalid(()=>admin.CreateInvoiceDraft(draftInput with{OperationKey=Guid.NewGuid()}),"direct and planned sources cannot be billed twice");
  check(admin.DecideInvoiceDraft(active,draft,detail.Summary.PayloadHash,false,"Synthetic unsent cancellation")=="Cancelled"&&admin.ReadInvoiceCandidates(active,day).Any(x=>x.SourceId==billable&&x.Status=="Eligible"),"unsent cancellation releases direct allocation under existing rules");
  var erroneous=worker.SubmitDirectTimeCandidate(new(Guid.NewGuid(),newAccess,"Correction test",day,20,"Synthetic erroneous time"));
  check(admin.ReviewWork(erroneous,true,"Synthetic review")=="Approved","direct invalidation fixture approved");
  Denied(()=>worker.InvalidateApprovedWork(erroneous,"Unauthorized",true),"employee cannot invalidate approved direct time");
  Invalid(()=>admin.InvalidateApprovedWork(billable,"Allocated fact",true),"cancelled invoice allocation still requires reconciliation evidence");
  var invalidation=admin.InvalidateApprovedWork(erroneous,"Synthetic duplicate correction",true);
  check(invalidation.SubmissionId==erroneous&&admin.ReadWorkInvalidation(erroneous)!=null,"direct invalidation preserves independent audit evidence");
  var correct=new DirectTimeInput(Guid.NewGuid(),newAccess,"Correction test",day,10,"Synthetic corrected time");
  Invalid(()=>worker.ReplaceDirectTimeCandidate(erroneous,correct with{Activity="Different activity"}),"direct replacement cannot change activity");
  var replacement=worker.ReplaceDirectTimeCandidate(erroneous,correct);
  check(worker.ReplaceDirectTimeCandidate(erroneous,correct)==replacement&&worker.ReadMyWorkReplacement(erroneous)?.ReplacementId==replacement,"direct replacement preserves original identity and exact retry");
  Invalid(()=>worker.ReplaceDirectTimeCandidate(erroneous,correct with{OperationKey=Guid.NewGuid()}),"second direct replacement rejected");
  var rejected=worker.SubmitDirectTimeCandidate(new(Guid.NewGuid(),newAccess,"Rejected time",day,12,"Synthetic rejected entry"));
  check(admin.ReviewWork(rejected,false,"Synthetic correction required")=="Rejected","direct rejected time retained");
  var corrected=worker.ReplaceDirectTimeCandidate(rejected,new(Guid.NewGuid(),newAccess,"Rejected time",day,8,"Synthetic replacement"));
  check(worker.ReadMyWorkReplacement(rejected)?.ReplacementId==corrected,"rejected direct time can be replaced once");
  var correctedReport=admin.ReadProjectOperations(active,day,day);
  check(correctedReport.ApprovedMinutes==195&&correctedReport.InvalidatedMinutes==20&&correctedReport.RejectedMinutes==12&&correctedReport.PendingMinutes==18,"correction reports preserve history without counting replaced time as approved");
  var effort=admin.ReadProjectEffort(active);
  check(effort.Tasks.Count==1&&effort.DirectActivities.Count==5&&effort.DirectApprovedMinutes==135&&effort.CurrentApprovedMinutes==195&&effort.CurrentPendingMinutes==18&&effort.RejectedMinutes==12&&effort.InvalidatedMinutes==20,"effort separates actual direct activity without artificial task estimates");
  var estimates=new[]{new TaskRemainingInput(task,30)};
  check(ProjectEffort.Forecast(effort,estimates).MissingDirectEstimate&&ProjectEffort.Forecast(effort,estimates).TotalProjectForecastMinutes==null,"mixed forecast cannot silently assume zero direct work remaining");
  var forecast=ProjectEffort.Forecast(effort,estimates,60);
  check(forecast.TotalProjectForecastMinutes==303&&forecast.CurrentForecastVarianceMinutes==null,"mixed forecast totals include explicit remaining direct hours without misleading task-only variance");
  var changed=worker.SubmitDirectTimeCandidate(new(Guid.NewGuid(),newAccess,"Correction test",day,1,"Synthetic changed effort"));
  check(admin.ReadProjectEffort(active).SourceEvidenceHash!=effort.SourceEvidenceHash,"direct work changes exact effort snapshot evidence");
  check(admin.ReviewWork(changed,false,"Synthetic rejected forecast evidence")=="Rejected","extra evidence reviewed before close");
  worker.AdvanceMyTask(task,2,"Completed");
  admin.DecideScopeChange(active,scope,false,"Synthetic declined",false);
  foreach(var item in admin.ReadProjectSetup(active).Items.Where(x=>!x.Complete))
   admin.RecordProjectSetupItem(active,item.Item,true,"Synthetic reviewed setup",item.Complete,item.Note);
  check(admin.ReadProjectCloseoutReview(active).PendingTimeSubmissions==2&&!admin.ReadProjectCloseoutReview(active).CanRequestClose,"pending direct replacements block otherwise completed closeout");
  Invalid(()=>admin.RecordProjectLifecycle(active,null,true,"Synthetic premature close",true),"pending direct work prevents project close");
  using(var db=new SqliteConnection($"Data Source={path};Foreign Keys=True;Pooling=False"))
  {
   db.Open();using var q=db.CreateCommand();q.CommandText=$"INSERT INTO project_lifecycle_events(project_id,state,note,actor_id,recorded_utc) VALUES({active},'OperationalClosed','Synthetic guard',(SELECT id FROM users WHERE username='admin'),strftime('%Y-%m-%dT%H:%M:%fZ','now'))";
   try{q.ExecuteNonQuery();throw new Exception("FAIL: SQL direct pending closure guard");}catch(SqliteException ex) when(ex.SqliteErrorCode==19){check(true,"database independently refuses close with pending direct work");}
  }
  foreach(var id in new[]{replacement,corrected})check(admin.ReviewWork(id,true,"Synthetic correction reviewed")=="Approved","direct correction reviewed before close");
  check(admin.ReadProjectCloseoutReview(active).CanRequestClose,"reviewed direct time no longer blocks otherwise complete project");
  var closed=admin.RecordProjectLifecycle(active,null,true,"Synthetic completed project",true);
  check(closed.State=="OperationalClosed"&&worker.ReadOwnDirectWorkChoicesCandidate(day).Count==0,"completed project closes and disappears from direct work choices");
  Invalid(()=>worker.SubmitDirectTimeCandidate(correct with{OperationKey=Guid.NewGuid()}),"closed project refuses new ordinary direct work");
  var reopened=admin.RecordProjectLifecycle(active,closed.Id,false,"Synthetic authorized reopen",true);
  check(reopened.State=="Active"&&worker.ReadOwnDirectWorkChoicesCandidate(day).Any(x=>x.AccessId==newAccess),"authorized reopen restores current direct work eligibility");
  var ownMixed=worker.ReadMySubmissions(day,day);
  check(ownMixed.Any(x=>x.Id==submission&&!x.IsDirectActivity&&x.TaskId==task)&&ownMixed.Any(x=>x.Id==billable&&x.IsDirectActivity&&x.DirectAccessId==newAccess&&x.TaskId==0),"employee time register includes distinct direct and planned targets");
  check(admin.ReadWorkReview(day,day,false).Any(x=>x.Id==billable&&x.Task=="Design")&&admin.ReadBillingWork(day,day,false).Any(x=>x.Id==billable&&x.Classification=="Billable"),"existing review and billing registers include direct facts");
  Denied(()=>worker.ReadBillingWork(day,day,false),"employee cannot access unified billing register");
  check(admin.ReadProjectTimeAccess(active).Any(x=>x.Id==newAccess&&x.Status=="Active")&&admin.ReadProjectTimeAccess(active).Any(x=>x.Status=="Revoked"),"planner access register retains active and revoked grants");
  check(admin.ReadEligibleDirectWorkEmployees(active).Any(x=>x.Id==employee)&&!admin.ReadEligibleDirectWorkEmployees(active).Any(x=>x.Id==other),"eligible employee list excludes unlinked employees");
  Denied(()=>worker.ReadProjectTimeAccess(active),"employee cannot read planner access register");
  Denied(()=>worker.ReadEligibleDirectWorkEmployees(active),"employee cannot enumerate access grant candidates");
  var beforeCombined=admin.ReadProjectOperations(active,day,day);
  worker.Logout();admin.Logout();
  using(var db=new SqliteConnection($"Data Source={path};Foreign Keys=True;Pooling=False"))
  {db.Open();ProposalIntakeMigrationCandidate.Apply(db);}
  check(admin.Login("admin",pw)&&worker.Login("direct-worker","Synthetic-direct-password-0001")&&admin.SupportsProposalIntake&&worker.SupportsDirectWork,"combined schema retains both candidate capabilities");
  var afterCombined=admin.ReadProjectOperations(active,day,day);
  check(afterCombined.ApprovedMinutes==beforeCombined.ApprovedMinutes&&afterCombined.RejectedMinutes==beforeCombined.RejectedMinutes&&worker.ReadMySubmissions(day,day).SequenceEqual(ownMixed),"combined proposal migration preserves unified work registers");
  var newDirect=worker.SubmitDirectTimeCandidate(new(Guid.NewGuid(),newAccess,"Post-migration design",day,5,"Synthetic combined-schema time"));
  check(admin.ReadWorkReview(day,day).Any(x=>x.Id==newDirect)&&admin.ReviewWork(newDirect,true,"Synthetic combined review")=="Approved","combined schema supports new direct submission and standard review");
  check(admin.ReadProjectEffort(active).DirectApprovedMinutes==158&&admin.ReadProjectOperations(active,day,day).ApprovedMinutes==218,"combined direct activity counts remain correct after new work");
  var completedTask=admin.ReadProjectTasks(active).Single(x=>x.Id==task);
  Invalid(()=>admin.ReopenCompletedTask(active,task,completedTask.Revision,"Synthetic followup",false),"completed task reopening requires explicit confirmation");
  Denied(()=>worker.ReopenCompletedTask(active,task,completedTask.Revision,"Unauthorized",true),"ordinary employee cannot reopen completed task");
  admin.ReopenCompletedTask(active,task,completedTask.Revision,"Synthetic followup",true);
  var reopenedTask=admin.ReadProjectTasks(active).Single(x=>x.Id==task);
  check(reopenedTask.State=="InProgress"&&reopenedTask.Revision==completedTask.Revision+1&&reopenedTask.EstimateMinutes==completedTask.EstimateMinutes&&admin.ReadTaskReopenHistory(active,task).Single().Reason=="Synthetic followup","planner reopening preserves plan and records exact completed revision");
  Invalid(()=>admin.ReopenCompletedTask(active,task,completedTask.Revision,"Stale",true),"stale completed revision cannot reopen again");
  worker.AdvanceMyTask(task,reopenedTask.Revision,"Completed");
  check(admin.ReadProjectOperations(active,day,day).ApprovedMinutes==218,"reopening and completion do not modify actual work");
  var scheduleMonday=TimesheetWeekSummary.MondayOf(day);
  check(worker.ReadMyScheduleAssignments().Count==0,"unconfigured employee schedule remains unknown");
  Denied(()=>worker.AssignEmployeeSchedule(employee,0,day,RecurringWorkSchedule.Standard(scheduleMonday)),"ordinary employee cannot assign own availability");
  Denied(()=>worker.ReadEmployeeScheduleAssignments(employee),"employee cannot access administrator schedule register");
  var scheduled=admin.AssignEmployeeSchedule(employee,0,day,RecurringWorkSchedule.FourTen(scheduleMonday));
  check(scheduled.Revision==1&&worker.ReadMyScheduleAssignments().Single().DailyMinutes.SequenceEqual(scheduled.DailyMinutes),"employee sees administrator assigned 4/10 schedule");
  Invalid(()=>admin.AssignEmployeeSchedule(employee,0,day.AddDays(7),RecurringWorkSchedule.Standard(scheduleMonday)),"stale schedule assignment revision rejected");
  Invalid(()=>admin.AssignEmployeeSchedule(employee,1,day.AddDays(-1),RecurringWorkSchedule.Standard(scheduleMonday)),"retroactive schedule assignment refused");
  var later=admin.AssignEmployeeSchedule(employee,1,day.AddDays(7),RecurringWorkSchedule.NineEighty(scheduleMonday.AddDays(7)));
  var storedSchedule=worker.ReadMyScheduleAssignments();
  check(later.Revision==2&&storedSchedule.Count==2&&storedSchedule[0].DailyMinutes.SequenceEqual(scheduled.DailyMinutes),"new assignment preserves prior schedule history");
  var absence=worker.PreviewMyLeaveDates(day.AddDays(7),day.AddDays(7));
  check(absence.TotalRequestedMinutes==later.ToSchedule().ScheduledMinutes(day.AddDays(7)),"leave preview uses effective employee assignment");
  check(worker.PreviewMyLeaveDates(day.AddDays(-1),day.AddDays(-1)).HasUnknownSchedule,"historical unassigned day remains unknown");
  var displayMonday=TimesheetWeekSummary.MondayOf(day);
  var week=worker.ReadMyTimesheetWeek(displayMonday);
  check(week.ApprovedMinutes==218&&week.ActualMinutes==218&&week.PendingMinutes==0,"authenticated own weekly snapshot reconciles planned and direct approved facts");
  var batchProject=new DirectTimeInput(Guid.NewGuid(),newAccess,"Weekly calculations",day,30,"Synthetic batch project time");
  var batchOffice=new OverheadTimeInput(Guid.NewGuid(),day,60,"Administration","Synthetic batch office time");
  var batch=new WeeklyTimeBatch(displayMonday,new[]{batchProject},new[]{batchOffice});
  Invalid(()=>worker.SubmitMyWeeklyTime(batch with{Office=new[]{batchOffice with{Minutes=1440}}}),"invalid final office row rolls back all earlier project rows");
  check(worker.ReadMyTimesheetWeek(displayMonday).ActualMinutes==218,"failed weekly batch leaves original time unchanged");
  Invalid(()=>worker.SubmitMyWeeklyTime(batch with{Office=new[]{batchOffice with{OperationKey=batchProject.OperationKey}}}),"weekly batch rejects duplicate cross-ledger operation keys");
  Invalid(()=>worker.SubmitMyWeeklyTime(batch with{Office=new[]{batchOffice with{Date=displayMonday.AddDays(-1)}}}),"weekly batch rejects out-of-week entry");
  var savedBatch=worker.SubmitMyWeeklyTime(batch);
  var retriedBatch=worker.SubmitMyWeeklyTime(batch);
  check(savedBatch.ProjectIds.SequenceEqual(retriedBatch.ProjectIds)&&savedBatch.OfficeIds.SequenceEqual(retriedBatch.OfficeIds),"exact weekly batch retry reuses committed facts");
  var batchWeek=worker.ReadMyTimesheetWeek(displayMonday);
  check(batchWeek.ActualMinutes==308&&batchWeek.ApprovedMinutes==218&&batchWeek.PendingMinutes==90,"weekly submission combines project and office minutes without changing prior approvals");
  Invalid(()=>worker.SubmitMyWeeklyTime(batch with{Office=new[]{batchOffice with{Minutes=61}}}),"changed weekly operation intent rejected");
  Denied(()=>worker.ReadWeeklyPendingTime(employee,displayMonday),"employee cannot read management weekly review");
  Denied(()=>worker.ReadWeeklyReviewEmployees(displayMonday),"employee cannot list manager review subjects");
  var pendingWeek=admin.ReadWeeklyPendingTime(employee,displayMonday);
  check(admin.ReadWeeklyReviewEmployees(displayMonday).Any(x=>x.Id==employee)&&pendingWeek.Rows.Count==2&&pendingWeek.TotalMinutes==90,"weekly manager view combines pending project and office time");
  var addedOffice=worker.SubmitOverheadTime(new(Guid.NewGuid(),day,1,"Administration","Synthetic late entry"));
  Invalid(()=>admin.ReviewWeeklyPendingTime(pendingWeek,true,"Synthetic stale review"),"late employee entry invalidates displayed weekly review");
  var refreshedWeek=admin.ReadWeeklyPendingTime(employee,displayMonday);
  check(refreshedWeek.Rows.Count==3&&refreshedWeek.TotalMinutes==91&&refreshedWeek.Rows.Any(x=>x.Office&&x.Id==addedOffice),"stale review leaves all entries pending");
  check(admin.ReviewWeeklyPendingTime(refreshedWeek,true,"Synthetic weekly approval")==3,"manager approves entire refreshed pending set atomically");
  check(admin.ReadWeeklyPendingTime(employee,displayMonday).Rows.Count==0&&worker.ReadMyTimesheetWeek(displayMonday).ApprovedMinutes==309,"grouped approval preserves actual minutes and clears pending list");
  Invalid(()=>admin.ReviewWeeklyPendingTime(refreshedWeek,true,"Synthetic duplicate review"),"duplicate grouped review refused");
  var returnProject=batchProject with{OperationKey=Guid.NewGuid(),Minutes=2};
  var returnOffice=batchOffice with{OperationKey=Guid.NewGuid(),Minutes=3};
  worker.SubmitMyWeeklyTime(new(displayMonday,new[]{returnProject},new[]{returnOffice}));
  var returnWeek=admin.ReadWeeklyPendingTime(employee,displayMonday);
  check(admin.ReviewWeeklyPendingTime(returnWeek,false,"Synthetic return for correction")==2&&worker.ReadMyTimesheetWeek(displayMonday).ActualMinutes==309,"grouped return retains rejected facts without counting them as current time");

  worker.Logout();Denied(()=>worker.SubmitMyWeeklyTime(batch),"signed-out employee cannot submit weekly time batch");
  Denied(()=>worker.ReadMyTimesheetWeek(displayMonday),"signed-out employee cannot read weekly snapshot");
  check(worker.Login("direct-worker","Synthetic-direct-password-0001"),"employee session restored for remaining fixture checks");
  check(worker.ReadMyScheduleAssignments().Count==2,"employee schedule history persists after sign-out and sign-in");
  check(admin.Login("admin",pw),"administrator request review session");
  var requestedSchedule=new ScheduleRequestInput(Guid.NewGuid(),day.AddDays(14),scheduleMonday.AddDays(14),RecurringWorkSchedule.FourTen(scheduleMonday.AddDays(14),DayOfWeek.Monday).DailyMinutes.ToArray());
  var scheduleRequest=worker.RequestMyScheduleChange(requestedSchedule);
  check(worker.RequestMyScheduleChange(requestedSchedule)==scheduleRequest&&worker.ReadMyScheduleAssignments().Count==2,"exact schedule request retry does not assign or duplicate");
  Invalid(()=>worker.RequestMyScheduleChange(requestedSchedule with{Key=Guid.NewGuid()}),"only one pending schedule request allowed");
  Denied(()=>worker.DecideEmployeeScheduleRequest(employee,scheduleRequest,true,"Unauthorized"),"employee cannot approve own schedule request");
  Denied(()=>worker.ReadEmployeeScheduleRequests(employee),"employee cannot read administrator request register");
  check(admin.ReadEmployeeScheduleRequests(employee).Single().State=="Pending","administrator sees pending schedule request");
  admin.DecideEmployeeScheduleRequest(employee,scheduleRequest,true,"Synthetic schedule approval");
  check(worker.ReadMyScheduleRequests().Single().State=="Approved"&&worker.ReadMyScheduleAssignments().Count==3&&worker.ReadMyScheduleAssignments().Last().DailyMinutes.SequenceEqual(requestedSchedule.DailyMinutes),"schedule approval applies exact requested availability");
  Invalid(()=>admin.DecideEmployeeScheduleRequest(employee,scheduleRequest,true,"Duplicate"),"schedule request cannot be approved twice");
  var withdrawSchedule=worker.RequestMyScheduleChange(requestedSchedule with{Key=Guid.NewGuid(),EffectiveOn=day.AddDays(21)});
  worker.WithdrawMyScheduleRequest(withdrawSchedule);
  check(worker.ReadMyScheduleRequests().Any(x=>x.Id==withdrawSchedule&&x.State=="Withdrawn"),"employee may withdraw own pending schedule request");
  var sickNotice=new LeaveRequestInput(Guid.NewGuid(),"Sick leave",day.AddDays(-1),day.AddDays(-1),null);
  var sickId=worker.RequestMyLeave(sickNotice);
  check(worker.RequestMyLeave(sickNotice)==sickId&&worker.ReadMyLeaveRequests().Single().EstimatedMinutes==null,"past sick leave notice recorded with unknown schedule and exact retry");
  Denied(()=>worker.AcknowledgeEmployeeLeave(employee,sickId,"Unauthorized"),"employee cannot acknowledge own leave as administrator");
  Denied(()=>worker.ReadEmployeeLeaveRequests(employee),"employee cannot read administrator leave register");
  admin.AcknowledgeEmployeeLeave(employee,sickId,"Synthetic receipt acknowledged");
  check(worker.ReadMyLeaveRequests().Single().State=="Acknowledged","employee sees leave acknowledgment");
  Invalid(()=>admin.AcknowledgeEmployeeLeave(employee,sickId,"Duplicate"),"duplicate leave decision refused");
  var partialLeave=new LeaveRequestInput(Guid.NewGuid(),"Vacation",day.AddDays(15),day.AddDays(15),180);
  var partialLeaveId=worker.RequestMyLeave(partialLeave);
  check(worker.ReadMyLeaveRequests().Any(x=>x.Id==partialLeaveId&&x.EstimatedMinutes==180),"partial leave preserves requested minutes");
  worker.WithdrawMyLeaveRequest(partialLeaveId);
  check(worker.ReadMyLeaveRequests().Any(x=>x.Id==partialLeaveId&&x.State=="Withdrawn"),"employee leave withdrawal retains history");
  Invalid(()=>worker.RequestMyLeave(partialLeave with{Key=Guid.NewGuid(),End=partialLeave.End.AddDays(1)}),"multi-date partial leave requires explicit per-day request");
  check(LocalPractice.LeaveRequestCategories.SequenceEqual(new[]{"Vacation","Sick leave","Unpaid leave"}),"employee request choices are simplified to three types");
  Invalid(()=>worker.RequestMyLeave(partialLeave with{Key=Guid.NewGuid(),Category="Jury duty"}),"legacy leave type is not a new request category");
  Invalid(()=>worker.RequestMyLeave(partialLeave with{Key=Guid.NewGuid(),Reason=new string('a',301)}),"leave reason length bounded");
  Invalid(()=>worker.RequestMyLeave(partialLeave with{Key=Guid.NewGuid(),Reason="Personal\tappointment"}),"leave reason control characters refused");
  var customReason=partialLeave with{Key=Guid.NewGuid(),Reason="  Personal appointment, returning after lunch  "};
  var customReasonId=worker.RequestMyLeave(customReason);
  check(worker.ReadMyLeaveRequests().Single(x=>x.Id==customReasonId).Input.Reason=="Personal appointment, returning after lunch","arbitrary brief employee reason persists after trimming");
  check(worker.RequestMyLeave(customReason with{Reason="Personal appointment, returning after lunch"})==customReasonId,"normalized reason supports exact retry");
  var blankReason=partialLeave with{Key=Guid.NewGuid(),Reason="   "};
  var blankReasonId=worker.RequestMyLeave(blankReason);
  check(worker.ReadMyLeaveRequests().Single(x=>x.Id==blankReasonId).Input.Reason==null&&worker.RequestMyLeave(blankReason with{Reason=null})==blankReasonId,"blank reason remains optional and canonical");
  worker.WithdrawMyLeaveRequest(customReasonId);
  worker.WithdrawMyLeaveRequest(blankReasonId);
  var votingRequest=new LeaveRequestInput(Guid.NewGuid(),"Unpaid leave",day,day,120,"Voting");
  var votingId=worker.RequestMyLeave(votingRequest);
  Denied(()=>worker.ReadPendingEmployeeRequests(),"employee cannot access management request inbox");
  check(admin.ReadPendingEmployeeRequests().Any(x=>x.RequestId==votingId&&x.ActionNeeded=="Review request")&&worker.ReadMyTimesheetLeave(displayMonday).Count==0,"pending leave alerts management but does not populate timesheet");
  check(worker.RequestMyLeave(votingRequest)==votingId&&worker.ReadMyLeaveRequests().Single(x=>x.Id==votingId).PayReview=="Needs review","requested unpaid leave does not automatically determine pay");
  Invalid(()=>worker.RequestMyLeave(votingRequest with{Reason="Jury duty"}),"changed reason on retry refused");
  Invalid(()=>admin.RecordEmployeeLeaveReview(employee,votingId,0,"Paid","Protected","Synthetic voting review"),"acknowledge before recording review");
  admin.AcknowledgeEmployeeLeave(employee,votingId,"Synthetic notice");
  Denied(()=>worker.RecordEmployeeLeaveReview(employee,votingId,0,"Paid","Protected","Unauthorized"),"employee cannot determine own leave pay");
  admin.RecordEmployeeLeaveReview(employee,votingId,0,"Paid","Protected","Synthetic verified voting eligibility");
  var reviewedVoting=worker.ReadMyLeaveRequests().Single(x=>x.Id==votingId);
  check(reviewedVoting.Input.Category=="Unpaid leave"&&reviewedVoting.Input.Reason=="Voting"&&reviewedVoting.PayReview=="Paid"&&reviewedVoting.ProtectionReview=="Protected"&&reviewedVoting.ReviewRevision==1,"reviewed paid protected leave preserves original requested type and reason");
  Invalid(()=>admin.RecordEmployeeLeaveReview(employee,votingId,0,"Unpaid","Not protected","Stale"),"stale leave review refused");
  check(admin.ReadPendingEmployeeRequests().Any(x=>x.RequestId==votingId&&x.ActionNeeded=="Approve timesheet leave"),"reviewed request remains in inbox until timesheet approval");
  Denied(()=>worker.ApproveEmployeeLeaveForTimesheet(employee,votingId,1,0),"employee cannot approve own leave");
  var approvedVoting=admin.ApproveEmployeeLeaveForTimesheet(employee,votingId,1,0);
  check(approvedVoting.Days.Single().PaidMinutes==120&&worker.ReadMyTimesheetLeave(displayMonday).Single().PaidMinutes==120&&worker.ReadMyLeaveRequests().Single(x=>x.Id==votingId).TimesheetStatus=="Approved","approved leave automatically appears without employee time entry");
  Denied(()=>worker.ReadWeeklyLeaveChecks(employee,displayMonday),"ordinary employee cannot access management reconciliation");
  var approvedLeaveCheck=admin.ReadWeeklyLeaveChecks(employee,displayMonday).Single(x=>x.Date==day);
  check(approvedLeaveCheck.ReviewRequired&&approvedLeaveCheck.PaidLeaveMinutes==120&&approvedLeaveCheck.WorkMinutes==worker.ReadMyTimesheetWeek(displayMonday).Days.Single(x=>x.Date==day).ActualMinutes,"weekly review flags unconfirmed approved leave while preserving recorded work");
  check(!admin.ReadPendingEmployeeRequests().Any(x=>x.RequestId==votingId),"completed request removed from pending inbox");
  Invalid(()=>admin.ApproveEmployeeLeaveForTimesheet(employee,votingId,1,0),"stale plan approval refused");
  check(worker.ReadMyLeaveBalances().All(x=>x.BalanceHours==null&&x.Status=="Not configured"),"unconfigured leave balances are unknown rather than zero");
  var vacationCredit=new LeaveBalanceAdjustment(Guid.NewGuid(),"Vacation",day,2400,"Synthetic verified opening balance");
  Denied(()=>worker.RecordEmployeeLeaveBalance(employee,0,vacationCredit),"employee cannot edit own opening balance");
  Denied(()=>worker.ReadEmployeeLeaveBalanceHistory(employee),"ordinary employee cannot access administrative adjustment history");
  var credited=admin.RecordEmployeeLeaveBalance(employee,0,vacationCredit);
  check(credited.Revision==1&&admin.RecordEmployeeLeaveBalance(employee,0,vacationCredit)==credited,"opening balance exact retry cannot duplicate credit");
  Invalid(()=>admin.RecordEmployeeLeaveBalance(employee,0,vacationCredit with{Minutes=2500}),"changed balance operation intent refused");
  Invalid(()=>admin.RecordEmployeeLeaveBalance(employee,0,vacationCredit with{Key=Guid.NewGuid()}),"stale balance revision refused");
  check(admin.RecordEmployeeLeaveBalance(employee,0,new(Guid.NewGuid(),"Sick leave",day,1800,"Synthetic verified sick opening")).Revision==1,"independent sick opening balance");
  Invalid(()=>admin.RecordEmployeeLeaveBalance(employee,0,new(Guid.NewGuid(),"Unpaid leave",day,60,"Synthetic invalid bucket")),"unpaid leave cannot receive a balance");
  var leaveTaken=new LeaveUsageInput(votingId,day,120,0);
  var priorWorkedMinutes=worker.ReadMyTimesheetWeek(displayMonday).ActualMinutes;
  Denied(()=>worker.RecordEmployeeLeaveUsage(employee,0,1,leaveTaken),"employee cannot record own compensated leave");
  Invalid(()=>admin.RecordEmployeeLeaveUsage(employee,0,1,leaveTaken with{PaidMinutes=0,UnpaidMinutes=120}),"actual leave must match reviewed pay treatment");
  Invalid(()=>admin.RecordEmployeeLeaveUsage(employee,0,1,leaveTaken with{Date=day.AddDays(1)}),"future actual leave refused");
  check(admin.RecordEmployeeLeaveUsage(employee,0,1,leaveTaken).Revision==1,"administrator records actual leave after pay review");
  check(worker.ReadMyLeaveBalances().All(x=>x.UsedMinutes==0),"compensated leave outside vacation and sick categories does not reduce either balance");
  check(worker.ReadMyLeaveUsage(day,day).Single().PaidHours==2m&&worker.ReadMyTimesheetWeek(displayMonday).ActualMinutes==priorWorkedMinutes,"leave recorded separately without changing actual work");
  Invalid(()=>admin.RecordEmployeeLeaveUsage(employee,0,1,leaveTaken),"stale actual leave revision refused");
  check(admin.RecordEmployeeLeaveUsage(employee,1,1,leaveTaken with{PaidMinutes=90}).Revision==2&&worker.ReadMyLeaveUsage(day,day).Single().Input.PaidMinutes==90,"correct actual leave without duplicating hours");
  check(worker.ReadMyTimesheetLeave(displayMonday).Single().PaidMinutes==90&&worker.ReadMyTimesheetLeave(displayMonday).Single().Status=="Recorded","actual correction replaces automatic allocation");
  Denied(()=>worker.ReadEmployeeLeaveUsage(employee,day,day),"employee cannot access administrative leave register");
  admin.RecordEmployeeLeaveReview(employee,votingId,1,"Needs review","Needs review","Synthetic clarification required");
  check(worker.ReadMyLeaveRequests().Single(x=>x.Id==votingId).ReviewRevision==2,"revised leave review preserves append-only decision history");
  check(worker.ReadMyLeaveUsage(day,day).Single().ReviewChanged,"previously recorded leave flagged after pay review changes");
  Invalid(()=>admin.RecordEmployeeLeaveUsage(employee,2,1,leaveTaken),"stale pay review cannot change actual leave");
  admin.RecordEmployeeLeaveReview(employee,votingId,2,"Paid","Protected","Synthetic confirmed review");
  check(admin.RecordEmployeeLeaveUsage(employee,2,3,leaveTaken with{PaidMinutes=0}).Revision==3&&worker.ReadMyLeaveUsage(day,day).Single().TotalMinutes==0,"zero correction retains evidence without counting leave");

  check(worker.ReadMyTimesheetLeave(displayMonday).Single().PaidMinutes==0,"zero actual correction overrides approved leave");
  var notTakenRequest=worker.RequestMyLeave(new(Guid.NewGuid(),"Vacation",day,day,60,"Synthetic not taken"));
  admin.ReviewAndApproveEmployeeLeave(employee,notTakenRequest,"Pending",0,0,"Paid","Not protected","Synthetic approval after corrected prior allocation");
  check(admin.RecordEmployeeLeaveUsage(employee,0,1,new(notTakenRequest,day,0,0)).TotalMinutes==0,"direct zero correction of approved leave needs no fabricated actual record");
  check(worker.ReadMyTimesheetLeave(displayMonday).Where(x=>x.Date==day).All(x=>x.PaidMinutes==0&&x.UnpaidMinutes==0),"corrected approved allocations do not add paid or unpaid hours");

  var tomorrow=day.AddDays(1);
  var tomorrowMonday=TimesheetWeekSummary.MondayOf(tomorrow);
  var tomorrowRequest=worker.RequestMyLeave(new(Guid.NewGuid(),"Vacation",tomorrow,tomorrow,120,"Synthetic short notice"));
  check(admin.ReadPendingEmployeeRequests().Any(x=>x.RequestId==tomorrowRequest),"tomorrow request visible immediately");
  Denied(()=>worker.ReviewAndApproveEmployeeLeave(employee,tomorrowRequest,"Pending",0,0,"Paid","Not protected","Unauthorized"),"employee cannot approve own short notice request");
  admin.ReviewAndApproveEmployeeLeave(employee,tomorrowRequest,"Pending",0,0,"Paid","Not protected","Synthetic immediate approval");
  check(worker.ReadMyTimesheetLeave(tomorrowMonday).Any(x=>x.RequestId==tomorrowRequest&&x.Status=="Scheduled"&&x.PaidMinutes==120),"tomorrow vacation appears before weekly approval");
  var reserved=worker.ReadMyLeaveBalances().Single(x=>x.Category=="Vacation");
  check(reserved.BalanceHours==40m&&reserved.ReservedHours==2m&&reserved.AfterReservationsHours==38m,"future approved vacation reserves hours without recording usage");
  check(!admin.ReadPendingEmployeeRequests().Any(x=>x.RequestId==tomorrowRequest),"immediately approved request cleared from inbox");
  Invalid(()=>admin.ReviewAndApproveEmployeeLeave(employee,tomorrowRequest,"Pending",0,0,"Paid","Not protected","Stale"),"stale immediate approval refused");
  var conflictingRequest=worker.RequestMyLeave(new(Guid.NewGuid(),"Sick leave",tomorrow,tomorrow,60,"Synthetic conflict"));
  Invalid(()=>admin.ReviewAndApproveEmployeeLeave(employee,conflictingRequest,"Pending",0,0,"Paid","Protected","Synthetic overlap"),"conflicting approval rolls back receipt and review together");
  check(worker.ReadMyLeaveRequests().Single(x=>x.Id==conflictingRequest).State=="Pending"&&worker.ReadMyLeaveRequests().Single(x=>x.Id==conflictingRequest).ReviewRevision==0,"failed approval leaves request pending");
  worker.WithdrawMyLeaveRequest(conflictingRequest);
  Denied(()=>worker.CancelFutureEmployeeLeave(employee,tomorrowRequest,1,tomorrow,"Unauthorized"),"employee cannot cancel approved leave directly");
  Invalid(()=>admin.CancelFutureEmployeeLeave(employee,tomorrowRequest,1,day,"Synthetic retroactive cancellation"),"retroactive cancellation refused");
  Invalid(()=>admin.CancelFutureEmployeeLeave(employee,tomorrowRequest,0,tomorrow,"Synthetic stale cancellation"),"stale cancellation refused");
  admin.CancelFutureEmployeeLeave(employee,tomorrowRequest,1,tomorrow,"Synthetic return to work");
  check(worker.ReadMyTimesheetLeave(tomorrowMonday).Single(x=>x.RequestId==tomorrowRequest).PaidMinutes==0&&worker.ReadMyLeaveRequests().Single(x=>x.Id==tomorrowRequest).TimesheetStatus.StartsWith("Cancelled from"),"future leave cancellation removes allocation but preserves request history");
  Invalid(()=>admin.ReviewAndApproveEmployeeLeave(employee,tomorrowRequest,"Acknowledged",1,2,"Paid","Not protected","Synthetic reinstatement"),"cancelled leave cannot be implicitly reinstated");
  check(!admin.ReadPendingEmployeeRequests().Any(x=>x.RequestId==tomorrowRequest),"cancelled future leave not reopened in inbox");
  check(worker.ReadMyLeaveBalances().Single(x=>x.Category=="Vacation").ReservedMinutes==0,"cancelled future leave releases balance reservation");
  var unpaidDate=day.AddDays(2);
  var unpaidRequest=worker.RequestMyLeave(new(Guid.NewGuid(),"Unpaid leave",unpaidDate,unpaidDate,60,"Synthetic absence"));
  admin.ReviewAndApproveEmployeeLeave(employee,unpaidRequest,"Pending",0,0,"Unpaid","Not protected","Synthetic immediate approval");
  check(worker.ReadMyTimesheetLeave(TimesheetWeekSummary.MondayOf(unpaidDate)).Any(x=>x.RequestId==unpaidRequest&&x.PaidMinutes==0&&x.UnpaidMinutes==60),"unpaid leave remains record only");
  check(admin.RecordEmployeeLeaveUsage(employee,1,1,new(notTakenRequest,day,30,0)).Revision==2,"synthetic actual vacation correction");
  var usedVacation=worker.ReadMyLeaveBalances().Single(x=>x.Category=="Vacation");
  check(usedVacation.UsedMinutes==30&&usedVacation.BalanceHours==39.5m&&usedVacation.ReservedMinutes==0,"actual vacation deduction replaces reservation without double counting");
  var credit=admin.RecordEmployeeLeaveBalance(employee,1,new(Guid.NewGuid(),"Vacation",day,120,"Synthetic earned credit"));
  check(credit.Revision==2&&worker.ReadMyLeaveBalances().Single(x=>x.Category=="Vacation").BalanceHours==41.5m,"reviewed earned credit adds to recorded balance");
  var correctionCredit=admin.RecordEmployeeLeaveBalance(employee,2,new(Guid.NewGuid(),"Vacation",day,-60,"Synthetic credit correction"));
  check(correctionCredit.Revision==3&&worker.ReadMyLeaveBalances().Single(x=>x.Category=="Vacation").BalanceHours==40.5m&&worker.ReadMyLeaveBalances().Single(x=>x.Category=="Sick leave").BalanceHours==30m,"credit correction preserves separate leave buckets");
  check(admin.ReadEmployeeLeaveBalanceHistory(employee).Count==4,"append-only balance evidence retained");

  // Simulate an earlier release's request evidence without rewriting it.
  var legacyKey=Guid.NewGuid();
  using(var legacyDb=new SqliteConnection($"Data Source={path};Foreign Keys=True;Pooling=False"))
  {
   legacyDb.Open();using var q=legacyDb.CreateCommand();
   q.CommandText="INSERT INTO audit_events(actor_id,action,entity,entity_id) VALUES($a,$x,'Employee',$e)";
   q.Parameters.AddWithValue("$a",user);q.Parameters.AddWithValue("$e",employee);
   q.Parameters.AddWithValue("$x","LeaveRequest:"+System.Text.Json.JsonSerializer.Serialize(new{Input=new{Key=legacyKey,Category="Jury duty",Start=day,End=day,PartialMinutes=(int?)null},EstimatedMinutes=(int?)null}));
   q.ExecuteNonQuery();
  }
  var oldLeave=worker.ReadMyLeaveRequests().Single(x=>x.Input.Key==legacyKey);
  check(oldLeave.Input.Category=="Jury duty"&&oldLeave.Input.Reason==null&&oldLeave.PayReview=="Needs review","older leave history remains readable without reclassification");
  check(worker.RequestMyLeave(oldLeave.Input)==oldLeave.Id,"exact historical retry remains readable but creates no new request");
  admin.AcknowledgeEmployeeLeave(employee,oldLeave.Id,"Synthetic legacy notice");
  check(worker.ReadMyLeaveRequests().Single(x=>x.Id==oldLeave.Id).State=="Acknowledged","legacy request can still be processed");

  admin.Logout();


  worker.Logout();admin.Logout();
  try{_=new LocalPractice(path);throw new Exception("FAIL: ordinary startup must reject unqualified common ledger");}catch(InvalidOperationException){check(true,"ordinary startup rejects isolated common ledger");}
  // Rehearse direct expense only after completing all schema-53 service checks.
  // This disposable fixture cannot be opened by installed startup.
  using(var db=new SqliteConnection($"Data Source={path};Foreign Keys=True;Pooling=False"))
  {
   db.Open();DirectExpenseMigrationCandidate.Apply(db);
   using var tx=db.BeginTransaction(deferred:false);
   long Count(string sql){using var q=db.CreateCommand();q.Transaction=tx;q.CommandText=sql;return Convert.ToInt64(q.ExecuteScalar());}
   void Exec(string sql){using var q=db.CreateCommand();q.Transaction=tx;q.CommandText=sql;q.ExecuteNonQuery();}
   void Refuse(string sql,string label){try{Exec(sql);}catch(SqliteException ex) when(ex.SqliteErrorCode==19){check(true,label);return;}throw new Exception("FAIL: "+label);}
   var target=Count($"SELECT direct_activity_id FROM work_submissions WHERE id={newDirect}");
   var revokedTarget=Count($"SELECT direct_activity_id FROM work_submissions WHERE id={direct}");
   var priorTime=Count($"SELECT minutes FROM combined_daily_time WHERE employee_id={employee} AND work_date='{day:yyyy-MM-dd}'");
   var taskCount=Count("SELECT count(*) FROM project_tasks");
   string Expense(long activity,long actor,string cents="15000",string category="'Travel'",string workDate="date('now','localtime')",string minutes="NULL",string? key=null)
    =>$"INSERT INTO work_submissions(operation_key,employee_id,direct_activity_id,kind,work_date,minutes,amount_cents,category,description,submitted_by,submitted_utc) VALUES('{key??Guid.NewGuid().ToString("D")}',{employee},{activity},'Expense',{workDate},{minutes},{cents},{category},'Synthetic receipt reference',{actor},strftime('%Y-%m-%dT%H:%M:%fZ','now'))";
   check(Count("PRAGMA user_version")==54&&Count("PRAGMA foreign_keys")==1,"direct expense rehearsal retains FK enforcement");
   Refuse(Expense(target,user,"0"),"zero direct expense rejected");
   Refuse(Expense(target,user,"-100"),"negative direct expense rejected");
   Refuse(Expense(target,user,"100.5"),"fractional cents rejected");
   Refuse(Expense(target,user,category:"'Unknown'"),"unrecognized direct expense category rejected");
   Refuse(Expense(target,user,minutes:"30"),"expense cannot contain actual minutes");
   Refuse(Expense(target,user,workDate:"date('now','localtime','+1 day')"),"future direct expense rejected");
   Refuse(Expense(target,user,workDate:"date('now','localtime','-1 day')"),"direct expense before access grant rejected");
   Refuse(Expense(target,Count("SELECT id FROM users WHERE username='admin'")),"direct expense cannot be submitted as another employee");
   Refuse(Expense(revokedTarget,user),"revoked access cannot submit direct expense");
   var expenseKey=Guid.NewGuid().ToString("D");Exec(Expense(target,user,key:expenseKey));
   var expenseId=Count($"SELECT id FROM work_submissions WHERE operation_key='{expenseKey}'");
   check(Count($"SELECT count(*) FROM direct_work_common_ledger WHERE submission_id={expenseId} AND target_kind='DirectActivity' AND project_id={active} AND kind='Expense' AND amount_cents=15000 AND minutes IS NULL AND review_state='Submitted' AND classification='Unclassified'")==1,"task-independent USD 150 expense appears once in common ledger awaiting review");
   Refuse(Expense(target,user,key:expenseKey),"duplicate direct expense operation key rejected by database");
   check(Count("SELECT count(*) FROM project_tasks")==taskCount&&Count($"SELECT minutes FROM combined_daily_time WHERE employee_id={employee} AND work_date='{day:yyyy-MM-dd}'")==priorTime,"direct expense creates neither tasks nor actual minutes");
   using(var fk=db.CreateCommand()){fk.Transaction=tx;fk.CommandText="PRAGMA foreign_key_check";using var rows=fk.ExecuteReader();check(!rows.Read(),"direct expense fixture retains referential integrity");}
   tx.Rollback(); // No test expense persists after rehearsal.
  }
  Denied(()=>worker.ReadMyWeeklyDraftCandidate(displayMonday),"signed-out employee cannot read persisted draft");
  check(worker.Login("direct-worker","Synthetic-direct-password-0001"),"schema-54 rehearsal employee session");
  check(worker.SupportsPersistentWeeklyDrafts&&worker.SupportsDirectExpenses,"verified disposable schema-54 exposes desktop draft and direct expense capabilities");
  var draftProject=batchProject with{OperationKey=Guid.NewGuid()};
  var draftOffice=batchOffice with{OperationKey=Guid.NewGuid()};
  var weeklyDraft=new WeeklyTimeBatch(displayMonday,new[]{draftProject},new[]{draftOffice});
  check(worker.ReadMyWeeklyDraftCandidate(displayMonday).Revision==0,"no saved weeklyDraft before first save");
  check(worker.SaveMyWeeklyDraftCandidate(0,weeklyDraft)==1,"persist weekly weeklyDraft without submitting time");
  Invalid(()=>worker.SaveMyWeeklyDraftCandidate(0,weeklyDraft),"stale weeklyDraft save rejected");
  Invalid(()=>worker.SaveMyWeeklyDraftCandidate(1,batch),"previously submitted keys cannot be saved as new weeklyDraft");
  worker.Logout();check(worker.Login("direct-worker","Synthetic-direct-password-0001"),"reopen saved weeklyDraft session");
  var persisted=worker.ReadMyWeeklyDraftCandidate(displayMonday);
  check(persisted.Revision==1&&persisted.Batch.Project.SequenceEqual(weeklyDraft.Project)&&persisted.Batch.Office.SequenceEqual(weeklyDraft.Office),"saved weeklyDraft restores exact rows and operation keys");
  check(worker.SaveMyWeeklyDraftCandidate(1,weeklyDraft with{Office=Array.Empty<OverheadTimeInput>()})==2,"weeklyDraft rows can be edited without creating actual time");
  check(worker.SaveMyWeeklyDraftCandidate(2,new(displayMonday,Array.Empty<DirectTimeInput>(),Array.Empty<OverheadTimeInput>()))==3&&worker.ReadMyWeeklyDraftCandidate(displayMonday).Batch.Project.Count==0,"discard persists an empty weeklyDraft revision");
  worker.Logout();
  using(var verifyDraft=new SqliteConnection($"Data Source={path};Foreign Keys=True;Pooling=False"))
  {
   verifyDraft.Open();using var q=verifyDraft.CreateCommand();
   q.CommandText=$"SELECT count(*) FROM work_submissions WHERE operation_key='{draftProject.OperationKey:D}'";
   check(Convert.ToInt64(q.ExecuteScalar())==0,"draft project hours never enter the actual ledger");
   q.CommandText=$"SELECT count(*) FROM overhead_time WHERE operation_key='{draftOffice.OperationKey:D}'";
   check(Convert.ToInt64(q.ExecuteScalar())==0,"draft office hours never enter the actual ledger");
  }
  check(worker.Login("direct-worker","Synthetic-direct-password-0001"),"saved draft submission rehearsal employee login");
  check(worker.SaveMyWeeklyDraftCandidate(3,weeklyDraft with{Office=new[]{draftOffice with{Minutes=1200}}})==4,"save draft with combined actual daily limit conflict");
  Invalid(()=>worker.SubmitMyWeeklyDraftCandidate(displayMonday,4),"failed final office row rolls back saved draft submission");
  check(worker.ReadMyWeeklyDraftCandidate(displayMonday).Revision==4&&worker.ReadMyWeeklyDraftCandidate(displayMonday).Batch.Office.Single().Minutes==1200,"failed submission preserves complete saved draft");
  check(worker.SaveMyWeeklyDraftCandidate(4,weeklyDraft)==5,"correct saved draft before submission");
  var submittedDraft=worker.SubmitMyWeeklyDraftCandidate(displayMonday,5);
  check(submittedDraft.ProjectIds.Count==1&&submittedDraft.OfficeIds.Count==1,"saved project and office rows submit together");
  var clearedDraft=worker.ReadMyWeeklyDraftCandidate(displayMonday);
  check(clearedDraft.Revision==6&&clearedDraft.Batch.Project.Count==0&&clearedDraft.Batch.Office.Count==0,"successful submission atomically clears saved draft");
  Invalid(()=>worker.SubmitMyWeeklyDraftCandidate(displayMonday,5),"stale submission retry cannot duplicate actual work");
  Invalid(()=>worker.SubmitMyWeeklyDraftCandidate(displayMonday,6),"empty cleared draft cannot submit");
  worker.Logout();
  using(var committedDraftDb=new SqliteConnection($"Data Source={path};Foreign Keys=True;Pooling=False"))
  {
   committedDraftDb.Open();using var q=committedDraftDb.CreateCommand();
   q.CommandText=$"SELECT count(*) FROM work_submissions WHERE operation_key='{draftProject.OperationKey:D}' AND minutes=30";
   check(Convert.ToInt64(q.ExecuteScalar())==1,"saved draft submission creates exactly one project fact");
   q.CommandText=$"SELECT count(*) FROM overhead_time WHERE operation_key='{draftOffice.OperationKey:D}' AND minutes=60";
   check(Convert.ToInt64(q.ExecuteScalar())==1,"saved draft submission creates exactly one office fact");
  }
  var directExpenseInput=new DirectExpenseInput(Guid.NewGuid(),newAccess,"Project travel",day,150m,"Travel","Synthetic receipt");
  Denied(()=>worker.SubmitDirectExpenseRehearsal(directExpenseInput),"signed-out user cannot submit direct expenses");
  check(worker.Login("direct-worker","Synthetic-direct-password-0001"),"direct expense service employee login");
  Invalid(()=>worker.SubmitDirectExpenseRehearsal(directExpenseInput with{Amount=0}),"service refuses zero direct expense");
  Invalid(()=>worker.SubmitDirectExpenseRehearsal(directExpenseInput with{Amount=1.001m}),"service refuses fractional cents");
  Invalid(()=>worker.SubmitDirectExpenseRehearsal(directExpenseInput with{Category="Unknown"}),"service refuses unknown expense category");
  Invalid(()=>worker.SubmitDirectExpenseRehearsal(directExpenseInput with{Date=day.AddDays(1)}),"service refuses future direct expense");
  Invalid(()=>worker.SubmitDirectExpenseRehearsal(directExpenseInput with{AccessId=long.MaxValue}),"service refuses unavailable project access");
  Invalid(()=>worker.SubmitDirectExpenseRehearsal(directExpenseInput with{OperationKey=draftOffice.OperationKey}),"expense cannot reuse office time operation key");
  var submittedExpenseId=worker.SubmitDirectExpenseRehearsal(directExpenseInput);
  check(worker.SubmitDirectExpenseRehearsal(directExpenseInput)==submittedExpenseId,"exact direct expense retry preserves original record");
  Invalid(()=>worker.SubmitDirectExpenseRehearsal(directExpenseInput with{Amount=151m}),"changed expense operation intent rejected");
  Invalid(()=>worker.SubmitDirectExpenseRehearsal(directExpenseInput with{OperationKey=Guid.NewGuid()},submittedExpenseId),"unreviewed expense cannot be replaced");
  worker.Logout();
  using(var directExpenseDb=new SqliteConnection($"Data Source={path};Foreign Keys=True;Pooling=False"))
  {
   directExpenseDb.Open();using var q=directExpenseDb.CreateCommand();
   q.CommandText=$"SELECT count(*) FROM direct_work_common_ledger WHERE submission_id={submittedExpenseId} AND project_id={active} AND kind='Expense' AND minutes IS NULL AND amount_cents=15000 AND review_state='Submitted' AND classification='Unclassified'";
   check(Convert.ToInt64(q.ExecuteScalar())==1,"service direct expense remains separate from time and awaits review and classification");
  }
  check(worker.Login("direct-worker","Synthetic-direct-password-0001")&&admin.Login("admin",pw),"schema-54 expense review sessions");
  var ownExpense=worker.ReadMySubmissions(day,day).Single(x=>x.Id==submittedExpenseId);
  check(ownExpense.Kind=="Expense"&&ownExpense.Amount==150m&&ownExpense.Minutes==null&&ownExpense.DirectAccessId==newAccess,"own expense register resolves direct project without task");
  check(worker.ReadOwnDirectTimeCandidate(day,day).All(x=>x.SubmissionId!=submittedExpenseId),"time-only register excludes direct expense");
  Denied(()=>worker.ReadWorkReview(day,day),"ordinary employee cannot view management expense register");
  Denied(()=>worker.ClassifyWork(submittedExpenseId,true,"Unauthorized"),"employee cannot classify direct expense");
  check(admin.ReadWorkReview(day,day).Any(x=>x.Id==submittedExpenseId&&x.Kind=="Expense"&&x.Amount==150m),"pending expense appears in shared review");
  check(admin.ClassifyWork(submittedExpenseId,true,"Synthetic premature classification")=="ApprovalRequired","expense must be reviewed before billing");
  check(admin.ReviewWork(submittedExpenseId,false,"Synthetic receipt correction required")=="Rejected","manager returns direct expense");
  var revisedExpense=directExpenseInput with{OperationKey=Guid.NewGuid(),Amount=125m,Description="Synthetic corrected receipt"};
  var replacementExpense=worker.SubmitDirectExpenseRehearsal(revisedExpense,submittedExpenseId);
  check(worker.ReadMySubmissions(day,day).Single(x=>x.Id==submittedExpenseId).ReplacementId==replacementExpense,"rejected expense linked to replacement");
  Invalid(()=>worker.SubmitDirectExpenseRehearsal(revisedExpense with{OperationKey=Guid.NewGuid()},submittedExpenseId),"second expense replacement refused");
  check(admin.ApproveAndClassifyWork(replacementExpense,true,"Synthetic verified receipt and contract pass-through")=="Approved — Billable","atomic review and billing classification of direct replacement expense");
  check(admin.ReadBillingWork(day,day,false).Any(x=>x.Id==replacementExpense&&x.Kind=="Expense"&&x.Amount==125m&&x.Classification=="Billable"),"approved and classified expense appears with correct amount");
  check(admin.ClassifyWork(replacementExpense,true,"Synthetic repeat classification")=="AlreadyBillable","repeat classification cannot duplicate decision");
  var expenseCandidate=admin.ReadInvoiceCandidates(active,day).Single(x=>x.SourceId==replacementExpense);
  check(expenseCandidate.Kind=="Expense"&&expenseCandidate.Amount==125m&&expenseCandidate.Minutes==null&&expenseCandidate.Status=="Eligible","direct expense is eligible at actual amount with no labor rate");
  check(admin.ReadInvoiceCandidates(active,day).All(x=>x.SourceId!=submittedExpenseId),"rejected original expense excluded from invoice candidates");
  var expenseInvoiceInput=draftInput with{OperationKey=Guid.NewGuid(),Sources=new[]{replacementExpense}};
  var expenseInvoice=admin.CreateInvoiceDraft(expenseInvoiceInput);
  var expenseDetail=admin.ReadInvoiceDraft(active,expenseInvoice);
  check(expenseDetail.Summary.Total==125m&&expenseDetail.Lines.Single().SourceId==replacementExpense&&admin.CreateInvoiceDraft(expenseInvoiceInput)==expenseInvoice,"draft invoice contains one expense at exact amount and retries safely");
  Invalid(()=>admin.CreateInvoiceDraft(expenseInvoiceInput with{OperationKey=Guid.NewGuid()}),"direct expense cannot be allocated twice");
  var mileageInput=new MileageInput(Guid.NewGuid(),newAccess,day,20.25m,"Synthetic business travel");
  Invalid(()=>worker.SubmitMileageCandidate(mileageInput),"mileage requires explicit applicable company rate");
  Denied(()=>worker.AddMileageRate(0,day,0.6m),"employee cannot configure mileage rate");
  Denied(()=>worker.ReadMileageRateHistory(),"employee cannot read firm-wide rate history");
  check(admin.AddMileageRate(0,day,0.6m).Revision==1,"synthetic mileage rate configured, not a default");
  Invalid(()=>admin.AddMileageRate(1,day,0.7m),"rate changes cannot overwrite same date");
  Invalid(()=>worker.SubmitMileageCandidate(mileageInput with{Miles=0}),"zero mileage refused");
  Invalid(()=>worker.SubmitMileageCandidate(mileageInput with{Miles=1.001m}),"fractional hundredth mile refused");
  Invalid(()=>worker.SubmitDirectExpenseRehearsal(directExpenseInput with{OperationKey=Guid.NewGuid(),Activity="Mileage"}),"manual mileage amount bypass refused");
  var mileageId=worker.SubmitMileageCandidate(mileageInput);
  check(worker.SubmitMileageCandidate(mileageInput)==mileageId&&worker.ReadMyMileageDetails(mileageId)?.Miles==20.25m&&admin.ReadMileageFinancialDetails(mileageId)?.Reimbursement==12.15m,"mileage exact retry and calculated cents preserved");
  Denied(()=>worker.ReadMileageFinancialDetails(mileageId),"ordinary employee cannot read calculated mileage reimbursement");
  check(worker.ReadMySubmissions(day,day).Single(x=>x.Id==mileageId).Amount==null&&worker.ReadMySubmissions(day,day).Single(x=>x.Id==submittedExpenseId).Amount==150m,"own record service hides mileage amount but retains actual ordinary expenses");
  Invalid(()=>worker.SubmitMileageCandidate(mileageInput with{Miles=20.26m}),"changed mileage intent refused even when rounding might coincide");
  check(admin.AddMileageRate(1,day.AddDays(1),0.7m).Revision==2&&admin.ReadMileageFinancialDetails(mileageId)?.DollarsPerMile==0.6m,"new rate retains historical mileage snapshot");
  check(admin.ReviewWork(mileageId,false,"Synthetic trip correction")=="Rejected","mileage can be returned for correction");
  Invalid(()=>worker.SubmitDirectExpenseRehearsal(directExpenseInput with{OperationKey=Guid.NewGuid()},mileageId),"mileage cannot be replaced by manual expense");
  var mileageReplacement=worker.SubmitMileageCandidate(mileageInput with{OperationKey=Guid.NewGuid(),Miles=25m},mileageId);
  check(worker.ReadMyMileageDetails(mileageReplacement)?.Miles==25m&&admin.ReadMileageFinancialDetails(mileageReplacement)?.Reimbursement==15m&&admin.ReadMileageFinancialDetails(mileageReplacement)?.DollarsPerMile==0.6m,"mileage correction uses original rate snapshot");
  check(admin.ReviewWork(mileageReplacement,true,"Synthetic verified trip")=="Approved"&&admin.ClassifyWork(mileageReplacement,false,"Synthetic nonbillable business travel")=="Nonbillable","reimbursable business miles can remain nonbillable");
  check(admin.ReadInvoiceCandidates(active,day).All(x=>x.SourceId!=mileageReplacement),"nonbillable mileage excluded from client invoice");

  // A reviewer may verify distance and purpose without confidential rate access.
  foreach(var grant in new[]{"Work.Review","Billing.Classify","Projects.View","Clients.View","Employees.View"})admin.SetStaffGrant(role.Id,grant,true,admin.ReadStaffGrants(role.Id).Single(g=>g.Permission==grant).Allowed);
  admin.SetStaffGrant(role.Id,"Billing.Rates",false,admin.ReadStaffGrants(role.Id).Single(g=>g.Permission=="Billing.Rates").Allowed);
  var restrictedMileage=worker.ReadWorkReview(day,day,false).Single(x=>x.Id==mileageReplacement);
  var restrictedBilling=worker.ReadBillingWork(day,day,false).Single(x=>x.Id==mileageReplacement);
  check(restrictedMileage.MileageMiles==25m&&restrictedMileage.Amount==null&&restrictedBilling.MileageMiles==25m&&restrictedBilling.Amount==null,"review and classification grants alone cannot disclose mileage calculation");
  check(admin.ReadWorkReview(day,day,false).Single(x=>x.Id==mileageReplacement).Amount==15m,"authorized financial reviewer retains calculated amount");
  Denied(()=>worker.ReadMileageFinancialDetails(mileageReplacement),"reviewer without rate permission cannot open mileage financial details");
  worker.Logout();admin.Logout();
  try{_=new LocalPractice(path);throw new Exception("FAIL: ordinary startup must reject schema-54 rehearsal");}catch(InvalidOperationException){check(true,"ordinary startup rejects unqualified direct expense schema");}
  var standard=new LocalPractice(standardPath);standard.Bootstrap("Synthetic Standard migration firm","admin",pw,"CL");check(standard.Login("admin",pw),"standard direct migration fixture login");
  standard.QualifyInitialFirmComplianceMode("Standard",true);standard.Logout();
  using var standardDb=new SqliteConnection($"Data Source={standardPath};Foreign Keys=True;Pooling=False");standardDb.Open();
  using var standardTx=standardDb.BeginTransaction(deferred:false);
  _=DirectWorkTargetMigrationCandidate.Apply(standardDb,standardTx);
  using(var q=standardDb.CreateCommand()){q.Transaction=standardTx;q.CommandText="SELECT mode FROM firm_compliance_policy WHERE id=1";check((string?)q.ExecuteScalar()=="Standard","direct work candidate preserves Standard policy evidence");}
  standardTx.Commit();
  DirectWorkLedgerMigrationCandidate.Apply(standardDb);
  using(var verify=standardDb.CreateCommand()){verify.CommandText="SELECT mode FROM firm_compliance_policy WHERE id=1";check((string?)verify.ExecuteScalar()=="Standard","common work ledger preserves Standard policy");}
  standardDb.Close();
  check(standard.Login("admin",pw)&&standard.ReadFirmComplianceMode()=="Standard"&&standard.ReadFirmComplianceStatus()==("Standard",52,"Explicit initial company policy"),"migrated explicit Standard policy remains effective through application services");
  var standardClient=standard.SaveClient(new Client(0,"","Business / Company","Synthetic Standard Client","","","","","","","","","","","Active"));
  var standardProposal=standard.CreateProposal(new(standardClient,"Synthetic Standard","Site","Scope",100m));
  var screened=standard.RecordProposalConflictReview(standardProposal,1,null,new ConflictReviewInput("Test City","No","No","No","No","Synthetic reviewed facts"),true);
  check(screened.Disposition=="Clear"&&!string.IsNullOrEmpty(standard.RecordProposalIssued(standardProposal,1)),"migrated Standard still permits explicitly reviewed no-known-conflict proposal without jurisdiction registry");
  standard.Logout();
 }
}
