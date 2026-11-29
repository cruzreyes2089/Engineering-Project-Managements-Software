using System.Security.Cryptography;
using PracticeManager.Core;
using PracticeManager.Persistence;
internal static class InstalledSchema53Tests
{
 internal static void Run(string parent,string pw,Action<bool,string> check)
 {
  if(!OperatingSystem.IsWindows())return;
  var profile=Directory.CreateDirectory(Path.Combine(parent,"q53")).FullName;
  var projects=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(profile,"Projects"));
  var backups=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(profile,"Backups"));
  var adminRoot=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(profile,"Administration"));
  var program=InstalledProgramBoundary.InitializeNewInstallation(profile);
  var opened=ProductionWorkspaceStartupCandidate.CreateNew(profile,projects,backups);
  var owner=opened.Service;owner.Bootstrap("Synthetic upgrade practice","owner",pw,"CL");
  check(owner.Login("owner",pw),"installed schema-47 synthetic owner authenticated");
  var employeeRole=owner.ReadStaffRoles().Single(x=>x.Name=="Engineer");owner.SetStaffGrant(employeeRole.Id,"Work.Own",true,false);
  var user=owner.CreateStaffAccount("upgrade-worker",employeeRole.Id,"Synthetic-upgrade-temp-0001");
  var employee=owner.CreateEmployee(new("Synthetic","Engineer","","",true),user);
  var client=owner.SaveClient(new Client(0,"","Business / Company","Synthetic Client","","","","","","","","","","","Active"));
  var settings=owner.ReadConfiguredFolderPreferences();
  settings=owner.SaveConfiguredFolderPreferences(settings.Revision,true,ProjectFolderTemplate.Defaults);
  settings=owner.SaveAdministrativeFolderSettings(settings.Revision,adminRoot,true);
  var proposal=owner.CreateProposal(new(client,"Existing project","Site","Scope",1200m));
  var adminPath=owner.ProvisionAdministrativeFolder("Proposal",proposal)!;
  var hash=ConflictReviewTests.Issue(owner,proposal,1);
  var project=owner.RecordProposalDecision(proposal,hash,true,"Synthetic accepted").ProjectId!.Value;
  var agreement=owner.RecordSignedAgreement(project,hash,"test.pdf","%PDF-1.7\nSynthetic signed agreement\n%%EOF"u8.ToArray(),"Reviewed",true);
  ConflictReviewTests.Clear(owner,project);
  check(owner.AuthorizeProjectStart(project,hash,agreement.Id,agreement.PdfHash,true,"Synthetic authorization")=="Active","existing fixture project authorized");
  owner.ProvisionConfiguredFoldersAfterStart(project);
  var originalFolder=owner.ReadConfiguredProjectFolder(project);
  owner.Logout();
  var layout=ProductionStorageBoundary.Review(profile,projects,backups);
  string Hash(string path){using var s=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();}
  var before=Hash(layout.DatabasePath);
  var prepared=ProductionWorkspaceStartupCandidate.PrepareClosedUpgrade(profile,before);
  check(prepared.SourceSchema==47&&prepared.TargetSchema==53&&Hash(prepared.RollbackPath)==before&&Hash(layout.DatabasePath)==before,"legacy installed-layout exact rollback and staging succeed");
  // Reject modified staged bytes, and verify that refusal preserves the old DB.
  using(var stream=new FileStream(prepared.StagedPath,FileMode.Append,FileAccess.Write,FileShare.None)){stream.WriteByte(0);stream.Flush(true);}
  try{ProductionWorkspaceStartupCandidate.PromoteClosedUpgradeFixture(profile,prepared);throw new Exception("FAIL: tampered staged copy promoted");}
  catch(InvalidOperationException){check(Hash(layout.DatabasePath)==before,"tampered staged copy refused before replacement");}
  using(var stream=new FileStream(prepared.StagedPath,FileMode.Open,FileAccess.Write,FileShare.None)){stream.SetLength(stream.Length-1);stream.Flush(true);}
  check(Hash(prepared.StagedPath)==prepared.TargetHash,"fixture staged bytes restored exactly");
  using(var lease=program.AcquireExistingLease())
  {
   try{ProductionWorkspaceStartupCandidate.PromoteClosedUpgradeFixture(profile,prepared);throw new Exception("FAIL: replacement during held program lease");}
   catch(IOException){check(Hash(layout.DatabasePath)==before,"database replacement refuses held program lease");}
  }
  ProductionWorkspaceStartupCandidate.PromoteClosedUpgradeFixture(profile,prepared);
  check(Hash(layout.DatabasePath)==prepared.TargetHash&&Hash(prepared.RollbackPath)==before&&Directory.EnumerateFiles(layout.DataRoot,"upgrade-original-*.db").Select(Hash).Single()==before,"same-volume atomic fixture promotion retains both exact rollback copies");
  try{ProductionWorkspaceStartupCandidate.Reopen(profile);throw new Exception("FAIL: ordinary startup accepted unqualified upgraded schema");}catch(ArgumentException){check(true,"ordinary startup retains hold on upgraded schema");}
  var upgraded=LocalPractice.OpenQualifiedUpgradeFixture(layout,opened.Identity);
  check(upgraded.Login("owner",pw)&&upgraded.SupportsProposalIntake&&upgraded.SupportsDirectWork&&upgraded.ReadFirmComplianceMode()=="Enhanced","qualified installed-layout runtime supports both workflows and legacy policy");
  check(upgraded.ReadConfiguredProjectFolder(project)==originalFolder&&upgraded.ReadAdministrativeFolder("Project",project)==adminPath&&upgraded.ReadConfiguredFolderPreferences().Revision==settings.Revision,"qualified runtime retains both folder locations and settings");
  var minimal=upgraded.CreateProposalIntakeCandidate(new(client,"New minimal proposal"));
  var minimalPath=upgraded.ProvisionAdministrativeFolder("Proposal",minimal,true)!;
  check(upgraded.SearchProposals().Single(x=>x.Id==minimal).Fee==null&&AdministrativeFolderPolicy.ProjectSubfolders.All(x=>Directory.Exists(Path.Combine(minimalPath,x))),"qualified runtime creates minimal proposal with full administrative directory");
  var pdf="%PDF-1.7\nSynthetic external issued document\n%%EOF"u8.ToArray();
  var document=upgraded.RegisterIssuedProposalPdf(proposal,1,hash,"original.pdf",pdf,true);
  var day=DateOnly.FromDateTime(DateTime.Today);
  var worker=LocalPractice.OpenQualifiedUpgradeFixture(layout,opened.Identity);
  try{upgraded.GrantDirectWorkCandidate(project,employee,null,day,null,"Synthetic premature access");throw new Exception("FAIL: access before required password change");}catch(ArgumentException){check(true,"qualified employee must change temporary password before project access");}
  check(worker.ChangeRequiredPassword("upgrade-worker","Synthetic-upgrade-temp-0001","Synthetic-upgrade-password-0001")&&worker.Login("upgrade-worker","Synthetic-upgrade-password-0001"),"qualified installed-layout employee authenticated");
  var access=upgraded.GrantDirectWorkCandidate(project,employee,null,day,null,"Synthetic access");
  var actual=worker.SubmitDirectTimeCandidate(new(Guid.NewGuid(),access,"Structural design",day,90,"Synthetic direct time"));
  check(worker.ReadMySubmissions(day,day).Single().IsDirectActivity&&upgraded.ReviewWork(actual,true,"Synthetic approved")=="Approved","qualified workspace records and reviews direct time without tasks");
  worker.Logout();
  var managed=upgraded.CreateManagedBackup();
  var restored=upgraded.VerifyManagedBackup(managed.FileName);
  check(restored.Projects==1&&restored.Clients==1&&restored.Documents>=2&&restored.WorkflowPreferencesPath!=null,"qualified schema-53 managed backup and isolated restoration retain documents and preferences");
  check(upgraded.RetrieveExternalProposalPdf(proposal,document.Id,document.Sha256).SequenceEqual(pdf)&&upgraded.ReadWorkReview(day,day,false).Any(x=>x.Id==actual),"qualified recovery does not alter active documents or time ledger");
  upgraded.Logout();
  check(Hash(prepared.RollbackPath)==before,"original exact rollback remains unchanged after qualified runtime use");
 }
}
