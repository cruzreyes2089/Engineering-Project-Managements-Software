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
  var standard=new LocalPractice(standardPath);standard.Bootstrap("Synthetic Standard migration firm","admin",pw,"CL");check(standard.Login("admin",pw),"standard direct migration fixture login");
  standard.QualifyInitialFirmComplianceMode("Standard",true);standard.Logout();
  using var standardDb=new SqliteConnection($"Data Source={standardPath};Foreign Keys=True;Pooling=False");standardDb.Open();
  using var standardTx=standardDb.BeginTransaction(deferred:false);
  _=DirectWorkTargetMigrationCandidate.Apply(standardDb,standardTx);
  using(var q=standardDb.CreateCommand()){q.Transaction=standardTx;q.CommandText="SELECT mode FROM firm_compliance_policy WHERE id=1";check((string?)q.ExecuteScalar()=="Standard","direct work candidate preserves Standard policy evidence");}
  standardTx.Commit();
 }
}
