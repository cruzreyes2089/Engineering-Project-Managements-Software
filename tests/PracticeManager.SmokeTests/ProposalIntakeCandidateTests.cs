using Microsoft.Data.Sqlite;
using PracticeManager.Core;
using PracticeManager.Persistence;
internal static class ProposalIntakeCandidateTests
{
 public static void Run(string path,string pw,Action<bool,string> check)
 {
  var s=new LocalPractice(path);s.Bootstrap("Synthetic intake firm","admin",pw,"CL");check(s.Login("admin",pw),"proposal intake synthetic login");
  var client=s.SaveClient(new Client(0,"","Business / Company","Synthetic Client","","","","","","","","","","","Active"));
  var old=s.CreateProposal(new(client,"Existing proposal","Site","Scope",1200m));var firstHash=ConflictReviewTests.Issue(s,old,1);
  var firstSnapshot=s.ReadIssuedProposalSnapshot(old);
  s.Logout();
  using(var c=new SqliteConnection($"Data Source={path};Foreign Keys=True;Pooling=False"))
  {
   c.Open();using(var t=c.BeginTransaction(deferred:false)){DirectWorkTargetMigrationCandidate.Apply(c,t);t.Commit();}
   DirectWorkLedgerMigrationCandidate.Apply(c);
   ProposalIntakeMigrationCandidate.Apply(c);
  }
  check(s.Login("admin",pw)&&s.ReadIssuedProposalSnapshot(old)==firstSnapshot,"proposal migration preserves exact prior issued snapshot");
  void Invalid(Action action,string label){try{action();throw new Exception("FAIL: "+label);}catch(ArgumentException){check(true,label);}}
  var draft=s.CreateProposalIntakeCandidate(new(client,"Minimal intake"));
  var initial=s.ReadProposalIntakeCandidate(draft);
  check(s.SearchProposals().Single(x=>x.Id==draft).Fee==null,"proposal register displays unspecified fee without substituting zero");
  check(initial.Fee==null&&initial.Site==""&&initial.Description==""&&initial.State=="Draft","draft has no invented address, fee or scope");
  Invalid(()=>s.RecordProposalIssued(draft,1),"incomplete proposal cannot issue");
  Invalid(()=>s.CreateProposalIntakeCandidate(new(client,"",Fee:null)),"project name still required");
  Invalid(()=>s.CreateProposalIntakeCandidate(new(999,"Missing client")),"valid client still required");
  s.EditProposalIntakeCandidate(draft,1,new(client,"Minimal intake","Site",null,0m));
  check(s.ReadProposalIntakeCandidate(draft).Fee==0m,"explicit zero fee distinct from unspecified fee");
  Invalid(()=>s.EditProposalIntakeCandidate(draft,1,new(client,"Stale draft")),"stale draft update refused");
  var pdf="%PDF-1.7\nSynthetic external issue\n%%EOF"u8.ToArray();
  Invalid(()=>s.RegisterIssuedProposalPdf(old,1,firstHash,"issue.pdf",pdf,false),"external PDF registration requires confirmation");
  Invalid(()=>s.RegisterIssuedProposalPdf(old,1,"wrong","issue.pdf",pdf,true),"external PDF requires exact issued revision");
  var external=s.RegisterIssuedProposalPdf(old,1,firstHash,"issue.pdf",pdf,true);
  check(s.RegisterIssuedProposalPdf(old,1,firstHash,"issue.pdf",pdf,true)==external&&s.RetrieveExternalProposalPdf(old,external.Id,external.Sha256).SequenceEqual(pdf),"external PDF exact retry and verified retrieval");
  Invalid(()=>s.RetrieveExternalProposalPdf(draft,external.Id,external.Sha256),"other proposal cannot retrieve external PDF");
  Invalid(()=>s.BeginProposalNegotiationCandidate(old,1,"wrong","Synthetic"),"negotiated revision requires exact issued hash");
  check(s.BeginProposalNegotiationCandidate(old,1,firstHash,"Client requested revision")==2,"negotiation opens next draft under original proposal number");
  check(s.ReadExternalProposalDocuments(old).Single()==external&&s.RetrieveExternalProposalPdf(old,external.Id,external.Sha256).SequenceEqual(pdf),"original issued PDF retained during negotiation");
  var archived=s.ReadProposalRevisionHistoryCandidate(old).Single();
  check(archived.Hash==firstHash&&archived.Snapshot==firstSnapshot&&archived.Revision==1,"issued revision retained exactly");
  check(s.RecordProposalDecision(old,firstHash,true,"Synthetic stale acceptance").Outcome=="IssuedProposalRequired","superseded issue cannot be accepted during negotiations");
  s.EditProposalIntakeCandidate(old,2,new(client,"Existing proposal","Site",null,1350m));
  Invalid(()=>s.RecordProposalIssued(old,3),"new revision requires fresh conflict screening");
  var latestHash=ConflictReviewTests.Issue(s,old,3);
  check(latestHash!=firstHash&&s.ReadProposalRevisionHistoryCandidate(old).Single()==archived,"new issue does not overwrite earlier revision");
  check(s.RecordProposalDecision(old,firstHash,true,"Synthetic stale acceptance").Outcome=="SnapshotMismatch","superseded issue cannot create project");
  var accepted=s.RecordProposalDecision(old,latestHash,true,"Synthetic current acceptance");
  check(accepted.Outcome=="Accepted"&&s.SearchPendingProjects().Single().ProposalId==old,"latest accepted revision creates exactly one independent project");
  Invalid(()=>s.BeginProposalNegotiationCandidate(old,3,latestHash,"Already awarded"),"accepted proposal cannot reopen for negotiation");
  using(var c=new SqliteConnection($"Data Source={path};Foreign Keys=True;Pooling=False"))
  {
   c.Open();using var q=c.CreateCommand();q.CommandText="UPDATE proposal_issued_revisions SET reason='changed'";
   try{q.ExecuteNonQuery();throw new Exception("FAIL: archived revision changed");}catch(SqliteException){check(true,"issued revision archive immutable at database level");}
   q.CommandText="DELETE FROM proposal_issued_revisions";
   try{q.ExecuteNonQuery();throw new Exception("FAIL: archived revision deleted");}catch(SqliteException){check(true,"issued revision archive cannot be deleted");}
  }
  s.Logout();
  try{_=new LocalPractice(path);throw new Exception("FAIL: ordinary startup accepted unqualified proposal intake schema");}catch(InvalidOperationException ex) when(ex.Message=="Unsupported schema version."){check(true,"ordinary startup refuses unqualified proposal intake schema");}
 }
}
