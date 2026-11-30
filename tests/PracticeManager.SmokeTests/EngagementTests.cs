using Microsoft.Data.Sqlite;
using PracticeManager.Core;
using PracticeManager.Persistence;
internal static class EngagementTests
{
 public static async Task Run(string path,string pw,Action<bool,string> check)
 {
  var s=new LocalPractice(path);s.Bootstrap("Synthetic Engagement Firm","admin",pw,"CL");
  void Denied(Action action,string label){try{action();}catch(UnauthorizedAccessException){check(true,label);return;}throw new Exception("FAIL: "+label);}
  void Invalid(Action action,string label){try{action();}catch(ArgumentException){check(true,label);return;}throw new Exception("FAIL: "+label);}
  void Sql(string sql){using var c=new SqliteConnection($"Data Source={path}");c.Open();using var q=c.CreateCommand();q.CommandText=sql;q.ExecuteNonQuery();}
  Denied(()=>s.SearchProposals(),"engagement list requires authentication");
  Denied(()=>s.ReadClientCount(),"dashboard client count requires authentication");
  check(s.Login("admin",pw)&&s.Can("Engagements.Edit"),"engagement admin grants");
  var client=s.SaveClient(new Client(0,"","Business / Company","Synthetic Client","","","","","","","","","","","Active"));
  var input=new ProposalInput(client,"Synthetic design","Synthetic site","Synthetic structural scope",1200m);
  Invalid(()=>s.CreateProposal(input with{Fee=1.001m}),"proposal rejects fractional cents");
  Invalid(()=>s.CreateProposal(input with{ClientId=999}),"proposal rejects missing client");
  var yearPrefix=DateTime.Today.ToString("yy",System.Globalization.CultureInfo.InvariantCulture)+"-";
  var id=s.CreateProposal(input);var d=s.SearchProposals().Single();
  check(d.Id==id&&d.State=="Draft"&&d.Number==yearPrefix+"0001"&&d.Revision==1,"proposal draft persisted");
  s.EditProposal(id,d.Revision,input with{Fee=1300m});d=s.SearchProposals().Single();
  Invalid(()=>s.EditProposal(id,1,input),"stale draft revision denied");
  check(d.Revision==2&&d.Fee==1300m,"draft edit increments revision");
  check(s.RecordProposalDecision(id,"not issued",true,"synthetic note").Outcome=="IssuedProposalRequired","acceptance requires issued snapshot");
  Invalid(()=>s.RecordProposalIssued(id,1),"issue rejects stale draft");
  Invalid(()=>s.PrepareProposalReviewDocx(id,2,null),"proposal document requires current conflict screening");
  s.RecordJurisdictionPolicy("Synthetic jurisdiction",null,"EligibleForScreening","Synthetic",true);
  s.RecordProposalConflictReview(id,2,null,new("Synthetic jurisdiction","No","No","No","No","Synthetic"),true);
  var draftReview=s.PrepareProposalReviewDocx(id,2,null);
  var hash=s.RecordProposalIssued(id,2);
  var review=s.PrepareProposalReviewDocx(id,2,hash);
  check(review.Id==s.PrepareProposalReviewDocx(id,2,hash).Id&&review.Bytes.SequenceEqual(s.PrepareProposalReviewDocx(id,2,hash).Bytes),"generated proposal document retained and repeatable");
  check(review.Id==draftReview.Id&&s.ReadProposalReviewDocuments(id).Single().Id==review.Id,"issued snapshot reuses exact screened review copy");
  check(s.RetrieveProposalReviewDocument(id,review.Id,review.Sha256).Bytes.SequenceEqual(review.Bytes),"registered proposal document exact retrieval");
  Invalid(()=>s.RetrieveProposalReviewDocument(id,review.Id,"wrong"),"wrong registered document hash denied");
  var content=ReviewDocxTests.Text(review.Bytes);
  check(content.Contains("1300.00 USD")&&content.Contains("Synthetic structural scope")&&content.Contains("NOT FOR ISSUE")&&content.Contains(hash),"proposal review document matches frozen source");
  Invalid(()=>s.PrepareProposalReviewDocx(id,2,"wrong"),"wrong proposal snapshot blocks document");
  check(hash.Length==64&&s.ReadIssuedProposalSnapshot(id).Contains("130000"),"issue stores frozen cents and hash");
  Invalid(()=>s.EditProposal(id,2,input),"issued proposal cannot edit");
  check(s.RecordProposalDecision(id,"wrong hash",true,"synthetic note").Outcome=="SnapshotMismatch","decision requires exact hash");
  var peer=new LocalPractice(path);check(peer.Login("admin",pw),"second engagement session");
  var results=await Task.WhenAll(Task.Run(()=>s.RecordProposalDecision(id,hash,true,"Synthetic acceptance")),Task.Run(()=>peer.RecordProposalDecision(id,hash,true,"Synthetic acceptance")));
  check(results.Count(x=>x.Outcome=="Accepted")==1&&results.Count(x=>x.Outcome=="AlreadyAccepted")==1&&results.Select(x=>x.ProjectId).Distinct().Count()==1,"concurrent acceptance creates one project");
  var project=s.SearchPendingProjects().Single();check(project.Number==yearPrefix+"0001","independent annual project sequence starts at one");check(project.State=="Pending"&&project.SetupState=="NotStarted"&&project.ProposalId==id,"acceptance never authorizes start");
  check(s.ReadClientCount()==1&&s.ReadProjectDashboardCounts()==(1L,0L),"dashboard counts actual pending project and client");
  check(project.ReportLabel==project.Number+" — "+project.Title+" — "+project.ClientName+" ("+project.State+")","report project selector retains number and title");
  check(s.SearchPendingProjects("Synthetic site","Pending").Single().Id==project.Id&&s.SearchPendingProjects("Synthetic site","Active").Count==0,"project site and status filters intersect");
  check(s.SearchPendingProjects("No matching site").Count==0&&s.SearchPendingProjects(project.Number).Single().Id==project.Id,"project search matches number and empty results correctly");
  check(s.SearchProposals("Synthetic site").Single().Id==id,"proposal search includes site");
  Invalid(()=>s.SearchPendingProjects("","Unknown"),"invalid project state filter denied");
  check(s.RecordProposalDecision(id,hash,false,"Synthetic rejection").Outcome=="DecisionAlreadyRecorded","accepted proposal cannot reject");
  var rejected=s.CreateProposal(input);check(s.SearchProposals().Single(x=>x.Id==rejected).Number==yearPrefix+"0002","proposal increments independently");var rh=ConflictReviewTests.Issue(s,rejected,1);
  Invalid(()=>s.RetrieveProposalReviewDocument(rejected,review.Id,review.Sha256),"cross-proposal review retrieval denied");
  check(s.RecordProposalDecision(rejected,rh,false,"Synthetic rejection").Outcome=="Rejected"&&s.SearchPendingProjects().Count==1,"rejection creates no project");
  var failure=s.CreateProposal(input);var fh=ConflictReviewTests.Issue(s,failure,1);
  Sql("CREATE TRIGGER test_abort_project BEFORE INSERT ON projects BEGIN SELECT RAISE(ABORT,'synthetic failure'); END");
  try{s.RecordProposalDecision(failure,fh,true,"Synthetic acceptance");throw new Exception("FAIL: rollback injection");}catch(SqliteException){check(true,"injected project write failure");}
  check(s.SearchProposals().Single(x=>x.Id==failure).State=="Issued"&&s.SearchPendingProjects().Count==1,"acceptance rolls back completely");
  Sql("DROP TRIGGER test_abort_project");
  check(s.RecordProposalDecision(failure,fh,true,"Synthetic acceptance").ProjectNumber==yearPrefix+"0002","rollback preserves project sequence");
  // Exercise deterministic year rollover without changing the OS clock
  // or storing fake business records. Roll back all test-only reservations.
  using(var annualDb=new SqliteConnection($"Data Source={path};Foreign Keys=True"))
  {
   annualDb.Open();using var annualTx=annualDb.BeginTransaction(deferred:false);
   var y=DateTime.Today.Year;var prior=y==2000?2002:2000;var next=prior+1;
   string prefix(int v)=>(v%100).ToString("D2",System.Globalization.CultureInfo.InvariantCulture)+"-";
   string N(string kind,int year)=>LocalPractice.NextAnnualEngagementNumber(annualDb,annualTx,kind,year);
   check(N("Proposal",prior)==prefix(prior)+"0001"&&N("Proposal",prior)==prefix(prior)+"0002","annual proposal counter increments");
   check(N("Project",prior)==prefix(prior)+"0001","annual project counter independent");
   check(N("Proposal",next)==prefix(next)+"0001"&&N("Project",next)==prefix(next)+"0001","both sequences restart each year");
   check(N("Proposal",prior)==prefix(prior)+"0003","prior year counter is retained");
   using(var limit=annualDb.CreateCommand()){limit.Transaction=annualTx;limit.CommandText="UPDATE sequences SET next_value=10000 WHERE name=$key";limit.Parameters.AddWithValue("$key","Proposal:"+next);limit.ExecuteNonQuery();}
   Invalid(()=>N("Proposal",next),"four-digit annual limit fails explicitly without duplicates");
   annualTx.Rollback();
  }
  Sql("UPDATE role_permissions SET allowed=0 WHERE permission_code='Engagements.Accept'");
  Denied(()=>s.RecordProposalDecision(id,hash,true,"Synthetic"),"revoked decision grant enforced");
  Sql("UPDATE role_permissions SET allowed=0 WHERE permission_code='Projects.View'");
  Denied(()=>s.SearchPendingProjects(),"project permission enforced");
  Denied(()=>s.ReadProjectDashboardCounts(),"dashboard project counts respect project grant");
  Sql("UPDATE role_permissions SET allowed=1 WHERE permission_code='Projects.View'");
  var reopened=new LocalPractice(path);check(reopened.Login("admin",pw)&&reopened.SearchPendingProjects().Count==2&&!reopened.Can("Engagements.Accept"),"history and revocation retained on restart");
 }
}
