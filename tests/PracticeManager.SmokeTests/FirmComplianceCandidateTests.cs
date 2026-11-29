using Microsoft.Data.Sqlite;
using PracticeManager.Core;
using PracticeManager.Persistence;
internal static class FirmComplianceCandidateTests
{
 public static void Run(string standardPath,string enhancedPath,string pw,Action<bool,string> check)
 {
  void Invalid(Action action,string label){try{action();}catch(ArgumentException){check(true,label);return;}throw new Exception("FAIL: "+label);}
  LocalPractice Create(string path,string mode){var s=new LocalPractice(path);s.Bootstrap("Synthetic policy firm","admin",pw,"CL");check(s.Login("admin",pw),"firm policy login");check(s.ReadFirmComplianceMode()=="Enhanced"&&s.ReadFirmComplianceStatus()==("Enhanced",47,"Legacy default — no explicit mode selection stored"),"legacy default is identified, not misrepresented as explicit Enhanced selection");s.QualifyInitialFirmComplianceMode(mode,true);check(s.ReadFirmComplianceMode()==mode&&s.ReadFirmComplianceStatus()==(mode,50,"Explicit initial company policy"),"explicit initial firm policy and provenance");return s;}
  var standard=Create(standardPath,"Standard");var enhanced=Create(enhancedPath,"Enhanced");
  long Client(LocalPractice s)=>s.SaveClient(new Client(0,"","Business / Company","Synthetic Client","","","","","","","","","","","Active"));
  var client=Client(standard);var other=Client(enhanced);var input=new ConflictReviewInput("Test City","No","No","No","No","Manager reviewed actual facts and no known conflict.");
  var draft=standard.CreateProposal(new(client,"Synthetic","Address","Scope",100m));
  Invalid(()=>standard.RecordProposalIssued(draft,1),"standard cannot issue unreviewed proposal");
  var hold=standard.RecordProposalConflictReview(draft,1,null,input with{OtherConflict="Unknown"},true);
  Invalid(()=>standard.RecordProposalIssued(draft,1),"standard unknown blocks issue");
  var clear=standard.RecordProposalConflictReview(draft,1,hold.Id,input,true);
  check(clear.Disposition=="Clear"&&standard.ReadProposalConflictHistory(draft).First().Disposition=="Clear","standard no prior jurisdiction registry needed");
  var hash=standard.RecordProposalIssued(draft,1);
  var project=standard.RecordProposalDecision(draft,hash,true,"Synthetic acceptance").ProjectId!.Value;
  var agreement=standard.RecordSignedAgreement(project,hash,"test.pdf","%PDF-1.7\nSynthetic\n%%EOF"u8.ToArray(),"Reviewed",true);
  string Start()=>standard.AuthorizeProjectStart(project,hash,agreement.Id,agreement.PdfHash,true,"Synthetic start");
  check(Start()=="ConflictReviewRequired","standard does not silently start without project review");
  var quick=standard.ReadInitialScreeningConfirmation(project)!;check(quick!=null&&quick.PolicyEventId==null,"standard carries forward prior screening without artificial policy event");
  check(standard.ConfirmInitialProjectScreening(project,quick!,true)=="Clear"&&Start()=="Active","standard project confirmation and agreement permit start");
  var review=standard.ReadConflictHistory(project).First();
  var policy=standard.RecordJurisdictionPolicy("Test City",null,"Restricted","Synthetic restriction",true);
  check(standard.ReadProjectConflictStatus(project)=="Hold","new jurisdiction restriction invalidates standard clearance");
  var blocked=standard.RecordConflictReview(project,review.Id,input,true);
  check(blocked.Disposition=="Hold","standard cannot waive explicit restricted policy");
  standard.RecordJurisdictionPolicy("Test City",policy.Id,"EligibleForScreening","Synthetic reconsideration",true);
  check(standard.ReadProjectConflictStatus(project)=="Hold","new eligible policy does not revive stale standard review");
  check(standard.RecordConflictReview(project,blocked.Id,input,true).Disposition=="Clear","fresh standard review after policy change");
  Invalid(()=>standard.QualifyInitialFirmComplianceMode("Enhanced",true),"established policy cannot silently change");
  var enhancedDraft=enhanced.CreateProposal(new(other,"Synthetic","Address","Scope",100m));
  check(enhanced.RecordProposalConflictReview(enhancedDraft,1,null,input,true).Disposition=="Hold","enhanced still requires registered jurisdiction");
  Invalid(()=>enhanced.RecordProposalIssued(enhancedDraft,1),"enhanced rule preserved at issue");
  using var connection=new SqliteConnection($"Data Source={standardPath};Foreign Keys=True");connection.Open();
  using var command=connection.CreateCommand();command.CommandText="UPDATE firm_compliance_policy SET mode='Enhanced'";
  try{command.ExecuteNonQuery();throw new Exception("FAIL: mutable firm policy");}catch(SqliteException){check(true,"SQL prohibits silent policy mutation");}
 }
}
