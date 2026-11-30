using PracticeManager.Core;
using PracticeManager.Persistence;
internal static class IntegratedAcceptanceStartupTests
{
 internal static void Run(string parent,string pw,Action<bool,string> check)
 {
  if(!OperatingSystem.IsWindows())return;
  var root=Directory.CreateDirectory(Path.Combine(parent,"i54")).FullName;
  void Refuse(Action a,string label){try{a();}catch(ArgumentException){check(true,label);return;}catch(UnauthorizedAccessException){check(true,label);return;}catch(InvalidOperationException){check(true,label);return;}throw new Exception("FAIL: "+label);}
  // Combined configured desktop acceptance, distinct from older modes.
  var configured=ProductionAcceptanceStartup.Open(root,new[]{"--configured-acceptance-new"});
  var configuredRoot=Path.Combine(root,"CRC Practice Manager CONFIGURED ACCEPTANCE 54",configured.SessionId);
  var configuredService=configured.Service;
  check(configuredService.SupportsPersistentWeeklyDrafts&&configuredService.SupportsDirectExpenses&&configuredService.SupportsProposalIntake&&!configuredService.IsInitialized(),"combined configured desktop route creates fresh schema-54 capability");
  var outside=Path.Combine(root,"outside-configured-session");
  var initialAdmin=configuredService.SuggestedInitialAdministrativeRoot();
  check(initialAdmin==Path.Combine(configuredRoot,"Administration")&&!Directory.Exists(initialAdmin),"first-run suggests separate administrative folder without creating it");
  Refuse(()=>configuredService.BootstrapConfiguredFirm("Synthetic combined acceptance","owner",pw,"QA","Standard",automaticProjectFolders:true,administrativeRoot:outside),"initial setup refuses administrative storage outside synthetic session");
  check(!configuredService.IsInitialized()&&!Directory.Exists(outside),"invalid first-run location leaves company uninitialized");
  configuredService.BootstrapConfiguredFirm("Synthetic combined acceptance","owner",pw,"QA","Standard",automaticProjectFolders:true,administrativeRoot:initialAdmin);
  check(configuredService.Login("owner",pw)&&configuredService.ReadFirmComplianceStatus().Schema==54,"combined configured desktop route authenticates with explicit policy");
  var initialSettings=configuredService.ReadConfiguredFolderPreferences();
  check(initialSettings.Revision==1&&initialSettings.AdministrativeRoot==initialAdmin&&initialSettings.AutomaticAdministrativeFolders&&initialSettings.Automatic&&initialSettings.OrganizeByYear&&Directory.Exists(initialAdmin),"company setup creates and saves administrative root with both automatic folder options enabled");
  var initialClient=configuredService.SaveClient(new Client(0,"","Business / Company","Synthetic initial client","","","","","","","","","","","Active"));
  var initialProposal=configuredService.CreateProposalIntakeCandidate(new(initialClient,"Synthetic first proposal"));
  var initialFolder=configuredService.ProvisionAdministrativeFolder("Proposal",initialProposal,true)!;
  check(initialFolder==Path.Combine(initialAdmin,DateTime.Today.Year.ToString(System.Globalization.CultureInfo.InvariantCulture),DateTime.Today.ToString("yy",System.Globalization.CultureInfo.InvariantCulture)+"-0001")&&AdministrativeFolderPolicy.ProjectSubfolders.All(x=>Directory.Exists(Path.Combine(initialFolder,x))),"first proposal creates annual administrative subfolders without separate storage configuration");
  Refuse(()=>configuredService.ReviewNewProjectStorageRoot(outside),"combined acceptance refuses engineering location outside session");
  Refuse(()=>configuredService.SaveAdministrativeFolderSettings(initialSettings.Revision,outside,true),"combined acceptance refuses administrative location outside session");
  Refuse(()=>configuredService.ChangeManagedBackupDestination(0,outside,true),"combined acceptance refuses backup location outside session");
  check(!Directory.Exists(outside),"combined acceptance does not create directories outside its session");
  var admin=Path.Combine(configuredRoot,"synthetic-administration");
  check(configuredService.SaveAdministrativeFolderSettings(initialSettings.Revision,admin,true).AdministrativeRoot==admin&&configuredService.ReadAdministrativeFolder("Proposal",initialProposal)==initialFolder,"combined acceptance permits its own administrative location");
  var backup= configuredService.CreateManagedBackup();
  check(configuredService.VerifyManagedBackup(backup.FileName).WorkflowPreferencesPath!=null,"combined acceptance route supports verified managed backups");
  configuredService.Logout();
  Refuse(()=>ProductionAcceptanceStartup.Open(root,new[]{"--production-acceptance-session",configured.SessionId}),"older acceptance route refuses configured schema-54 session");
  var configuredResumed=ProductionAcceptanceStartup.Open(root,new[]{"--configured-acceptance-session",configured.SessionId});
  check(configuredResumed.Service.Login("owner",pw)&&configuredResumed.Service.ReadConfiguredFolderPreferences().AdministrativeRoot==admin&&configuredResumed.Service.SupportsDirectExpenses,"combined configured desktop acceptance reopens exact session");
  configuredResumed.Service.Logout();
  var workspace=DevelopmentWorkspace.Resolve(root,new[]{"--integrated-acceptance-new"});
  var id=workspace.AcceptanceId!;
  check(workspace.IsIntegratedAcceptance&&workspace.IsAcceptance&&!File.Exists(workspace.DatabasePath),"integrated candidate reserves isolated fresh session");
  Refuse(()=>LocalPractice.OpenIntegratedAcceptance(root,id,false),"unfinished integrated session cannot silently reopen");
  var service=LocalPractice.OpenIntegratedAcceptance(root,id,true);
  check(!service.IsInitialized()&&service.SupportsDirectWork&&service.SupportsDirectExpenses&&service.SupportsPersistentWeeklyDrafts&&service.SupportsProposalIntake,"integrated desktop candidate exposes all verified capabilities");
  Refuse(()=>LocalPractice.OpenIntegratedAcceptance(root,id,true),"integrated candidate refuses existing database creation");
  Refuse(()=>service.Bootstrap("Synthetic practice","owner",pw,"QA"),"integrated firm requires explicit screening policy");
  service.BootstrapConfiguredFirm("Synthetic integrated practice","owner",pw,"QA","Standard");
  check(service.Login("owner",pw)&&service.ReadFirmComplianceStatus()==("Standard",54,"Explicit initial company policy"),"integrated candidate preserves explicit Standard screening");
  check(!service.CanTestAccountingConnection()&&!service.Can("Accounting.WireDraft.Rehearse")&&!service.Can("Administration.LegacyCrmImport")&&!service.Can("Administration.HistoricalProjectImport"),"integrated acceptance denies external accounting and import permissions");
  var client=service.SaveClient(new Client(0,"","Business / Company","Synthetic integrated client","","","","","","","","","","","Active"));
  var proposal=service.CreateProposalIntakeCandidate(new(client,"Synthetic minimal proposal"));
  check(service.SearchProposals().Single(x=>x.Id==proposal).Fee==null,"integrated acceptance uses minimal proposal intake");
  service.EditProposalIntakeCandidate(proposal,1,new(client,"Synthetic minimal proposal","Synthetic site","Synthetic scope",1200m));
  var hash=ConflictReviewTests.Issue(service,proposal,2);
  var signed="%PDF-1.7\nSynthetic signed proposal\n%%EOF"u8.ToArray();
  Refuse(()=>service.RecordProposalDecision(proposal,hash,true,"No signed evidence"),"integrated acceptance requires signed evidence");
  Refuse(()=>service.AcceptProposalWithAgreement(proposal,hash,"Signed proposal","signed.pdf",signed,"Synthetic review",false),"unreviewed document refused");
  Refuse(()=>service.AcceptProposalWithAgreement(proposal,hash,"Signed proposal","bad.txt",signed,"Synthetic review",true),"failed attachment rolls back project creation");
  check(service.SearchProposals().Single().State=="Issued"&&service.SearchPendingProjects().Count==0,"failed attachment leaves proposal issued and no project");
  check(service.AcceptProposalWithAgreement(proposal,new string('0',64),"Signed proposal","signed.pdf",signed,"Synthetic review",true).Outcome=="SnapshotMismatch"&&service.SearchPendingProjects().Count==0,"stale issued revision cannot create a project");
  var accepted=service.AcceptProposalWithAgreement(proposal,hash,"Signed proposal","signed.pdf",signed,"Synthetic review",true);
  check(accepted.Outcome=="Accepted"&&accepted.ProjectId.HasValue,"signed proposal acceptance creates pending project");
  var handoff=service.ReadProjectHandoff(accepted.ProjectId!.Value);
  check(handoff.CurrentAgreement!=null&&handoff.CurrentAgreement.IssuedHash==hash&&handoff.State=="Pending"&&!handoff.HasAuthorization,"accepted project retains the signed document for subsequent authorization");
  check(service.AcceptProposalWithAgreement(proposal,hash,"Signed proposal","signed.pdf",signed,"Synthetic review",true).ProjectId==accepted.ProjectId,"exact signed acceptance retry creates no duplicate");
  Refuse(()=>service.AcceptProposalWithAgreement(proposal,hash,"Executed professional services agreement","other.pdf","%PDF-1.7\nDifferent synthetic document\n%%EOF"u8.ToArray(),"Synthetic review",true),"different agreement cannot be silently substituted on acceptance retry");
  check(service.SearchPendingProjects().Count==1,"only one pending project created");
  service.Logout();
  var resumed=LocalPractice.OpenIntegratedAcceptance(root,id,false);
  check(resumed.Login("owner",pw)&&resumed.FirmName()=="Synthetic integrated practice"&&resumed.SearchProposals().Single().Id==proposal&&resumed.SupportsDirectExpenses,"exact integrated session reopens same company and candidate");
  resumed.Logout();
  Refuse(()=>LocalPractice.ReopenDevelopmentWorkspace(root,workspace),"ordinary development opener refuses integrated acceptance");
  Refuse(()=>new LocalPractice(workspace.DatabasePath),"ordinary schema initialization refuses integrated schema 54");
  Refuse(()=>LocalPractice.OpenIntegratedAcceptance(root,"../practice-dev.db",false),"integrated session rejects path traversal");
  check(!Directory.Exists(Path.Combine(root,"CRC Practice Manager DEV"))&&!Directory.Exists(Path.Combine(root,"CRC Practice Manager DATA")),"no ordinary development or installed data directory created");
  var marker=Path.Combine(Path.GetDirectoryName(workspace.DatabasePath)!,"integrated-acceptance-session.txt");
  File.WriteAllText(marker,Guid.NewGuid().ToString("N"));
  Refuse(()=>LocalPractice.OpenIntegratedAcceptance(root,id,false),"integrated session rejects altered marker");
  Refuse(()=>resumed.IsInitialized(),"open integrated service revalidates session marker before further access");
 }
}
