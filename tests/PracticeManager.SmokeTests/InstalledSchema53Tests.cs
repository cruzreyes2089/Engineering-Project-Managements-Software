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
  // Successful sign-in may append security evidence to the original database.
  // Freeze the comparison AFTER the intentional schema-53 usability check.
  var source53AfterLoginCheck=Hash(layout.DatabasePath);
  check(Hash(detached.RollbackPath)==source53,"detached rollback retains pre-reopen source digest");
  check(Hash(prepared.RollbackPath)==before,"original exact rollback remains unchanged after qualified runtime use");
  // A separate configured synthetic workspace exercises the complete schema-54 runtime.
  // No installed launcher or promotion of the existing schema-53 is authorized.
  var q54Profile=Directory.CreateDirectory(Path.Combine(parent,"q54")).FullName;
  var q54Projects=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(q54Profile,"Projects"));
  var q54Backups=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(q54Profile,"Backups"));
  var q54Admin=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(q54Profile,"Administration"));
  var q54Layout=ProductionStorageBoundary.Review(q54Profile,q54Projects,q54Backups);
  var q54Id=ProductionWorkspaceIdentityCandidate.InitializeNewFixture(q54Layout,fresh54:true);
  Refuse(()=>LocalPractice.OpenQualifiedUpgradeFixture(q54Layout,q54Id),"schema-53 qualified opener refuses configured schema-54");
  Refuse(()=>LocalPractice.OpenProductionFixture(q54Layout,q54Id),"ordinary configured opener refuses schema-54");
  var q54=LocalPractice.OpenQualifiedSchema54Fixture(q54Layout,q54Id);
  Refuse(()=>q54.Bootstrap("Synthetic","owner",pw,"QA"),"configured schema-54 requires explicit company policy");
  q54.BootstrapConfiguredFirm("Synthetic configured 54","owner",pw,"QA","Standard",automaticProjectFolders:true);
  check(q54.Login("owner",pw)&&q54.ReadFirmComplianceStatus()==("Standard",54,"Explicit initial company policy")&&q54.SupportsDirectWork&&q54.SupportsProposalIntake&&q54.SupportsDirectExpenses&&q54.SupportsPersistentWeeklyDrafts,"configured schema-54 exposes integrated capabilities and explicit policy");
  check(!q54.IsReleaseBoundSchema54,"isolated schema54 is not release-bound");
  check(!q54.CanTestAccountingConnection()&&!q54.Can("Accounting.WireDraft.Rehearse"),"configured qualification cannot connect to external accounting");
  var q54Settings=q54.SaveAdministrativeFolderSettings(0,q54Admin,true);
  var q54Client=q54.SaveClient(new Client(0,"","Business / Company","Synthetic configured client","","","","","","","","","","","Active"));
  var q54Proposal=q54.CreateProposalIntakeCandidate(new(q54Client,"Synthetic configured project","Synthetic site","Synthetic scope",1200m));
  var q54AdminPath=q54.ProvisionAdministrativeFolder("Proposal",q54Proposal,true)!;
  var q54Facts=new ConflictReviewInput("Synthetic unregistered city","No","No","No","No","Synthetic current facts");
  check(q54.RecordProposalConflictReview(q54Proposal,1,null,q54Facts,true).Disposition=="Clear","Standard proposal screening clears without jurisdiction registration");
  var q54Hash=q54.RecordProposalIssued(q54Proposal,1);
  Refuse(()=>q54.RecordProposalDecision(q54Proposal,q54Hash,true,"No agreement"),"configured schema-54 requires signed acceptance");
  var q54Accepted=q54.AcceptProposalWithAgreement(q54Proposal,q54Hash,"Signed proposal","test.pdf","%PDF-1.7\nSynthetic configured agreement\n%%EOF"u8.ToArray(),"Synthetic review",true);
  var q54Project=q54Accepted.ProjectId!.Value;
  var renamedAdminPath=Path.Combine(Path.GetDirectoryName(q54AdminPath)!,Path.GetFileName(q54AdminPath)+" - Revised address");
  Directory.Move(q54AdminPath,renamedAdminPath);
  check(q54.ReadAdministrativeFolder("Proposal",q54Proposal)==renamedAdminPath&&q54.ReadAdministrativeFolder("Project",q54Project)==renamedAdminPath,"accepted project and original proposal share the same renamed administrative folder");
  q54AdminPath=renamedAdminPath;
  var q54Agreement=q54.ReadProjectHandoff(q54Project).CurrentAgreement!;
  check(q54.ReadConfiguredProjectFolder(q54Project)==null,"no engineering directory before accepted-project provisioning");
  var manualSettings=q54.ReadConfiguredFolderPreferences();
  manualSettings=q54.SaveConfiguredFolderPreferences(manualSettings.Revision,false,ProjectFolderTemplate.Defaults);
  check(q54.ProvisionConfiguredFoldersAfterAcceptance(q54Project)=="Automatic engineering folders are disabled."&&q54.ReadConfiguredProjectFolder(q54Project)==null,"disabled automatic setup does not create engineering folders");
  q54.ProvisionConfiguredFoldersAfterAcceptance(q54Project,automatic:false);
  q54.SaveConfiguredFolderPreferences(manualSettings.Revision,true,ProjectFolderTemplate.Defaults);
  var pendingFolder=q54.ReadConfiguredProjectFolder(q54Project)!;
  check(pendingFolder==Path.Combine(q54Projects,DateTime.Today.Year.ToString(System.Globalization.CultureInfo.InvariantCulture),q54Accepted.ProjectNumber!)&&ProjectFolderTemplate.Defaults.Where(x=>x.IncludedByDefault).All(x=>Directory.Exists(Path.Combine(pendingFolder,x.Name))),"signed acceptance prepares annual engineering folder and all preferred subfolders before start");
  check(q54.ReadProjectHandoff(q54Project).State=="Pending"&&!q54.ReadProjectHandoff(q54Project).HasAuthorization,"directory creation does not authorize work");
  q54.ProvisionConfiguredFoldersAfterAcceptance(q54Project);
  check(q54.ReadConfiguredProjectFolder(q54Project)==pendingFolder&&Directory.EnumerateDirectories(Path.GetDirectoryName(pendingFolder)!).Count()==1,"accepted-project folder preparation retries without duplicate directories");
  check(q54.AuthorizeProjectStart(q54Project,q54Hash,q54Agreement.Id,q54Agreement.PdfHash,true,"Synthetic premature start")=="ConflictReviewRequired","folder preparation does not bypass project screening");
  var q54Hold=q54.RecordConflictReview(q54Project,null,q54Facts with{OtherConflict="Unknown"},true);
  check(q54Hold.Disposition=="Hold","pending project conflict hold remains effective");
  Refuse(()=>q54.ProvisionConfiguredFoldersAfterAcceptance(q54Project),"pending folder retry refuses current project conflict hold");
  Refuse(()=>q54.ProvisionConfiguredFoldersAfterAcceptance(q54Project,automatic:false),"manual pending folder setup also refuses current conflict hold");
  check(q54.RecordConflictReview(q54Project,q54Hold.Id,q54Facts,true).Disposition=="Clear","fresh Standard project screening clears without jurisdiction registration");
  check(q54.AuthorizeProjectStart(q54Project,q54Hash,q54Agreement.Id,q54Agreement.PdfHash,true,"Synthetic start")=="Active","configured schema-54 authorizes project separately");
  q54.ProvisionConfiguredFoldersAfterStart(q54Project);
  var q54ProjectPath=q54.ReadConfiguredProjectFolder(q54Project)!;
  check(q54ProjectPath==pendingFolder&&Directory.Exists(q54ProjectPath)&&ProjectFolderTemplate.Defaults.Where(x=>x.IncludedByDefault).All(x=>Directory.Exists(Path.Combine(q54ProjectPath,x.Name)))&&q54.ReadAdministrativeFolder("Project",q54Project)==q54AdminPath,"configured schema-54 combines engineering and proposal-owned administrative folders");
  var q54Role=q54.ReadStaffRoles().Single(x=>x.Name=="Engineer");
  check(q54.ReadStaffGrants(q54Role.Id).Where(g=>g.Allowed).Select(g=>g.Permission).SequenceEqual(new[]{"Work.Own"}),"configured schema-54 new Engineer role has own-work default only");
  var q54User=q54.CreateStaffAccount("q54-worker",q54Role.Id,"Synthetic-q54-temp-0001");
  var q54Employee=q54.CreateEmployee(new("Synthetic","Engineer","","",true),q54User);
  var q54Worker=LocalPractice.OpenQualifiedSchema54Fixture(q54Layout,q54Id);
  check(q54Worker.ChangeRequiredPassword("q54-worker","Synthetic-q54-temp-0001","Synthetic-q54-password-0001")&&q54Worker.Login("q54-worker","Synthetic-q54-password-0001"),"configured schema-54 employee authenticated");
  var q54Access=q54.GrantDirectWorkCandidate(q54Project,q54Employee,null,day,null,"Synthetic access");
  var q54Week=TimesheetWeekSummary.MondayOf(day);
  var q54Batch=new WeeklyTimeBatch(q54Week,new[]{new DirectTimeInput(Guid.NewGuid(),q54Access,"Structural design",day,90,"Synthetic draft")},Array.Empty<OverheadTimeInput>());
  check(q54Worker.SaveMyWeeklyDraftCandidate(0,q54Batch)==1,"configured schema-54 saves a persistent weekly draft");
  q54.AddMileageRate(0,day,0.6m);
  var q54Mileage=q54Worker.SubmitMileageCandidate(new(Guid.NewGuid(),q54Access,day,20m,"Synthetic travel"));
  check(q54Worker.ReadMyMileageDetails(q54Mileage)?.Miles==20m&&q54.ReadMileageFinancialDetails(q54Mileage)?.Reimbursement==12m&&q54.ReviewWork(q54Mileage,true,"Synthetic approval")=="Approved","configured schema-54 records and reviews mileage without a task");
  var q54Backup=q54.CreateManagedBackup();
  var q54Restore=q54.VerifyManagedBackup(q54Backup.FileName);
  check(q54Restore.Clients==1&&q54Restore.Projects==1&&q54Restore.WorkflowPreferencesPath!=null,"configured schema-54 verified recovery includes workflow settings");
  using(var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=q54Restore.Path,Mode=Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly,ForeignKeys=true,Pooling=false}.ToString()))
  {
   db.Open();using var tx=db.BeginTransaction(deferred:true);
   ProductionWorkspaceIdentityCandidate.VerifyRecoveryIdentity(db,tx,q54Id,false,true);
   using var cmd=db.CreateCommand();cmd.Transaction=tx;cmd.CommandText="SELECT count(*) FROM weekly_time_drafts WHERE revision=1";
   check(Convert.ToInt64(cmd.ExecuteScalar())==1,"configured schema-54 recovery retains saved weekly drafts");
  }
  q54Worker.Logout();q54.Logout();
  var q54Resume=LocalPractice.OpenQualifiedSchema54Fixture(q54Layout,q54Id);
  check(q54Resume.Login("q54-worker","Synthetic-q54-password-0001")&&q54Resume.ReadMyWeeklyDraftCandidate(q54Week).Revision==1&&q54Resume.ReadMyMileageDetails(q54Mileage)?.Miles==20m&&q54Resume.ReadMySubmissions(day,day).Single(x=>x.Id==q54Mileage) is {Amount:null,MileageMiles:20m},"configured schema-54 restart retains draft and mileage evidence");
  q54Resume.SubmitMyWeeklyDraftCandidate(q54Week,1);
  check(q54Resume.ReadMyWeeklyDraftCandidate(q54Week).Batch.Project.Count==0,"configured schema-54 submits persistent draft and clears it atomically");
  q54Resume.Logout();
  check(Hash(layout.DatabasePath)==source53AfterLoginCheck&&Hash(detached.RollbackPath)==source53,"configured schema-54 qualification never modifies previous schema-53 source or rollback");
  foreach(var mode in new[]{"Standard","Enhanced"})
  {
   var freshProfile=Directory.CreateDirectory(Path.Combine(parent,mode=="Standard"?"fs53":"fe53")).FullName;
   var freshProjects=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(freshProfile,"Projects"));
   var freshBackups=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(freshProfile,"Backups"));
   var freshAdmin=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(freshProfile,"Administration"));
   _=InstalledProgramBoundary.InitializeNewInstallation(freshProfile);
   var fresh=ProductionWorkspaceStartupCandidate.CreateNew(freshProfile,freshProjects,freshBackups,launch);
   check(!fresh.Service.IsInitialized()&&fresh.Service.SupportsProposalIntake&&fresh.Service.SupportsDirectWork&&fresh.Service.SupportsDirectExpenses,"fresh installed schema-54 supports accepted work and expense workflows before company setup");
   Refuse(()=>fresh.Service.Bootstrap("Synthetic","owner",pw,"CL"),"fresh workspace requires explicit compliance selection");
   Refuse(()=>fresh.Service.BootstrapConfiguredFirm("Synthetic","owner",pw,"CL","Unknown"),"fresh workspace rejects invalid compliance selection");
   check(!fresh.Service.IsInitialized(),"invalid setup leaves company uninitialized");
   fresh.Service.BootstrapConfiguredFirm("Synthetic "+mode,"owner",pw,"CL",mode,automaticProjectFolders:true,administrativeRoot:freshAdmin,initialProjectRoot:freshProjects,initialBackupRoot:freshBackups);
   check(fresh.Service.Login("owner",pw)&&fresh.Service.ReadFirmComplianceStatus()==(mode,54,"Explicit initial company policy"),"fresh installed setup preserves selected "+mode+" policy and schema 54");
   var engineer=fresh.Service.ReadStaffRoles().Single(x=>x.Name=="Engineer");check(fresh.Service.ReadStaffGrants(engineer.Id).Where(x=>x.Allowed).Select(x=>x.Permission).SequenceEqual(new[]{"Work.Own"}),"fresh installed Engineer preset matches accepted schema54");
   check(fresh.Service.IsReleaseBoundSchema54,"fresh installed schema54 is release-bound");
   check(fresh.Service.Can("Accounting.Connection.Manage")&&fresh.Service.CanTestAccountingConnection()&&fresh.Service.CanManageBusinessMarker(),"fresh installed schema54 permits read-only connection setup");
   check(fresh.Service.ReadAccountingProfile()==null&&!fresh.Service.ReadBusinessMarker().Enrolled,"fresh installed accounting starts unconfigured");
   check(new[]{"Accounting.Posting.Rehearse","Accounting.Posting.RehearseApprove","Accounting.WireDraft.Prepare","Accounting.WireDraft.Approve","Accounting.WireDraft.Rehearse","Accounting.Directory.Sync","Accounting.Future.Write","Administration.LegacyCrmImport","Administration.HistoricalProjectImport"}.All(p=>!fresh.Service.Can(p))&&fresh.Service.CanManageCustomerLinks(),"installed allowlist permits local mapping but excludes posting and historical imports");
   var fClient=fresh.Service.SaveClient(new Client(0,"","Business / Company","Synthetic Client","","","","","","","","","","","Active"));

   var testMarker=Guid.NewGuid();var testCustomer=Guid.NewGuid();var wrongMarker=Guid.NewGuid();var switchMarker=false;var markerReads=0;
   var requests=new List<string>();const string testKey="synthetic-installed-accounting-key";
   string Reply(string req){
    if(req.StartsWith("GET /api2/text-custom-fields?")){
     var selected=switchMarker&&++markerReads>1?wrongMarker:testMarker;
     return System.Text.Json.JsonSerializer.Serialize(new{business=new{name="Synthetic Installed"},skip=0,pageSize=2,totalRecords=1,textCustomFields=new[]{new{key=selected,name=BusinessMarker.TestName}}});
    }
    return System.Text.Json.JsonSerializer.Serialize(new{business=new{name="Synthetic Installed"},skip=0,pageSize=20,totalRecords=1,customers=new[]{new{key=testCustomer,name="Synthetic customer",status="Paid"}}});
   }
   AccountingProbeTests.WithServer(200,"{}",async(url,_)=>{
    string? liveEndpoint=url;
    fresh.Service.SyntheticAccountingEndpointForFixture=()=>liveEndpoint==null?new("ManagerNotRunningOrUnverified"):new("Connected",liveEndpoint);
    check((await fresh.Service.SaveAccountingProfileAsync(url,testKey)).Success,"installed synthetic profile saved");
    check((await fresh.Service.ReadSavedCustomersAsync(0)).Outcome=="MarkerNotEnrolled","installed customer data blocked before enrollment");
    check((await fresh.Service.EnrollOrVerifyMarkerAsync(true)).Success,"installed synthetic marker enrolled");
    var page=await fresh.Service.ReadSavedCustomersAsync(0);
    check(page.Success&&page.CustomerPage?.Customers.Single().Key==testCustomer&&page.ProfileRevision!=null,"installed customer read verified");
    check((await fresh.Service.SaveProvisionalLinkAsync(page.ProfileRevision!,"Synthetic Installed",0,fClient,testCustomer)).Outcome=="Saved","installed local customer link saved");
    check((await fresh.Service.ReadProvisionalLinksAsync(page.ProfileRevision!,"Synthetic Installed",0)).Links?.Single().ClientId==fClient,"installed local link read verified");
    switchMarker=true;markerReads=0;
    check((await fresh.Service.ReadSavedCustomersAsync(0)).Outcome=="MarkerMismatch","installed customer data withheld when remote marker changes");
    switchMarker=false;
    check((await fresh.Service.ReadProvisionalLinksAsync(page.ProfileRevision!,"Synthetic Installed",0)).Links?.Single().ClientId==fClient,"failed remote verification preserves local customer link");
    check((await fresh.Service.ReadSavedAccountsAsync()).Outcome=="DiagnosticNotAvailable","installed account diagnostics remain unavailable");
    check(requests.Count==17&&requests.All(x=>x.StartsWith("GET " ,StringComparison.Ordinal)),"installed customer workflow uses read-only GET requests");
    liveEndpoint=null;
    check((await fresh.Service.ReadSavedCustomersAsync(0)).Outcome=="ManagerNotRunningOrUnverified","stopped Manager withholds remote records without erasing credentials");
    check(fresh.Service.ReadAccountingProfile()?.Endpoint==url,"stopped Manager retains original protected profile");
    var restartedRequests=new List<string>();
    await AccountingProbeTests.WithServer(200,"{}",async(newUrl,_)=>{
     check(newUrl!=url,"synthetic Manager restart has a distinct port");
     liveEndpoint=newUrl;
     var afterRestart=await fresh.Service.ReadSavedCustomersAsync(0);
     check(afterRestart.Success&&afterRestart.ProfileRevision==page.ProfileRevision&&afterRestart.CustomerPage?.Customers.Single().Key==testCustomer,"port rollover automatically uses existing credential and unchanged profile revision");
     var linked=await fresh.Service.ReadProvisionalLinksAsync(page.ProfileRevision!,"Synthetic Installed",0);
     check(linked.Outcome=="Loaded"&&linked.Links?.Single().CustomerKey==testCustomer&&linked.Links.Single().ClientId==fClient,"existing customer link survives port rollover without reenrollment");
     check(fresh.Service.ReadAccountingProfile()?.Endpoint==url,"automatic reconnect preserves original DPAPI endpoint binding");
    },6,restartedRequests.Add,Reply);
    check(restartedRequests.Count==6&&restartedRequests.All(x=>x.StartsWith("GET ",StringComparison.Ordinal)&&x.Contains("X-API-KEY: "+testKey,StringComparison.OrdinalIgnoreCase)),"reconnected synthetic listener receives read-only requests with existing credential");
    fresh.Service.SyntheticAccountingEndpointForFixture=null;
    fresh.Service.RemoveAccountingProfile();
    check(fresh.Service.ReadAccountingProfile()==null,"installed credential removed locally");
   },17,requests.Add,Reply).GetAwaiter().GetResult();
   var fProposal=fresh.Service.CreateProposalIntakeCandidate(new(fClient,"Minimal proposal"));
   var fFolder=fresh.Service.ProvisionAdministrativeFolder("Proposal",fProposal,true)!;
   check(AdministrativeFolderPolicy.ProjectSubfolders.All(x=>Directory.Exists(Path.Combine(fFolder,x))),"fresh proposal creates approved administrative folder structure");
   var fNumber=fresh.Service.ReadProposalIntakeCandidate(fProposal).Number;
   check(Path.GetFileName(fFolder)==fNumber+" - Address pending","minimal installed proposal starts with number and pending address");
   var addressedProposal=fresh.Service.CreateProposalIntakeCandidate(new(fClient,"Addressed proposal","123 Main Street"));
   var addressedFolder=fresh.Service.ProvisionAdministrativeFolder("Proposal",addressedProposal,true)!;
   var addressedNumber=fresh.Service.ReadProposalIntakeCandidate(addressedProposal).Number;
   check(Path.GetFileName(addressedFolder)==addressedNumber+" - 123 Main Street","installed administrative folder initially includes project address");
   var sentinel=Path.Combine(fFolder,"Proposals","rename-test.txt");File.WriteAllText(sentinel,"synthetic retained proposal");
   var edited=Path.Combine(Path.GetDirectoryName(fFolder)!,fNumber+" - 456 Oak Avenue - Revised scope");
   Directory.Move(fFolder,edited);
   check(fresh.Service.ReadAdministrativeFolder("Proposal",fProposal)==edited&&fresh.Service.ProvisionAdministrativeFolder("Proposal",fProposal,true)==edited&&!Directory.Exists(fFolder),"renamed administrative folder resolved without duplicate creation");
   var duplicate=Path.Combine(Path.GetDirectoryName(edited)!,fNumber+" - Duplicate");
   WorkspaceConfidentiality.EnsureWorkspaceDirectory(duplicate);
   Refuse(()=>fresh.Service.ReadAdministrativeFolder("Proposal",fProposal),"duplicate administrative number blocks lookup");
   Refuse(()=>fresh.Service.ProvisionAdministrativeFolder("Proposal",fProposal,true),"duplicate administrative number blocks provisioning");
   Directory.Delete(duplicate);
   var plain=Path.Combine(Path.GetDirectoryName(edited)!,fNumber);
   Directory.Move(edited,plain);
   check(fresh.Service.ReadAdministrativeFolder("Proposal",fProposal)==plain&&File.ReadAllText(Path.Combine(plain,"Proposals","rename-test.txt"))=="synthetic retained proposal","removing administrative suffix preserves files and association");
   fFolder=plain;
   var fReceipt=fresh.Service.CreateManagedBackup();var fRestored=fresh.Service.VerifyManagedBackup(fReceipt.FileName);
   check(fRestored.Clients==1&&fRestored.Projects==0&&fRestored.WorkflowPreferencesPath!=null,"fresh installed schema-54 managed recovery verifies "+mode+" policy");
   fresh.Service.Logout();
   var reopened=ProductionWorkspaceStartupCandidate.ReopenAuthorizedInstalled(freshProfile,launch);
   check(reopened.Identity==fresh.Identity&&reopened.Service.Login("owner",pw)&&reopened.Service.ReadFirmComplianceMode()==mode&&reopened.Service.ReadAdministrativeFolder("Proposal",fProposal)==fFolder,"fresh origin reopens exact company and settings");
   check(reopened.Service.SupportsDirectExpenses&&reopened.Service.ReadFirmComplianceStatus().Schema==54,"installed restart retains exact accepted schema54");
   check(reopened.Service.IsReleaseBoundSchema54&&reopened.Service.CanTestAccountingConnection()&&!reopened.Service.CanRehearsePosting(),"restart preserves read-only connection capability and posting hold");
   reopened.Service.Logout();
   var freshLayout=ProductionStorageBoundary.Review(freshProfile,freshProjects,freshBackups);var originPath=Path.Combine(freshLayout.DataRoot,FreshSchema54Workspace.FileName);check(File.Exists(originPath)&&!File.Exists(Path.Combine(freshLayout.DataRoot,FreshSchema53Workspace.FileName)),"installed fresh origin is release-bound schema54 only");
   Refuse(()=>ProductionWorkspaceStartupCandidate.ReopenAuthorizedInstalled(freshProfile,launch with{Inventory=new string('9',64)}),"fresh origin rejects mismatched release");
   Refuse(()=>ProductionWorkspaceStartupCandidate.Reopen(freshProfile),"legacy startup cannot open fresh installed schema-54");
   Refuse(()=>ProductionWorkspaceStartupCandidate.CreateNew(freshProfile,freshProjects,freshBackups,launch),"fresh setup never overwrites an existing workspace");
   // Same-schema update recovery/rebinding fixture: no migration and no live DB writes.
   var nextLaunch=launch with{Commit=new string('8',40),Inventory=new string('7',64),DesktopSha256=new string('6',64)};
   var beforeUpdate=Hash(freshLayout.DatabasePath);var oldOrigin=File.ReadAllBytes(originPath);
   using(var input=new FileStream(freshLayout.DatabasePath,FileMode.Open,FileAccess.Read,FileShare.Read))
   {
    Refuse(()=>InstalledWorkspaceUpgradePreparation.PrepareSameSchema54(freshLayout,fresh.Identity,input,nextLaunch,launch,reopened.Service.ReadWorkflowPreferenceBytes),"same-schema backup refuses unrelated origin");
    var update=InstalledWorkspaceUpgradePreparation.PrepareSameSchema54(freshLayout,fresh.Identity,input,launch,nextLaunch,reopened.Service.ReadWorkflowPreferenceBytes);
    check(update.Hash==beforeUpdate&&Hash(update.Database)==beforeUpdate&&Hash(freshLayout.DatabasePath)==beforeUpdate,"same-schema update creates exact rollback copy and leaves live DB unchanged");
    check(File.ReadAllBytes(update.Origin).SequenceEqual(oldOrigin)&&File.Exists(update.Preferences)&&File.Exists(update.Receipt),"same-schema recovery retains prior origin and preference evidence");
    Refuse(()=>FreshSchema54Workspace.RebindForSameSchemaUpdate(freshLayout,fresh.Identity,launch,nextLaunch,update.Preferences),"same-schema rebind rejects wrong retained origin");
    check(File.ReadAllBytes(originPath).SequenceEqual(oldOrigin),"failed origin rebind leaves current binding unchanged");
    FreshSchema54Workspace.RebindForSameSchemaUpdate(freshLayout,fresh.Identity,launch,nextLaunch,update.Origin);
    check(Hash(freshLayout.DatabasePath)==beforeUpdate&&Hash(update.Database)==beforeUpdate,"same-schema origin promotion leaves both exact database copies unchanged");
   }
   Refuse(()=>ProductionWorkspaceStartupCandidate.ReopenAuthorizedInstalled(freshProfile,launch),"updated origin rejects old launch");
   var updated=ProductionWorkspaceStartupCandidate.ReopenAuthorizedInstalled(freshProfile,nextLaunch);
   check(updated.Identity==fresh.Identity&&updated.Service.Login("owner",pw)&&updated.Service.ReadFirmComplianceMode()==mode&&updated.Service.ReadAdministrativeFolder("Proposal",fProposal)==fFolder,"updated schema54 reopens previous company and proposal folder association");
   check(File.ReadAllText(Path.Combine(fFolder,"Proposals","rename-test.txt"))=="synthetic retained proposal","same-schema update retains external administrative file");
   updated.Service.Logout();

  }
 }
}
