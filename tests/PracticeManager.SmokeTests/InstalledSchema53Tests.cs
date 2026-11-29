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
  using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
  var spki=key.ExportSubjectPublicKeyInfo();var pin=Convert.ToHexString(SHA256.HashData(spki)).ToLowerInvariant();
  var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
  var release=new InstallerReleaseEvidence.Evidence(new(InstallerCoordinatorCandidate.Operation.Upgrade,new string('a',64),new string('b',64),new string('c',64)),new string('d',40),new string('e',64),new string('f',64),now-60,now+3600);
  var binding=new InstallerSchema53Approval.Binding("CRC-Schema53-ClosedRecovery-v1",opened.Identity,release.Commit,release.Plan.PreviousVersion!,release.Plan.Version,release.PackageSha256,release.CoordinatorSha256,release.Plan.UninstallerSha256,47,53,before,new FileInfo(layout.DatabasePath).Length,now-30,now+1800);
  InstallerSchema53Approval.Evidence Sign(InstallerSchema53Approval.Binding value)
  {
   var document=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(value);
   return new(document,key.SignData(document,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation),spki);
  }
  var approval=Sign(binding);
  void Refuse(Action action,string label){try{action();throw new Exception("FAIL: "+label);}catch(ArgumentException){check(true,label);}}
  check(InstallerSchema53Approval.VerifyForRelease(approval,pin,release,opened.Identity,47,DateTimeOffset.UtcNow)==binding,"independent recovery signature binds exact closed source and release");
  Refuse(()=>InstallerSchema53Approval.VerifyForRelease(approval,new string('0',64),release,opened.Identity,47,DateTimeOffset.UtcNow),"wrong independent recovery key refused");
  Refuse(()=>InstallerSchema53Approval.VerifyForRelease(approval,pin,release,opened.Identity,50,DateTimeOffset.UtcNow),"wrong migration source schema refused");
  Refuse(()=>InstallerSchema53Approval.VerifyForRelease(approval,pin,release,Guid.NewGuid().ToString("N"),47,DateTimeOffset.UtcNow),"wrong workspace identity refused");
  Refuse(()=>InstallerSchema53Approval.VerifyForRelease(approval,pin,release,opened.Identity,47,DateTimeOffset.FromUnixTimeSeconds(now+1800)),"expired independent approval refused");
  Refuse(()=>InstallerSchema53Approval.VerifyForRelease(Sign(binding with{Inventory=new string('9',64)}),pin,release,opened.Identity,47,DateTimeOffset.UtcNow),"different release inventory refused even with valid signature");
  var modified=approval.Document.ToArray();modified[0]^=1;
  Refuse(()=>InstallerSchema53Approval.Verify(approval with{Document=modified},pin),"tampered independent approval refused");
  File.WriteAllBytes(Path.Combine(backups,"schema53-recovery.json"),approval.Document);File.WriteAllBytes(Path.Combine(backups,"schema53-recovery.sig"),approval.Signature);File.WriteAllBytes(Path.Combine(backups,"schema53-recovery.spki"),approval.Spki);
  // Exercise the actual signed preparation and commit implementation, with
  // an ephemeral synthetic key and no release dispatch or Windows registration.
  using(var lease=program.AcquireExistingLease())
  {
   using var reviewed=ProductionWorkspaceStartupCandidate.AcquireSchema53Upgrade(profile,release,47,pin);
   check(reviewed is IInstallerWorkspaceCommit&&Hash(layout.DatabasePath)==before,"signed preparation retains original before explicit commit");
   ((IInstallerWorkspaceCommit)reviewed).PromoteAndVerify();
  }
  var activationPath=Path.Combine(layout.DataRoot,InstallerSchema53Approval.ActivationName);
  var activation=System.Text.Json.JsonSerializer.Deserialize<InstallerSchema53Approval.Activation>(File.ReadAllBytes(activationPath))!;
  check(Hash(layout.DatabasePath)==activation.TargetSha256&&Hash(prepared.RollbackPath)==before&&Directory.EnumerateFiles(layout.DataRoot,"upgrade-original-*.db").Select(Hash).Single()==before,"same-directory signed fixture promotion retains both exact rollback copies");
  var launch=new InstalledReleaseAuthorization.Binding(release.Commit,release.Plan.Version,new string('1',64),"Unsigned",release.Plan.UninstallerSha256,"Unsigned");
  InstallerSchema53Approval.VerifyActivation(layout.DataRoot,opened.Identity,pin,launch);
  Refuse(()=>InstallerSchema53Approval.VerifyActivation(layout.DataRoot,opened.Identity,pin,launch with{Inventory=new string('9',64)}),"activation refuses different installed launch inventory");
  try{ProductionWorkspaceStartupCandidate.Reopen(profile);throw new Exception("FAIL: ordinary startup accepted unqualified upgraded schema");}catch(ArgumentException){check(true,"ordinary startup retains hold on upgraded schema");}
  var upgraded=LocalPractice.OpenQualifiedUpgradeFixture(layout,opened.Identity);
  check(upgraded.Login("owner",pw)&&upgraded.SupportsProposalIntake&&upgraded.SupportsDirectWork&&upgraded.ReadFirmComplianceMode()=="Enhanced","qualified installed-layout runtime supports both workflows and legacy policy");
  check(!upgraded.SupportsPersistentWeeklyDrafts&&!upgraded.SupportsDirectExpenses,"installed schema-53 does not expose schema-54 desktop candidate controls");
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
  var source53=Hash(layout.DatabasePath);
  using(var held=program.AcquireExistingLease())
  {
   try{ProductionWorkspaceStartupCandidate.PrepareClosedSchema54Rehearsal(profile,source53);throw new Exception("FAIL: rehearsal during held program lease");}
   catch(IOException){check(Hash(layout.DatabasePath)==source53,"schema-54 rehearsal refuses concurrent program lease");}
  }
  Refuse(()=>ProductionWorkspaceStartupCandidate.PrepareClosedSchema54Rehearsal(profile,new string('0',64)),"schema-54 rehearsal refuses mismatched closed source hash");
  var detached=ProductionWorkspaceStartupCandidate.PrepareClosedSchema54Rehearsal(profile,source53);
  check(detached.SourceSchema==53&&detached.TargetSchema==54&&detached.Workspace==opened.Identity&&Hash(detached.RollbackPath)==source53&&Hash(layout.DatabasePath)==source53&&Hash(detached.StagedPath)==detached.TargetHash,"closed schema-54 rehearsal preserves active database and exact rollback");
  using(var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=detached.StagedPath,Mode=Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly,ForeignKeys=true,Pooling=false}.ToString()))
  {
   db.Open();using var tx=db.BeginTransaction(deferred:true);
   DirectExpenseMigrationCandidate.Verify(db,tx,ProductionWorkspaceIdentityCandidate.RecoveryApplicationId);
   Refuse(()=>DirectExpenseMigrationCandidate.Verify(db,tx),"detached recovery identity cannot use disposable service verification");
   using var q=db.CreateCommand();q.Transaction=tx;q.CommandText="SELECT count(*) FROM direct_work_common_ledger WHERE submission_id="+actual+" AND minutes=90 AND review_state='Approved'";
   check(Convert.ToInt64(q.ExecuteScalar())==1,"detached schema-54 preserves original approved direct time");
   q.CommandText="SELECT count(*) FROM weekly_time_drafts";check(Convert.ToInt64(q.ExecuteScalar())==0,"detached schema-54 initializes empty private draft storage");
  }
  Refuse(()=>ProductionWorkspaceStartupCandidate.PromoteClosedUpgradeFixture(profile,detached),"legacy promotion cannot install detached schema-54 rehearsal");
  check(Hash(layout.DatabasePath)==source53&&Hash(detached.RollbackPath)==source53,"refused promotion leaves both source and rollback intact");
  var unchanged=LocalPractice.OpenQualifiedUpgradeFixture(layout,opened.Identity);
  check(unchanged.Login("owner",pw)&&unchanged.ReadWorkReview(day,day,false).Any(x=>x.Id==actual)&&unchanged.ReadConfiguredProjectFolder(project)==originalFolder,"original schema-53 remains usable with project and work history");
  unchanged.Logout();
  check(Hash(prepared.RollbackPath)==before,"original exact rollback remains unchanged after qualified runtime use");
  foreach(var mode in new[]{"Standard","Enhanced"})
  {
   var freshProfile=Directory.CreateDirectory(Path.Combine(parent,mode=="Standard"?"fs53":"fe53")).FullName;
   var freshProjects=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(freshProfile,"Projects"));
   var freshBackups=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(freshProfile,"Backups"));
   var freshAdmin=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(freshProfile,"Administration"));
   _=InstalledProgramBoundary.InitializeNewInstallation(freshProfile);
   var fresh=ProductionWorkspaceStartupCandidate.CreateNew(freshProfile,freshProjects,freshBackups,launch);
   check(!fresh.Service.IsInitialized()&&fresh.Service.SupportsProposalIntake&&fresh.Service.SupportsDirectWork,"fresh schema-53 supports agreed workflows before company setup");
   Refuse(()=>fresh.Service.Bootstrap("Synthetic","owner",pw,"CL"),"fresh workspace requires explicit compliance selection");
   Refuse(()=>fresh.Service.BootstrapConfiguredFirm("Synthetic","owner",pw,"CL","Unknown"),"fresh workspace rejects invalid compliance selection");
   check(!fresh.Service.IsInitialized(),"invalid setup leaves company uninitialized");
   fresh.Service.BootstrapConfiguredFirm("Synthetic "+mode,"owner",pw,"CL",mode);
   check(fresh.Service.Login("owner",pw)&&fresh.Service.ReadFirmComplianceStatus()==(mode,53,"Explicit initial company policy"),"fresh setup preserves selected "+mode+" policy and schema 53");
   var fClient=fresh.Service.SaveClient(new Client(0,"","Business / Company","Synthetic Client","","","","","","","","","","","Active"));
   var fSettings=fresh.Service.ReadConfiguredFolderPreferences();
   fresh.Service.SaveAdministrativeFolderSettings(fSettings.Revision,freshAdmin,true);
   var fProposal=fresh.Service.CreateProposalIntakeCandidate(new(fClient,"Minimal proposal"));
   var fFolder=fresh.Service.ProvisionAdministrativeFolder("Proposal",fProposal,true)!;
   check(AdministrativeFolderPolicy.ProjectSubfolders.All(x=>Directory.Exists(Path.Combine(fFolder,x))),"fresh proposal creates approved administrative folder structure");
   var fReceipt=fresh.Service.CreateManagedBackup();var fRestored=fresh.Service.VerifyManagedBackup(fReceipt.FileName);
   check(fRestored.Clients==1&&fRestored.Projects==0&&fRestored.WorkflowPreferencesPath!=null,"fresh schema-53 managed recovery verifies "+mode+" policy");
   fresh.Service.Logout();
   var reopened=ProductionWorkspaceStartupCandidate.ReopenAuthorizedInstalled(freshProfile,launch);
   check(reopened.Identity==fresh.Identity&&reopened.Service.Login("owner",pw)&&reopened.Service.ReadFirmComplianceMode()==mode&&reopened.Service.ReadAdministrativeFolder("Proposal",fProposal)==fFolder,"fresh origin reopens exact company and settings");
   reopened.Service.Logout();
   Refuse(()=>ProductionWorkspaceStartupCandidate.ReopenAuthorizedInstalled(freshProfile,launch with{Inventory=new string('9',64)}),"fresh origin rejects mismatched release");
   Refuse(()=>ProductionWorkspaceStartupCandidate.Reopen(freshProfile),"legacy startup cannot open fresh schema-53");
   Refuse(()=>ProductionWorkspaceStartupCandidate.CreateNew(freshProfile,freshProjects,freshBackups,launch),"fresh setup never overwrites an existing workspace");
  }
 }
}
