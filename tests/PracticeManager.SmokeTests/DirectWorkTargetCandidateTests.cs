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
  worker.Logout();admin.Logout();
  try{_=new LocalPractice(path);throw new Exception("FAIL: ordinary startup must reject unqualified common ledger");}catch(InvalidOperationException){check(true,"ordinary startup rejects isolated common ledger");}
  var standard=new LocalPractice(standardPath);standard.Bootstrap("Synthetic Standard migration firm","admin",pw,"CL");check(standard.Login("admin",pw),"standard direct migration fixture login");
  standard.QualifyInitialFirmComplianceMode("Standard",true);standard.Logout();
  using var standardDb=new SqliteConnection($"Data Source={standardPath};Foreign Keys=True;Pooling=False");standardDb.Open();
  using var standardTx=standardDb.BeginTransaction(deferred:false);
  _=DirectWorkTargetMigrationCandidate.Apply(standardDb,standardTx);
  using(var q=standardDb.CreateCommand()){q.Transaction=standardTx;q.CommandText="SELECT mode FROM firm_compliance_policy WHERE id=1";check((string?)q.ExecuteScalar()=="Standard","direct work candidate preserves Standard policy evidence");}
  standardTx.Commit();
  DirectWorkLedgerMigrationCandidate.Apply(standardDb);
  using(var verify=standardDb.CreateCommand()){verify.CommandText="SELECT mode FROM firm_compliance_policy WHERE id=1";check((string?)verify.ExecuteScalar()=="Standard","common work ledger preserves Standard policy");}
 }
}
