using PracticeManager.Core;
using PracticeManager.Persistence;

internal static class ProductionStorageBoundaryTests
{
 internal static void Run(string parent,Action<bool,string> check)
 {
  var root=Directory.CreateDirectory(Path.Combine(parent,"production-layout-fixture")).FullName;
  var profile=Directory.CreateDirectory(Path.Combine(root,"profile")).FullName;
  var projects=Directory.CreateDirectory(Path.Combine(root,"projects")).FullName;
  var backup=Directory.CreateDirectory(Path.Combine(root,"backup")).FullName;
  void Refuse(Action a,string label){try{a();}catch(ArgumentException){check(true,label);return;}throw new Exception("FAIL: "+label);}
  var layout=ProductionStorageBoundary.Review(profile,projects,backup);
  check(layout.ProgramRoot==Path.Combine(profile,"Programs","CRC Practice Manager"),"production code root fixed independently of data");
  check(layout.DatabasePath==Path.Combine(profile,"CRC Practice Manager DATA","practice.db"),"production database root distinct from DEV");
  check(layout.ProjectRoot==projects&&layout.BackupRoot==backup,"project and recovery choices retained");
  check(!Directory.Exists(layout.ProgramRoot)&&!Directory.Exists(layout.DataRoot),"production path review does not create program or data directory");
  Refuse(()=>ProductionStorageBoundary.Review(profile,projects,projects),"same project and recovery root rejected");
  var nested=Directory.CreateDirectory(Path.Combine(projects,"nested")).FullName;
  Refuse(()=>ProductionStorageBoundary.Review(profile,projects,nested),"nested backup root rejected");
  Refuse(()=>ProductionStorageBoundary.Review(profile,profile,backup),"project root cannot contain application or test stores");
  Refuse(()=>ProductionStorageBoundary.Review(profile,projects,profile),"recovery root cannot contain application or test stores");
  var dev=Directory.CreateDirectory(Path.Combine(profile,"CRC Practice Manager DEV")).FullName;
  Refuse(()=>ProductionStorageBoundary.Review(profile,dev,backup),"development root cannot be selected as production projects");
  var acceptance=Directory.CreateDirectory(Path.Combine(profile,"CRC Practice Manager DOCUMENT ACCEPTANCE")).FullName;
  Refuse(()=>ProductionStorageBoundary.Review(profile,projects,acceptance),"acceptance root cannot be selected as production backup");
  var programParent=Path.GetDirectoryName(layout.ProgramRoot)!;
  File.WriteAllText(programParent,"synthetic collision");
  Refuse(()=>ProductionStorageBoundary.Review(profile,projects,backup),"unexpected file at program parent rejected");
  check(File.ReadAllText(programParent)=="synthetic collision","program parent collision remains unchanged");
  File.Delete(programParent);
  if(OperatingSystem.IsWindows())
  {
   Refuse(()=>layout.VerifyExistingPrivateDataLayout(),"missing production store cannot be silently initialized");
   WorkspaceConfidentiality.EnsureWorkspaceDirectory(layout.DataRoot);
   Refuse(()=>layout.VerifyExistingPrivateDataLayout(),"missing identity marker and database rejected");
   File.WriteAllText(layout.IdentityMarkerPath,"synthetic layout only");
   Refuse(()=>layout.VerifyExistingPrivateDataLayout(),"marker alone cannot qualify missing database");
   File.WriteAllText(layout.DatabasePath,"synthetic bytes not a database");
   layout.VerifyExistingPrivateDataLayout();
   check(File.ReadAllText(layout.DatabasePath)=="synthetic bytes not a database","layout verification does not open or modify database content");
   Directory.CreateDirectory(layout.DatabasePath+"-wal");
   Refuse(()=>layout.VerifyExistingPrivateDataLayout(),"unexpected sidecar directory rejected");
   var profile2=Directory.CreateDirectory(Path.Combine(root,"identity-profile")).FullName;
   var candidate=ProductionStorageBoundary.Review(profile2,projects,backup);
   var id=ProductionWorkspaceIdentityCandidate.InitializeNewFixture(candidate);
   check(Guid.TryParseExact(id,"N",out var parsed)&&parsed!=Guid.Empty,"fresh production candidate assigns unique identity");
   check(ProductionWorkspaceIdentityCandidate.VerifyExisting(candidate)==id,"marker and database identity match read-only");
   var original=File.ReadAllBytes(candidate.DatabasePath);
   var marker=File.ReadAllText(candidate.IdentityMarkerPath);
   Refuse(()=>ProductionWorkspaceIdentityCandidate.InitializeNewFixture(candidate),"existing production location cannot be initialized again");
   check(original.SequenceEqual(File.ReadAllBytes(candidate.DatabasePath)),"repeated initialization preserves original database bytes");
   try{_=new LocalPractice(candidate.DatabasePath);throw new Exception("FAIL: production candidate opened by DEV");}
   catch(InvalidOperationException){check(original.SequenceEqual(File.ReadAllBytes(candidate.DatabasePath)),"development opener refuses production candidate without database mutation");}
   File.WriteAllText(candidate.IdentityMarkerPath,"CRC-PRACTICE-PRODUCTION-V1:"+Guid.NewGuid().ToString("N"));
   Refuse(()=>ProductionWorkspaceIdentityCandidate.VerifyExisting(candidate),"different marker identity refused");
   File.WriteAllText(candidate.IdentityMarkerPath,marker);
   File.Delete(candidate.IdentityMarkerPath);
   Refuse(()=>ProductionWorkspaceIdentityCandidate.VerifyExisting(candidate),"interrupted candidate with missing marker refused");
   Refuse(()=>ProductionWorkspaceIdentityCandidate.InitializeNewFixture(candidate),"interrupted candidate cannot be initialized over");
   File.WriteAllText(candidate.IdentityMarkerPath,marker);
   check(ProductionWorkspaceIdentityCandidate.VerifyExisting(candidate)==id,"restored synthetic marker matches unchanged database");
   File.Delete(candidate.DatabasePath);
   Refuse(()=>ProductionWorkspaceIdentityCandidate.VerifyExisting(candidate),"missing candidate database not reopened");
   check(!File.Exists(candidate.DatabasePath),"missing candidate database remains absent");
   Refuse(()=>ProductionWorkspaceIdentityCandidate.InitializeNewFixture(candidate),"existing marker cannot trigger database replacement");
   var protectedProjects=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(root,"protected-projects"));
   var folders=ProductionStorageBoundary.Review(profile2,protectedProjects,backup);
   var target=ProductionProjectFolderPolicy.ResolveProjectDirectory(folders,"PRJ-000001");
   check(target==Path.Combine(protectedProjects,"PRJ-000001"),"production project path uses assigned stable project number");
   var children=ProductionProjectFolderPolicy.ResolveTemplateDirectories(folders,"PRJ-000001",ProjectFolderTemplate.Defaults);
   check(children.Count==9&&children.Contains(Path.Combine(target,"Structural DWGs"))&&children.Contains(Path.Combine(target,"Plancheck Comment Responses"))&&!children.Contains(Path.Combine(target,"Correspondence")),"production folder plan preserves nine approved defaults and optional correspondence");
   check(!Directory.Exists(target),"folder plan never creates project directory");
   check(ProductionProjectFolderPolicy.ResolveProjectDirectory(folders,"26-0001")==Path.Combine(protectedProjects,"26-0001"),"annual project number maps to safe flat folder");
   check(ProductionProjectFolderPolicy.RelativeProjectDirectory("26-0001",true)=="2026/26-0001"&&ProductionProjectFolderPolicy.RelativeProjectDirectory("27-0001",true)=="2027/27-0001","year rollover is derived from assigned project numbers, not current date");
   check(ProductionProjectFolderPolicy.RelativeProjectDirectory("PRJ-000001",true)=="PRJ-000001","historical identifiers stay flat");
   check(ProductionProjectFolderPolicy.NamedRelativeProjectDirectory("26-0001",true,"123 Main Street")=="2026/26-0001 - 123 Main Street","address naming follows annual project convention");
   check(ProductionProjectFolderPolicy.NamedRelativeProjectDirectory("27-0001",true,"456 Oak Avenue")=="2027/27-0001 - 456 Oak Avenue","address naming preserves annual rollover");
   check(ProductionProjectFolderPolicy.NamedRelativeProjectDirectory("26-0001",false," 123 Main / Unit: 2. ")=="26-0001 - 123 Main Unit 2","address naming sanitizes Windows path characters");
   check(ProductionProjectFolderPolicy.NamedRelativeProjectDirectory("26-0001",true,"")=="2026/26-0001 - Address pending","missing address explicitly identified");
   check(ProductionProjectFolderPolicy.ValidateBoundRelativeDirectory("26-0001",true,"2026/26-0001 - Original Address")=="2026/26-0001 - Original Address","bound folder remains stable after address changes");
   Refuse(()=>ProductionProjectFolderPolicy.ValidateBoundRelativeDirectory("26-0001",true,"2026/26-0001 - ../Other"),"address placement cannot escape project root");
   foreach(var invalid in new[]{"PRJ-1","PRJ-000000","PRJ-000001/other","prj-000001","PRJ-0000001","../PRJ-000001","26-0000","26-001","26-00001","26-0001/other","xx-0001","26-00a1"})
    Refuse(()=>ProductionProjectFolderPolicy.ResolveProjectDirectory(folders,invalid),"noncanonical project number refused: "+invalid);
   File.WriteAllText(target,"existing file");
   Refuse(()=>ProductionProjectFolderPolicy.ResolveTemplateDirectories(folders,"PRJ-000001",ProjectFolderTemplate.Defaults),"existing project file collision rejected");
   check(File.ReadAllText(target)=="existing file","project collision left unchanged");
   File.Delete(target);
   WorkspaceConfidentiality.EnsureWorkspaceDirectory(target);
   File.WriteAllText(Path.Combine(target,"Calculations"),"existing child file");
   Refuse(()=>ProductionProjectFolderPolicy.ResolveTemplateDirectories(folders,"PRJ-000001",ProjectFolderTemplate.Defaults),"existing template child file collision rejected before creation");
   check(!Directory.Exists(Path.Combine(target,"Architectural DWGs")),"collision review does not create other folders");
   var writerProfile=Directory.CreateDirectory(Path.Combine(root,"folder-writer-profile")).FullName;
   var writerProjects=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(root,"folder-writer-projects"));
   var writer=ProductionStorageBoundary.Review(writerProfile,writerProjects,backup);
   var writerId=ProductionWorkspaceIdentityCandidate.InitializeNewFixture(writer);
   var project=Path.Combine(writerProjects,"PRJ-000001");
   Refuse(()=>ProductionProjectFolderCreationCandidate.CreateFixtureFolders(writer,Guid.NewGuid().ToString("N"),"PRJ-000001",ProjectFolderTemplate.Defaults),"wrong workspace identity refuses folder creation");
   check(!Directory.Exists(project),"wrong workspace leaves project directory absent");
   check(ProductionProjectFolderCreationCandidate.ReadVerifiedFolder(writer,writerId,"PRJ-000001")==null&&!Directory.Exists(project),"read-only lookup does not create missing folder");
   WorkspaceConfidentiality.EnsureWorkspaceDirectory(project);
   var sentinel=Path.Combine(project,"existing-drawing.txt");
   File.WriteAllText(sentinel,"preserve this");
   Refuse(()=>ProductionProjectFolderCreationCandidate.CreateFixtureFolders(writer,writerId,"PRJ-000001",ProjectFolderTemplate.Defaults),"unmarked existing project directory not adopted");
   check(File.ReadAllText(sentinel)=="preserve this"&&!Directory.Exists(Path.Combine(project,"Calculations")),"unmarked project contents preserved");
   Refuse(()=>ProductionProjectFolderCreationCandidate.ReadVerifiedFolder(writer,writerId,"PRJ-000001"),"unmarked directory cannot be opened as project folder");
   var made=ProductionProjectFolderCreationCandidate.CreateFixtureFolders(writer,writerId,"PRJ-000002",ProjectFolderTemplate.Defaults);
   check(made.Created==9&&made.Existing==0&&Directory.Exists(Path.Combine(made.ProjectDirectory,"Structural DWGs")),"marked project creates nine default directories");
   var drawing=Path.Combine(made.ProjectDirectory,"Structural DWGs","existing-drawing.txt");
   File.WriteAllText(drawing,"retain drawing");
   var again=ProductionProjectFolderCreationCandidate.CreateFixtureFolders(writer,writerId,"PRJ-000002",ProjectFolderTemplate.Defaults);
   check(again.Created==0&&again.Existing==9&&File.ReadAllText(drawing)=="retain drawing","repeat setup idempotent and preserves project files");
   var optional=ProjectFolderTemplate.Defaults.Select(x=>x with{IncludedByDefault=true}).ToArray();
   var added=ProductionProjectFolderCreationCandidate.CreateFixtureFolders(writer,writerId,"PRJ-000002",optional);
   check(added.Created==1&&added.Existing==9&&Directory.Exists(Path.Combine(made.ProjectDirectory,"Correspondence")),"optional correspondence can be added without replacing other folders");
   Refuse(()=>ProductionProjectFolderCreationCandidate.CreateFixtureFolders(writer,writerId,"PRJ-000003",new[]{new ProjectFolderTemplateItem("Other",true)}),"unapproved template label rejected");
   File.WriteAllText(Path.Combine(made.ProjectDirectory,".crc-project-identity"),"wrong identity");
   Refuse(()=>ProductionProjectFolderCreationCandidate.CreateFixtureFolders(writer,writerId,"PRJ-000002",optional),"altered project identity stops setup");
   check(File.ReadAllText(drawing)=="retain drawing","identity failure leaves existing files unchanged");
   var workflowProfile=Directory.CreateDirectory(Path.Combine(root,"workflow-profile")).FullName;
   var workflowProjects=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(root,"workflow-projects"));
   var workflow=ProductionStorageBoundary.Review(workflowProfile,workflowProjects,backup);
   var workflowId=ProductionWorkspaceIdentityCandidate.InitializeNewFixture(workflow);
   Refuse(()=>LocalPractice.OpenProductionFixture(workflow,Guid.NewGuid().ToString("N")),"fixture service rejects wrong workspace identity");
   var service=LocalPractice.OpenProductionFixture(workflow,workflowId);
   const string pw="Synthetic-production-fixture-passphrase-001";
   check(!service.IsInitialized(),"new verified fixture service opens empty base schema");
   service.Bootstrap("Synthetic production workflow","admin",pw,"CL");
   check(service.Login("admin",pw),"fixture service authenticates owner");
   var client=service.SaveClient(new Client(0,"","Business / Company","Synthetic Client","","","","","","","","","","","Active"));
   var proposal=service.CreateProposal(new(client,"Synthetic","Site","Scope",100m));
   var issued=ConflictReviewTests.Issue(service,proposal,1);
   var projectId=service.RecordProposalDecision(proposal,issued,true,"Synthetic").ProjectId!.Value;
   Refuse(()=>service.SetupProductionFixtureFolders(projectId,ProjectFolderTemplate.Defaults),"pending project cannot create engineering folders manually");
   Refuse(()=>service.ProvisionConfiguredFoldersAfterStart(projectId),"pending project cannot trigger automatic provisioning");
   check(service.ReadConfiguredProjectFolder(projectId)==null,"pending project has no engineering directory");
   void AuthorizeFolderProject(long id,string hash)
   {
    var agreement=service.RecordSignedAgreement(id,hash,"test.pdf","%PDF-1.7\nSynthetic folder fixture\n%%EOF"u8.ToArray(),"Synthetic reviewed",true);
    ConflictReviewTests.Clear(service,id);
    check(service.AuthorizeProjectStart(id,hash,agreement.Id,agreement.PdfHash,true,"Synthetic start")=="Active","folder fixture explicitly authorized before engineering creation");
   }
   AuthorizeFolderProject(projectId,issued);
   var setup=service.SetupProductionFixtureFolders(projectId,ProjectFolderTemplate.Defaults);
   check(service.ReadConfiguredProjectFolder(projectId)==setup.ProjectDirectory,"authorized folder lookup returns exact marked project path");
   var originalFolder=setup.ProjectDirectory;
   var renameFixtureNumber=Path.GetFileName(originalFolder);
   var renamedFolder=Path.Combine(Path.GetDirectoryName(originalFolder)!,renameFixtureNumber+" - 123 Main Street");
   Directory.Move(originalFolder,renamedFolder);
   check(service.ReadConfiguredProjectFolder(projectId)==renamedFolder,"renamed descriptive suffix resolves using original project number and marker");
   var renamedDrawing=Path.Combine(renamedFolder,"Structural DWGs","rename-preservation.txt");
   File.WriteAllText(renamedDrawing,"preserve after rename");
   var renamedSetup=service.SetupProductionFixtureFolders(projectId,ProjectFolderTemplate.Defaults);
   check(renamedSetup.ProjectDirectory==renamedFolder&&renamedSetup.Created==0&&!Directory.Exists(originalFolder)&&File.ReadAllText(renamedDrawing)=="preserve after rename","repeat setup after rename preserves contents without recreating original folder");
   var editedFolder=Path.Combine(Path.GetDirectoryName(originalFolder)!,renameFixtureNumber+" - Revised  Address - Phase 2");
   Directory.Move(renamedFolder,editedFolder);
   check(service.ReadConfiguredProjectFolder(projectId)==editedFolder,"edited descriptive text does not invalidate project association");
   var duplicateFolder=Path.Combine(Path.GetDirectoryName(originalFolder)!,renameFixtureNumber+" - Duplicate");
   WorkspaceConfidentiality.EnsureWorkspaceDirectory(duplicateFolder);
   Refuse(()=>service.ReadConfiguredProjectFolder(projectId),"duplicate project number blocks automatic selection even if one folder is marked");
   Refuse(()=>service.SetupProductionFixtureFolders(projectId,ProjectFolderTemplate.Defaults),"duplicate project number blocks repeated setup");
   Directory.Delete(duplicateFolder);
   var wrongNumberFolder=Path.Combine(Path.GetDirectoryName(originalFolder)!,renameFixtureNumber+"0 - Other");
   Directory.Move(editedFolder,wrongNumberFolder);
   Refuse(()=>service.ReadConfiguredProjectFolder(projectId),"changed project number cannot be matched by partial prefix");
   Directory.Move(wrongNumberFolder,originalFolder);
   check(service.ReadConfiguredProjectFolder(projectId)==originalFolder&&File.ReadAllText(Path.Combine(originalFolder,"Structural DWGs","rename-preservation.txt"))=="preserve after rename","removing suffix restores number-only lookup without data loss");
   check(Path.GetFileName(Path.GetDirectoryName(setup.ProjectDirectory))==DateTime.Today.ToString("yyyy",System.Globalization.CultureInfo.InvariantCulture),"default layout creates the assigned numbering year directory");
   check(setup.Created==9&&Path.GetFileName(setup.ProjectDirectory)==DateTime.Today.ToString("yy",System.Globalization.CultureInfo.InvariantCulture)+"-0001","authenticated project setup derives number from accepted project");
   check(service.SetupProductionFixtureFolders(projectId,ProjectFolderTemplate.Defaults).Existing==9,"authorized retry preserves existing folders");
   var initialPreferences=service.ReadConfiguredFolderPreferences();
   check(!initialPreferences.Automatic&&initialPreferences.Revision==0,"folder automation is opt-in for existing workspaces");
   var preferred=ProjectFolderTemplate.Defaults.Append(new ProjectFolderTemplateItem("Custom Design Files",true)).ToArray();
   var savedPreferences=service.SaveConfiguredFolderPreferences(initialPreferences.Revision,true,preferred);
   check(savedPreferences.Revision==1&&savedPreferences.Automatic&&savedPreferences.Template.SequenceEqual(preferred),"administrator saves preferred folder names and automatic option");
   Refuse(()=>service.SaveConfiguredFolderPreferences(0,true,preferred),"stale folder preferences cannot overwrite current selection");
   check(service.ReadConfiguredProjectFolder(projectId)==setup.ProjectDirectory&&!Directory.Exists(Path.Combine(setup.ProjectDirectory,"Custom Design Files")),"preference save never moves or alters existing folders");
   var reopenedPreferences=LocalPractice.OpenProductionFixture(workflow,workflowId);check(reopenedPreferences.Login("admin",pw)&&reopenedPreferences.ReadConfiguredFolderPreferences().Template.SequenceEqual(preferred),"custom folder preferences persist across workspace reopen");reopenedPreferences.Logout();

   // These additional folder fixtures use the same authorized service.
   var oldProposal=service.CreateProposal(new(client,"Synthetic legacy flat folder","Site","Scope",100m));
   var oldIssued=ConflictReviewTests.Issue(service,oldProposal,1);
   var oldProject=service.RecordProposalDecision(oldProposal,oldIssued,true,"Synthetic").ProjectId!.Value;
   AuthorizeFolderProject(oldProject,oldIssued);
   var oldNumber=service.SearchPendingProjects().Single(x=>x.Id==oldProject).Number;
   var legacyFolder=ProductionProjectFolderCreationCandidate.CreateFixtureFolders(workflow,workflowId,oldNumber,ProjectFolderTemplate.Defaults);
   check(service.ReadConfiguredProjectFolder(oldProject)==legacyFolder.ProjectDirectory,"old verified flat folder is discovered without moving it");
   check(service.SetupProductionFixtureFolders(oldProject,ProjectFolderTemplate.Defaults).ProjectDirectory==legacyFolder.ProjectDirectory&&!Directory.Exists(ProductionProjectFolderPolicy.ResolveProjectDirectory(workflow,oldNumber,true)),"legacy flat location is pinned on retry rather than duplicated");
   var flatSettings=service.SaveConfiguredFolderPreferences(savedPreferences.Revision,true,preferred,false);
   check(!flatSettings.OrganizeByYear&&service.ReadConfiguredProjectFolder(projectId)==setup.ProjectDirectory,"switching to flat leaves established annual path unchanged");
   var flatProposal=service.CreateProposal(new(client,"Synthetic new flat folder","Site","Scope",100m));
   var flatIssued=ConflictReviewTests.Issue(service,flatProposal,1);
   var flatProject=service.RecordProposalDecision(flatProposal,flatIssued,true,"Synthetic").ProjectId!.Value;
   AuthorizeFolderProject(flatProject,flatIssued);
   var flatSetup=service.SetupProductionFixtureFolders(flatProject,ProjectFolderTemplate.Defaults);
   check(Path.GetDirectoryName(flatSetup.ProjectDirectory)==workflowProjects,"new project uses selected flat layout");
   var yearSettings=service.SaveConfiguredFolderPreferences(flatSettings.Revision,true,preferred,true);
   check(yearSettings.OrganizeByYear&&service.ReadConfiguredProjectFolder(flatProject)==flatSetup.ProjectDirectory,"returning to annual layout keeps flat project location");
   Directory.Move(setup.ProjectDirectory,setup.ProjectDirectory+"-offline");
   Refuse(()=>service.ReadConfiguredProjectFolder(projectId),"missing established folder reports unavailable");
   Refuse(()=>service.SetupProductionFixtureFolders(projectId,ProjectFolderTemplate.Defaults),"missing established folder is not silently recreated");
   check(!Directory.Exists(setup.ProjectDirectory),"missing established path remains absent until reconciled");
   Directory.Move(setup.ProjectDirectory+"-offline",setup.ProjectDirectory);
   check(service.ReadConfiguredProjectFolder(projectId)==setup.ProjectDirectory,"restored original folder remains usable");
   Refuse(()=>service.SetupProductionFixtureFolders(long.MaxValue,ProjectFolderTemplate.Defaults),"unknown project cannot create folders");
   using(var sql=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=workflow.DatabasePath,Pooling=false}.ToString()))
   {
    sql.Open();using var command=sql.CreateCommand();
    command.CommandText="SELECT count(*) FROM audit_events WHERE action='ProductionFixtureFolderSetupCompleted'";
    check(Convert.ToInt64(command.ExecuteScalar())==5,"successful project setup including renamed-folder retry records completion audit");
    command.CommandText="UPDATE role_permissions SET allowed=0 WHERE permission_code='Projects.Setup'";
    command.ExecuteNonQuery();
   }
   try{service.SetupProductionFixtureFolders(projectId,ProjectFolderTemplate.Defaults);throw new Exception("FAIL: revoked setup grant accepted");}
   catch(UnauthorizedAccessException){check(true,"revoked setup grant refuses folder operation");}
   service.Logout();
   try{service.SetupProductionFixtureFolders(projectId,ProjectFolderTemplate.Defaults);throw new Exception("FAIL: unauthenticated setup");}
   catch(UnauthorizedAccessException){check(true,"logged out user cannot create folders");}
   try{service.ReadConfiguredProjectFolder(projectId);throw new Exception("FAIL: unauthenticated folder lookup");}catch(UnauthorizedAccessException){check(true,"logged out user cannot read folder path");}
   var savedMarker=File.ReadAllText(workflow.IdentityMarkerPath);
   File.WriteAllText(workflow.IdentityMarkerPath,"CRC-PRACTICE-PRODUCTION-V1:"+Guid.NewGuid().ToString("N"));
   Refuse(()=>service.IsInitialized(),"subsequent connection refuses changed workspace marker");
   File.WriteAllText(workflow.IdentityMarkerPath,savedMarker);
   check(LocalPractice.OpenProductionFixture(workflow,workflowId).IsInitialized(),"existing initialized fixture reopens without migration");
   var savedLayout=ProductionWorkspaceIdentityCandidate.ReadStoredLayout(workflowProfile,workflowId);
   check(savedLayout.ProjectRoot==workflowProjects&&savedLayout.BackupRoot==backup,"persisted settings recover reviewed project and backup paths");
   check(LocalPractice.ReopenProductionFixture(workflowProfile,workflowId).IsInitialized(),"normal fixture reopen uses stored paths without directory selection");
   var otherBackup=Directory.CreateDirectory(Path.Combine(root,"other-backup")).FullName;
   var overrideLayout=ProductionStorageBoundary.Review(workflowProfile,workflowProjects,otherBackup);
   Refuse(()=>LocalPractice.OpenProductionFixture(overrideLayout,workflowId),"caller cannot override persisted backup location");
   using(var sql=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=workflow.DatabasePath,Pooling=false}.ToString()))
   {
    sql.Open();using var command=sql.CreateCommand();
    command.CommandText="UPDATE production_storage_settings SET backup_root=$root WHERE singleton=1";
    command.Parameters.AddWithValue("$root",workflowProjects);command.ExecuteNonQuery();
    Refuse(()=>service.IsInitialized(),"active connection refuses changed settings");
    Refuse(()=>LocalPractice.ReopenProductionFixture(workflowProfile,workflowId),"reopen refuses overlapping stored roots");
    command.Parameters[0].Value=backup;command.ExecuteNonQuery();
   }
   check(LocalPractice.ReopenProductionFixture(workflowProfile,workflowId).IsInitialized(),"restored fixture settings permit reopen");
   // Work only on a closed synthetic copy of the initialized fixture.
   var identityReviewRoot=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(root,"identity-review"));
   var identityReviewPath=Path.Combine(identityReviewRoot,"copy.db");
   var identitySourceBytes=File.ReadAllBytes(workflow.DatabasePath);
   File.Copy(workflow.DatabasePath,identityReviewPath,false);
   var identityStage=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(root,"identity-stage"));
   var identitySourceHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(identitySourceBytes)).ToLowerInvariant();
   Refuse(()=>InstallerUpgradeRehearsalCandidate.Run(workflow.DatabasePath,identitySourceHash,identityStage,49),"generic synthetic rehearsal refuses identity-marked database before staging");
   check(!Directory.EnumerateFileSystemEntries(identityStage).Any(),"identity rejection creates no staging copy");

   using(var identityDb=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=identityReviewPath,Pooling=false,ForeignKeys=true}.ToString()))
   {
    identityDb.Open();using var command=identityDb.CreateCommand();
    command.CommandText="PRAGMA trusted_schema=OFF";command.ExecuteNonQuery();
    using var identityTx=identityDb.BeginTransaction(deferred:false);
    command.Transaction=identityTx;
    ProductionWorkspaceIdentityCandidate.VerifyMigrationIdentity(identityDb,identityTx,workflowId,workflow,47,false);
    check(true,"schema 47 identity and retained roots qualify for isolated migration review");
    _=EffortBudgetMigrationCandidate.Apply(identityDb,identityTx);
    ProductionWorkspaceIdentityCandidate.VerifyMigrationIdentity(identityDb,identityTx,workflowId,workflow,48,false);
    check(true,"schema 48 migration identity and budget evidence preserved");
    _=DocumentRegisterMigrationCandidate.Apply(identityDb,identityTx);
    ProductionWorkspaceIdentityCandidate.VerifyMigrationIdentity(identityDb,identityTx,workflowId,workflow,49,false);
    check(true,"schema 49 migration identity and document evidence preserved");
    Refuse(()=>ProductionWorkspaceIdentityCandidate.VerifyMigrationIdentity(identityDb,identityTx,workflowId,workflow,48,false),"migration identity refuses wrong expected schema");
    Refuse(()=>ProductionWorkspaceIdentityCandidate.VerifyMigrationIdentity(identityDb,identityTx,Guid.NewGuid().ToString("N"),workflow,49,false),"migration identity refuses foreign workspace");
    Refuse(()=>ProductionWorkspaceIdentityCandidate.VerifyMigrationIdentity(identityDb,identityTx,workflowId,overrideLayout,49,false),"migration identity refuses changed retained roots");
    Refuse(()=>ProductionWorkspaceIdentityCandidate.VerifyConnectionIdentity(identityDb,identityTx,workflowId),"ordinary startup gate still refuses schema 49");
    Refuse(()=>ProductionWorkspaceIdentityCandidate.VerifyMigrationIdentity(identityDb,identityTx,workflowId,workflow,49,true),"live identity cannot qualify as recovery identity");
    command.CommandText="PRAGMA application_id="+ProductionWorkspaceIdentityCandidate.RecoveryApplicationId;command.ExecuteNonQuery();
    ProductionWorkspaceIdentityCandidate.VerifyMigrationIdentity(identityDb,identityTx,workflowId,workflow,49,true);
    check(true,"explicit schema 49 recovery identity review preserves workspace binding");
    Refuse(()=>ProductionWorkspaceIdentityCandidate.VerifyMigrationIdentity(identityDb,identityTx,workflowId,workflow,49,false),"recovery identity cannot qualify as live workspace");
    identityTx.Rollback();
   }
   check(identitySourceBytes.SequenceEqual(File.ReadAllBytes(workflow.DatabasePath)),"identity migration review leaves original fixture bytes unchanged");

   File.Delete(workflow.DatabasePath);
   Refuse(()=>service.IsInitialized(),"missing database not recreated by fixture service");
   check(!File.Exists(workflow.DatabasePath),"fixture service preserves missing database state");
   var offlineProfile=Directory.CreateDirectory(Path.Combine(root,"offline-profile")).FullName;
   var offlineProjects=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(root,"offline-projects"));
   var offlineBackup=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(root,"offline-backup"));
   var offline=ProductionStorageBoundary.Review(offlineProfile,offlineProjects,offlineBackup);
   var offlineId=ProductionWorkspaceIdentityCandidate.InitializeNewFixture(offline);
   check(offline.VerifyBackupDestination()==offlineBackup,"available protected backup destination qualifies for path review");
   Directory.Delete(offlineBackup);
   Refuse(()=>offline.VerifyBackupDestination(),"missing backup destination refused at backup time");
   check(!LocalPractice.ReopenProductionFixture(offlineProfile,offlineId).IsInitialized(),"offline backup does not prevent normal database reopen");
   var offlineMade=ProductionProjectFolderCreationCandidate.CreateFixtureFolders(offline,offlineId,"PRJ-000001",ProjectFolderTemplate.Defaults);
   check(offlineMade.Created==9&&!Directory.Exists(offlineBackup),"offline backup does not prevent project folder creation or cause replacement");
   Refuse(()=>ProductionStorageBoundary.ReviewForDailyUse(offlineProfile,offlineProjects,offlineProjects),"offline policy retains overlap rejection");
   Refuse(()=>ProductionStorageBoundary.ReviewForDailyUse(offlineProfile,offlineProjects,Path.Combine(root,"..","invalid")),"offline policy rejects ambiguous path");
   Refuse(()=>ProductionStorageBoundary.ReviewForDailyUse(offlineProfile,offlineProjects,@"\\server\share\backup"),"offline policy rejects UNC path");
   Refuse(()=>ProductionStorageBoundary.ReviewForDailyUse(offlineProfile,offlineProjects,Path.GetPathRoot(offlineBackup)!),"offline policy rejects drive root");
   File.WriteAllText(offlineBackup,"not a backup directory");
   Refuse(()=>offline.VerifyBackupDestination(),"backup file collision refused");
   check(File.ReadAllText(offlineBackup)=="not a backup directory","backup collision remains unchanged");
   File.Delete(offlineBackup);
   WorkspaceConfidentiality.EnsureWorkspaceDirectory(offlineBackup);
   check(offline.VerifyBackupDestination()==offlineBackup,"restored protected backup path qualifies without settings change");
   // Keep nested acceptance + recovery staging fixture paths within SQLite's
   // ordinary Windows path budget. Long-path support is not assumed.
   // Fixed-profile startup is exercised only under disposable roots.
   // Separate unused first-run fixture for the owner's initial path correction.
   var correctionProfile=Directory.CreateDirectory(Path.Combine(parent,"pc")).FullName;
   var correctionProjects=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(parent,"pc-projects"));
   var correctionBackups=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(parent,"pc-backups"));
   var correction=ProductionWorkspaceStartupCandidate.CreateNew(correctionProfile,correctionProjects,correctionBackups).Service;
   correction.BootstrapConfiguredFirm("Synthetic storage correction","owner",pw,"QA","Standard",automaticProjectFolders:true);
   check(correction.Login("owner",pw),"unused initial storage correction fixture authenticated");
   var initialFolderPolicy=correction.ReadConfiguredFolderPreferences();
   check(initialFolderPolicy.Revision==0&&initialFolderPolicy.Automatic&&initialFolderPolicy.OrganizeByYear&&initialFolderPolicy.AutomaticAdministrativeFolders,"new configured firm defaults to automatic annual folder provisioning");
   var childRoot=Path.Combine(correctionProjects,"Engineering");
   Refuse(()=>correction.ReviewNewProjectStorageRoot(correctionBackups),"unused root cannot overlap backup");
   var forbidden=Path.Combine(correctionProfile,"CRC Practice Manager INTEGRATED ACCEPTANCE");
   Refuse(()=>correction.ReviewNewProjectStorageRoot(forbidden),"proposed production location cannot use integrated acceptance namespace");
   File.WriteAllText(Path.Combine(correctionProjects,"preserve.txt"),"preserve");
   Refuse(()=>correction.ReviewNewProjectStorageRoot(childRoot),"nested initial correction refuses existing file content");
   File.Delete(Path.Combine(correctionProjects,"preserve.txt")); // synthetic fixture only
   check(correction.ReviewNewProjectStorageRoot(childRoot).ProposedRoot==childRoot&&!Directory.Exists(childRoot),"unused nested root preflight is read-only");
   Refuse(()=>correction.ChangeConfiguredEngineeringRoot(0,childRoot,false),"new directory creation requires confirmation");
   check(!Directory.Exists(childRoot),"unconfirmed save creates nothing");
   var corrected=correction.ChangeConfiguredEngineeringRoot(0,childRoot,true);
   check(corrected.EngineeringRoot==childRoot&&Directory.Exists(childRoot)&&WorkspaceConfidentiality.HasRestrictedDirectoryAcl(childRoot)&&correction.ReadConfiguredProjectRoot()==childRoot,"confirmed unused child root is created safely and recorded");
   Refuse(()=>correction.ReviewNewProjectStorageRoot(correctionProjects),"second overlapping root change is refused");
   var missingAdmin=Path.Combine(parent,"pc-admin");
   var adminCreated=correction.SaveAdministrativeFolderSettings(corrected.Revision,missingAdmin,true);
   check(adminCreated.AdministrativeRoot==missingAdmin&&WorkspaceConfidentiality.HasRestrictedDirectoryAcl(missingAdmin),"administrative settings safely create new dedicated directory");
   correction.Logout();
   var correctedReopen=ProductionWorkspaceStartupCandidate.Reopen(correctionProfile).Service;
   check(correctedReopen.Login("owner",pw)&&correctedReopen.ReadConfiguredProjectRoot()==childRoot&&correctedReopen.ReadConfiguredFolderPreferences().AdministrativeRoot==missingAdmin,"initial path correction and administrative root persist after restart");
   check(correctedReopen.ReadConfiguredFolderPreferences().Automatic,"initial automatic policy persists across storage settings and restart");
   var overridden=correctedReopen.SaveConfiguredFolderPreferences(adminCreated.Revision,false,ProjectFolderTemplate.Defaults);
   check(!overridden.Automatic&&!correctedReopen.ReadConfiguredFolderPreferences().Automatic,"explicit saved company preference overrides fresh automatic default");
   var originalBackup=correctedReopen.CreateManagedBackup();
   var originalBackupPath=Path.Combine(correctionBackups,originalBackup.FileName);
   var prospectiveBackup=Path.Combine(parent,"pc-backup-new");
   Refuse(()=>correctedReopen.ChangeManagedBackupDestination(0,prospectiveBackup,false),"backup location change requires confirmation");
   Refuse(()=>correctedReopen.ChangeManagedBackupDestination(0,missingAdmin,true),"backup root cannot overlap administrative root");
   Refuse(()=>correctedReopen.ChangeManagedBackupDestination(0,childRoot,true),"backup root cannot overlap corrected engineering root");
   check(!Directory.Exists(prospectiveBackup),"failed backup location changes create no new destination");
   // Original destination offline; configuration must not need to write there.
   var offlineOriginal=correctionBackups+"-offline";
   Directory.Move(correctionBackups,offlineOriginal);
   var newBackupSettings=correctedReopen.ChangeManagedBackupDestination(0,prospectiveBackup,true);
   check(newBackupSettings.Revision==1&&correctedReopen.ReadManagedBackupDestination()==prospectiveBackup&&correctedReopen.ReadManagedBackupHistory().Single()==originalBackup,"offline original destination does not prevent prospective change or erase history");
   var newBackup=correctedReopen.CreateManagedBackup();
   check(newBackup.DestinationRoot==prospectiveBackup&&File.Exists(Path.Combine(prospectiveBackup,newBackup.FileName)),"new managed backup is written to new destination with exact receipt location");
   Refuse(()=>correctedReopen.ChangeManagedBackupDestination(0,Path.Combine(parent,"pc-backup-stale"),true),"stale destination revision refused");
   Refuse(()=>correctedReopen.ReviewNewProjectStorageRoot(prospectiveBackup),"new backup root excluded from engineering selection");
   Refuse(()=>correctedReopen.SaveAdministrativeFolderSettings(overridden.Revision,prospectiveBackup,true),"new backup root excluded from administrative selection");
   Directory.Move(offlineOriginal,correctionBackups);
   var verifiedOriginal=correctedReopen.VerifyManagedBackup(originalBackup.FileName);
   check(verifiedOriginal.Sha256==originalBackup.Sha256&&File.Exists(originalBackupPath)&&Path.GetDirectoryName(verifiedOriginal.Path)==prospectiveBackup,"historical backup verified from original location into separate current recovery destination");
   check(correctedReopen.VerifyManagedBackup(newBackup.FileName).Sha256==newBackup.Sha256,"new destination backup also verifies");
   correctedReopen.Logout();
   var changedBackupReopen=ProductionWorkspaceStartupCandidate.Reopen(correctionProfile).Service;
   check(changedBackupReopen.Login("owner",pw)&&changedBackupReopen.ReadBackupDestinationSettings()==newBackupSettings&&changedBackupReopen.ReadManagedBackupHistory().Count==2,"backup location and historical receipts persist across restart");
   var initialUnified=changedBackupReopen.ReadConfiguredFolderPreferences();
   Refuse(()=>changedBackupReopen.SaveUnifiedStorageSettings(initialUnified.Revision,1,childRoot,childRoot,prospectiveBackup,true,true,true,true),"unified settings reject overlapping roots before changes");
   check(changedBackupReopen.ReadConfiguredFolderPreferences().Revision==initialUnified.Revision,"failed unified settings preserve revision");
   var unifiedAdmin=Path.Combine(parent,"pc-admin-unified");var unifiedBackup=Path.Combine(parent,"pc-backup-unified");
   var unified=changedBackupReopen.SaveUnifiedStorageSettings(initialUnified.Revision,1,childRoot,unifiedAdmin,unifiedBackup,true,false,true,true);
   check(unified.Folders.Revision==initialUnified.Revision+1&&unified.Folders.AdministrativeRoot==unifiedAdmin&&unified.Folders.Automatic&&!unified.Folders.AutomaticAdministrativeFolders&&unified.Backup.Root==unifiedBackup&&Directory.Exists(unifiedAdmin)&&Directory.Exists(unifiedBackup),"one storage save commits preferences and new protected roots");
   check(changedBackupReopen.ReadManagedBackupHistory().Count==2,"unified storage change preserves historical backups");
   changedBackupReopen.Logout();
   var startupProfile=Directory.CreateDirectory(Path.Combine(parent,"ps")).FullName;
   var startupProjects=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(parent,"ps-projects"));
   var startupBackups=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(parent,"ps-backups"));
   var startupControl=Path.Combine(startupProfile,"CRC Practice Manager WORKSPACE");
   var startupData=Path.Combine(startupProfile,"CRC Practice Manager DATA");
   Refuse(()=>ProductionWorkspaceStartupCandidate.Reopen(startupProfile),"first-run reopen does not silently initialize");
   check(!Directory.Exists(startupControl)&&!Directory.Exists(startupData),"missing startup leaves control and data absent");
   File.WriteAllText(Path.Combine(startupProjects,"existing.txt"),"retain");
   Refuse(()=>ProductionWorkspaceStartupCandidate.CreateNew(startupProfile,startupProjects,startupBackups),"first-run refuses existing project contents");
   check(!Directory.Exists(startupControl)&&!Directory.Exists(startupData),"invalid roots leave startup unchanged");
   File.Delete(Path.Combine(startupProjects,"existing.txt")); // disposable test only
   var firstRun=ProductionWorkspaceStartupCandidate.CreateNew(startupProfile,startupProjects,startupBackups);
   check(!firstRun.Service.IsInitialized(),"first-run fixed profile creates blank company workspace");
   firstRun.Service.BootstrapConfiguredFirm("Independent synthetic firm","owner",pw,"ENG","Standard");
   check(firstRun.Service.Login("owner",pw)&&firstRun.Service.FirmName()=="Independent synthetic firm","first-run retains operator-supplied company and credentials");
   firstRun.Service.Logout();
   try{_=firstRun.Service.ReadManagedBackupDestination();throw new Exception("FAIL: signed-out backup location");}catch(UnauthorizedAccessException){check(true,"signed-out session cannot inspect protected backup destination");}
   var startupDatabase=Path.Combine(startupData,"practice.db");
   var startupBytes=File.ReadAllBytes(startupDatabase);
   Refuse(()=>ProductionWorkspaceStartupCandidate.CreateNew(startupProfile,startupProjects,startupBackups),"existing fixed profile cannot be reinitialized");
   check(File.ReadAllBytes(startupDatabase).SequenceEqual(startupBytes),"repeat first-run preserves database bytes");
   var firstReopen=ProductionWorkspaceStartupCandidate.Reopen(startupProfile);
   check(firstReopen.Identity==firstRun.Identity&&firstReopen.Service.IsInitialized()&&firstReopen.Service.Login("owner",pw),"fixed startup reopens original company");
   check(firstReopen.Service.ReadFirmComplianceMode()=="Standard","first-run standard policy persists across ordinary reopen");
   var standardBackup=firstReopen.Service.CreateConfiguredAcceptanceBackup();var standardRestore=firstReopen.Service.VerifyConfiguredAcceptanceBackup(standardBackup.Path,standardBackup.Sha256);
   check(standardRestore.Sha256==standardBackup.Sha256&&standardRestore.Projects==0,"standard workspace backup and isolated restore verified");
   check(firstReopen.Service.ReadManagedBackupHistory().Count==0,"legacy backups do not gain invented original digests");
   check(firstReopen.Service.ReadManagedBackupDestination()==startupBackups,"authorized owner sees exact verified backup location");
   var backupPeer=ProductionWorkspaceStartupCandidate.Reopen(startupProfile).Service;
   check(backupPeer.Login("owner",pw),"independent authorized backup session for coordination");
   using(firstReopen.Service.AcquireManagedBackupOperation())
   {
    void Busy(Action action,string label){try{action();throw new Exception("FAIL: "+label);}catch(IOException){check(true,label);}}
    Busy(()=>backupPeer.CreateManagedBackup(),"second session cannot create competing managed manual backup");
    Busy(()=>backupPeer.CreateManagedBackupIfDue(),"second session cannot execute competing automatic backup slot");
    Busy(()=>backupPeer.SaveManagedBackupSchedule(0,BackupSchedule.Suggested),"second session cannot change schedule during backup operation");
    check(backupPeer.ReadManagedBackupHistory().Count==0&&backupPeer.ReadManagedBackupSchedule().Revision==0,"contended backup leaves history and settings unchanged");
   }
   backupPeer.Logout();
   check(File.Exists(Path.Combine(startupData,"managed-backup.lock"))&&new FileInfo(Path.Combine(startupData,"managed-backup.lock")).Length==0,"backup coordination file survives handle release without recording stale busy state");
   var managed=firstReopen.Service.CreateManagedBackupIfDue();
   check(managed!=null&&firstReopen.Service.ReadManagedBackupHistory().Count==1,"due managed backup saves original digest in protected history");
   check(firstReopen.Service.CreateManagedBackupIfDue()==null,"daily backup avoids duplicate copy within interval");
   var managedRestore=firstReopen.Service.VerifyManagedBackup(managed!.FileName);
   check(managed.WorkflowSha256!=null&&managedRestore.WorkflowPreferencesPath!=null&&File.Exists(managedRestore.WorkflowPreferencesPath),"managed restore includes verified workflow settings bundle even with no custom preferences");
   check(managedRestore.Sha256==managed.Sha256&&managedRestore.Projects==0,"managed restore retrieves original digest without manual entry");
   var managedSource=Path.Combine(startupBackups,managed.FileName);
   File.Move(managedSource,managedSource+".offline");
   Refuse(()=>firstReopen.Service.CreateManagedBackupIfDue(),"missing recent backup is not reported current");
   File.Move(managedSource+".offline",managedSource);
   Refuse(()=>firstReopen.Service.VerifyManagedBackup("../practice.db"),"managed restore rejects caller path");
   var folderService=firstReopen.Service;
   var folderClient=folderService.SaveClient(new Client(0,"","Business / Company","Synthetic Folder Client","","","","","","","","","","","Active"));
   var folderProposal=folderService.CreateProposal(new(folderClient,"Synthetic folder setup","Site","Scope",100m));
   var folderScreen=new ConflictReviewInput("Test City","No","No","No","No","Synthetic no known conflict.");
   check(folderService.RecordProposalConflictReview(folderProposal,1,null,folderScreen,true).Disposition=="Clear","standard fixture proposal clear");
   var folderHash=folderService.RecordProposalIssued(folderProposal,1);
   var folderProject=folderService.RecordProposalDecision(folderProposal,folderHash,true,"Synthetic").ProjectId!.Value;
   var folderAgreement=folderService.RecordSignedAgreement(folderProject,folderHash,"test.pdf","%PDF-1.7\nSynthetic fixture\n%%EOF"u8.ToArray(),"Reviewed",true);
   check(folderService.ConfirmInitialProjectScreening(folderProject,folderService.ReadInitialScreeningConfirmation(folderProject)!,true)=="Clear","automatic folder fixture screening clear");
   check(folderService.AuthorizeProjectStart(folderProject,folderHash,folderAgreement.Id,folderAgreement.PdfHash,true,"Synthetic start")=="Active","automatic folder fixture authorized");
   check(folderService.ProvisionConfiguredFoldersAfterStart(folderProject)=="Automatic folder creation is disabled."&&folderService.ReadConfiguredProjectFolder(folderProject)==null,"disabled automation writes no folders");
   var customFolderTemplate=new[]{new ProjectFolderTemplateItem("Structural DWGs",true),new ProjectFolderTemplateItem("Custom Deliverables",true)};
   folderService.SaveConfiguredFolderPreferences(0,true,customFolderTemplate);
   var provisioned=folderService.ProvisionConfiguredFoldersAfterStart(folderProject);
   var folderPath=folderService.ReadConfiguredProjectFolder(folderProject)!;
   check(provisioned.StartsWith("Project folders ready:",StringComparison.Ordinal)&&Directory.Exists(Path.Combine(folderPath,"Custom Deliverables")),"authorized project provisions saved customized folder template");
   var customFile=Path.Combine(folderPath,"Custom Deliverables","existing.txt");File.WriteAllText(customFile,"preserve");
   folderService.ProvisionConfiguredFoldersAfterStart(folderProject);
   check(File.ReadAllText(customFile)=="preserve","automatic provisioning retry preserves existing files");
   var preferencePath=Path.Combine(startupData,"folder-preferences","000001.json");
   var preferenceBytes=File.ReadAllBytes(preferencePath);
   File.AppendAllText(preferencePath," ");
   Refuse(()=>folderService.ReadConfiguredFolderPreferences(),"modified folder preferences fail audit binding");
   File.WriteAllBytes(preferencePath,preferenceBytes);
   check(folderService.ReadConfiguredFolderPreferences().Automatic,"original verified preferences recover after fixture tamper test");
   var library=folderService.ReadConfiguredPlanningSuggestions();
   check(library.Phases.Contains("Preliminary design")&&library.Activities.Contains("Structural design"),"planning library provides suggested defaults");
   Refuse(()=>folderService.SaveConfiguredPlanningSuggestions(1,new[]{"Design","design"},new[]{"Calculations"}),"duplicate library names refused");
   var savedLibrary=folderService.SaveConfiguredPlanningSuggestions(1,new[]{"Design","Permitting"},new[]{"Calculations","Custom review"});
   check(savedLibrary.Revision==2&&savedLibrary.Automatic&&savedLibrary.Template.SequenceEqual(customFolderTemplate),"library change preserves folder automation and template");
   var readLibrary=folderService.ReadConfiguredPlanningSuggestions();
   check(readLibrary.Phases.SequenceEqual(new[]{"Design","Permitting"})&&readLibrary.Activities.SequenceEqual(new[]{"Calculations","Custom review"}),"configured activity choices are read back exactly");
   var revisedPreferences=folderService.SaveConfiguredFolderPreferences(2,true,customFolderTemplate);
   check(revisedPreferences.Activities!.SequenceEqual(readLibrary.Activities),"folder change preserves customized activity library");
   var customManaged=folderService.CreateManagedBackup();
   var customBundlePath=Path.Combine(startupBackups,customManaged.FileName)+".workflow.json";
   check(customManaged.WorkflowSha256!=null&&File.Exists(customBundlePath),"managed backup includes customized workflow preferences");
   var customRestore=folderService.VerifyManagedBackup(customManaged.FileName);
   check(customRestore.WorkflowPreferencesPath!=null&&File.ReadAllBytes(customRestore.WorkflowPreferencesPath).SequenceEqual(File.ReadAllBytes(customBundlePath)),"isolated restored companion preserves original preference bytes");
   using(var bundle=System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(customBundlePath)))
   {
    var records=bundle.RootElement.GetProperty("Records").EnumerateArray().Select(x=>x.GetBytesFromBase64()).ToArray();
    check(records.Length==3&&records[0].SequenceEqual(preferenceBytes),"companion contains exact historical settings revisions");
   }
   var originalBundle=File.ReadAllBytes(customBundlePath);
   File.AppendAllText(customBundlePath," ");
   Refuse(()=>folderService.VerifyManagedBackup(customManaged.FileName),"modified companion rejected before recovery");
   File.WriteAllBytes(customBundlePath,originalBundle);
   File.Move(customBundlePath,customBundlePath+".offline");
   Refuse(()=>folderService.VerifyManagedBackup(customManaged.FileName),"missing companion rejected before recovery");
   File.Move(customBundlePath+".offline",customBundlePath);
   check(folderService.ReadConfiguredFolderPreferences().Revision==3,"recovery never changes current company settings");
   var autoSecond=folderService.CreateManagedBackupCore(true);
   var autoNewest=folderService.CreateManagedBackupCore(true);
   var beforeRetention=folderService.ReadManagedBackupHistory();
   var candidates=ManagedBackupRetention.Candidates(beforeRetention);
   check(candidates.Count>=1&&candidates.All(x=>x.Automatic&&x.FileName!=autoNewest.FileName),"retention selects redundant automatic copies and keeps replacement");
   folderService.RetainManagedAutomaticBackups(autoNewest);
   var afterRetention=folderService.ReadManagedBackupHistory();
   check(afterRetention.Count==beforeRetention.Count&&afterRetention.Single(x=>x.FileName==customManaged.FileName).RetirementState=="Active"&&File.Exists(Path.Combine(startupBackups,customManaged.FileName)),"retention keeps manual backup and original history records");
   foreach(var retired in candidates)
   {
    var retiredPath=Path.Combine(startupBackups,retired.FileName);
    check(afterRetention.Single(x=>x.FileName==retired.FileName).RetirementState=="Retired"&&!File.Exists(retiredPath)&&!File.Exists(retiredPath+".workflow.json"),"retired automatic database and companion removed with retained audit evidence");
    Refuse(()=>folderService.VerifyManagedBackup(retired.FileName),"retired backup cannot be restored from history");
   }
   check(folderService.VerifyManagedBackup(autoNewest.FileName).WorkflowPreferencesPath!=null,"replacement remains recoverable after retention");
   var retentionDate=new DateTimeOffset(2026,11,28,12,0,0,TimeSpan.Zero);
   var syntheticHistory=Enumerable.Range(0,42).Select(i=>autoNewest with{FileName="fixture-"+i,CreatedUtc=retentionDate.AddDays(-i)}).ToArray();
   var removed=ManagedBackupRetention.Candidates(syntheticHistory);
   var kept=syntheticHistory.Except(removed).ToArray();
   check(kept.Length>=7&&kept.Length<=11&&syntheticHistory.Take(7).All(kept.Contains)&&kept.Select(x=>System.Globalization.ISOWeek.GetWeekOfYear(x.CreatedUtc.UtcDateTime)).Distinct().Count()>=4,"retention keeps seven recent daily and four represented weekly points");




   var manualFixture=customManaged with{FileName="manual-fixture"};
   var unknownFixture=autoNewest with{FileName="unclassified-fixture",WorkflowSha256=null};
   var countRemoved=ManagedBackupRetention.Candidates(syntheticHistory.Concat(new[]{manualFixture,unknownFixture}),7);
   check(countRemoved.Count==35&&syntheticHistory.Take(7).All(x=>!countRemoved.Contains(x))&&!countRemoved.Contains(manualFixture)&&!countRemoved.Contains(unknownFixture),"keep last seven counts only eligible automatic copies");
   var initialPolicy=folderService.ReadManagedBackupSchedule();
   check(initialPolicy.Revision==0,"existing workspace backup policy not silently replaced");
   var disabledPolicy=folderService.SaveManagedBackupSchedule(initialPolicy.Revision,BackupSchedule.Suggested with{Enabled=false});
   check(folderService.ReadManagedBackupSchedule()==disabledPolicy&&folderService.CreateManagedBackupIfDue()==null,"administrator can save and disable automatic scheduling without deleting backups");
   check(folderService.ReadManagedBackupHistory().SequenceEqual(afterRetention),"saving policy does not retire existing copies");
   Refuse(()=>folderService.SaveManagedBackupSchedule(0,BackupSchedule.Suggested),"stale backup settings revision rejected");
   Refuse(()=>folderService.SaveManagedBackupSchedule(disabledPolicy.Revision,BackupSchedule.Suggested with{KeepCount=0}),"invalid retention count rejected before persistence");
   var proposedRoot=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(parent,"new-project-root"));
   var rootReview=folderService.ReviewNewProjectStorageRoot(proposedRoot);
   check(rootReview.CurrentRoot==startupProjects&&rootReview.ProposedRoot==proposedRoot&&rootReview.ProjectRecords==1,"administrator can preflight a separate proposed local project root");
   check(folderService.ReadConfiguredProjectRoot()==startupProjects&&folderService.ReadConfiguredProjectFolder(folderProject)==folderPath&&!Directory.EnumerateFileSystemEntries(proposedRoot).Any(),"location preflight never changes current or existing project path");
   Refuse(()=>folderService.ReviewNewProjectStorageRoot(startupProjects),"preflight rejects existing project root");
   Refuse(()=>folderService.ReviewNewProjectStorageRoot(startupBackups),"preflight rejects backup root overlap");
   File.WriteAllText(Path.Combine(proposedRoot,"existing.txt"),"preserve");
   Refuse(()=>folderService.ReviewNewProjectStorageRoot(proposedRoot),"preflight refuses adoption of nonempty directory");
   check(File.ReadAllText(Path.Combine(proposedRoot,"existing.txt"))=="preserve","preflight leaves existing proposed root content intact");
   var inherited=folderService.ReadProjectFolderPreferences(folderProject);
   check(inherited.InheritsCompany&&inherited.Automatic&&inherited.Template.SequenceEqual(customFolderTemplate),"project inherits company preferences by default");
   var specialTemplate=new[]{new ProjectFolderTemplateItem("Special Project Documents",true)};
   var special=folderService.SaveProjectFolderPreferences(folderProject,inherited.Revision,false,false,specialTemplate);
   check(!special.InheritsCompany&&!special.Automatic&&special.Template.SequenceEqual(specialTemplate),"project-specific template and automation are saved");
   check(folderService.ProvisionConfiguredFoldersAfterStart(folderProject)=="Automatic folder creation is disabled."&&!Directory.Exists(Path.Combine(folderPath,"Special Project Documents")),"project override disables company automatic policy");
   Refuse(()=>folderService.SaveProjectFolderPreferences(folderProject,inherited.Revision,true,true,specialTemplate),"stale project preference edit refused");
   folderService.SetupProductionAcceptanceFolders(folderProject,specialTemplate,special.Revision);
   check(Directory.Exists(Path.Combine(folderPath,"Special Project Documents"))&&File.ReadAllText(customFile)=="preserve","custom project folder added without moving or deleting existing files");
   var companyChanged=folderService.SaveConfiguredFolderPreferences(special.Revision,true,new[]{new ProjectFolderTemplateItem("New Company Default",true)});
   check(folderService.ReadProjectFolderPreferences(folderProject).Template.SequenceEqual(specialTemplate),"company template change preserves explicit project override");
   var inheritAgain=folderService.SaveProjectFolderPreferences(folderProject,companyChanged.Revision,true,false,Array.Empty<ProjectFolderTemplateItem>());
   check(inheritAgain.InheritsCompany&&inheritAgain.Automatic&&inheritAgain.Template.Single().Name=="New Company Default"&&Directory.Exists(Path.Combine(folderPath,"Special Project Documents")),"return to company defaults never removes existing project folders");
   var adminRoot=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(parent,"administration"));
   var secondAdminRoot=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(parent,"administration-new"));
   check(AdministrativeFolderPolicy.RelativeDirectory("Proposal","26-0001",proposalOwned:true)=="2026/26-0001"&&AdministrativeFolderPolicy.RelativeDirectory("Proposal","27-0001",proposalOwned:true)=="2027/27-0001","annual administration follows original proposal numbering");
   check(folderService.ProvisionAdministrativeFolder("Project",folderProject,true)==null,"unconfigured automatic admin storage creates nothing");
   Refuse(()=>folderService.SaveAdministrativeFolderSettings(inheritAgain.Revision,startupProjects,true),"administrative root cannot overlap engineering root");
   Refuse(()=>folderService.SaveAdministrativeFolderSettings(inheritAgain.Revision,startupBackups,true),"administrative root cannot overlap backup root");
   var adminSettings=folderService.SaveAdministrativeFolderSettings(inheritAgain.Revision,adminRoot,true);
   check(adminSettings.AdministrativeRoot==adminRoot&&adminSettings.AutomaticAdministrativeFolders,"admin storage configured independently");
   var adminProposalPath=folderService.ProvisionAdministrativeFolder("Proposal",folderProposal,true)!;
   var adminProjectPath=folderService.ProvisionAdministrativeFolder("Project",folderProject,true)!;
   check(adminProposalPath==adminProjectPath&&AdministrativeFolderPolicy.ProjectSubfolders.All(x=>Directory.Exists(Path.Combine(adminProposalPath,x))),"project reuses proposal administrative folder with all four subfolders");
   check(Path.GetDirectoryName(Path.GetDirectoryName(adminProposalPath))==adminRoot&&!Directory.Exists(Path.Combine(Path.GetDirectoryName(adminProposalPath)!,"Projects"))&&!Directory.Exists(Path.Combine(Path.GetDirectoryName(adminProposalPath)!,"Proposals")),"administration has only year and proposal number directories");
   check(Directory.Exists(Path.Combine(adminProjectPath,"Issued Invoices"))&&Directory.Exists(Path.Combine(adminProjectPath,"Signed Contracts"))&&!Directory.Exists(Path.Combine(adminProjectPath,"Invoices"))&&!Directory.Exists(Path.Combine(adminProjectPath,"Contracts")),"new admin folder names identify issued and signed documents");
   check(AdministrativeFolderPolicy.RelativeDirectory("Project","26-0001",true)=="2026/Projects/26-0001"&&AdministrativeFolderPolicy.LegacyProjectSubfolders.Contains("Invoices"),"older bound layout remains available without automatic rename");
   check(folderService.ReadAdministrativeFolder("Proposal",folderProposal)==adminProposalPath&&folderService.ReadAdministrativeFolder("Project",folderProject)==adminProjectPath,"administrative lookup uses durable record placement");
   var adminFile=Path.Combine(adminProjectPath,"Signed Contracts","synthetic-contract.txt");File.WriteAllText(adminFile,"preserve");
   check(folderService.ProvisionAdministrativeFolder("Project",folderProject)==adminProjectPath&&File.ReadAllText(adminFile)=="preserve","repeat administrative provisioning preserves existing contract files");
   Refuse(()=>folderService.ReviewNewProjectStorageRoot(adminRoot),"engineering root preflight excludes administrative storage");
   var movedDefault=folderService.SaveAdministrativeFolderSettings(adminSettings.Revision,secondAdminRoot,false);
   check(folderService.ReadAdministrativeFolder("Project",folderProject)==adminProjectPath,"new admin default does not relocate existing project records");
   var unawarded=folderService.CreateProposal(new(folderClient,"Synthetic unawarded proposal","Site","Scope",100m));
   check(folderService.ProvisionAdministrativeFolder("Proposal",unawarded,true)==null&&!Directory.EnumerateFileSystemEntries(secondAdminRoot).Any(),"disabled automatic administrative setting creates no new folders");
   var manualAdmin=folderService.ProvisionAdministrativeFolder("Proposal",unawarded)!;
   check(AdministrativeFolderPolicy.ProjectSubfolders.All(x=>Directory.Exists(Path.Combine(manualAdmin,x))),"unawarded proposal gets all four administrative subfolders");
   var originalProposal=folderService.CreateProposal(new(folderClient,"Synthetic declined proposal","Site","Scope",100m));
   var declinedPath=folderService.ProvisionAdministrativeFolder("Proposal",originalProposal)!;
   check(folderService.RecordProposalConflictReview(originalProposal,1,null,folderScreen,true).Disposition=="Clear","declined proposal screened");
   var declineHash=folderService.RecordProposalIssued(originalProposal,1);
   check(folderService.RecordProposalDecision(originalProposal,declineHash,false,"Synthetic declined").ProjectId==null&&folderService.ReadAdministrativeFolder("Proposal",originalProposal)==declinedPath,"rejected proposal retains administrative folder without consuming a project");
   var awardProposal=folderService.CreateProposal(new(folderClient,"Synthetic distinct number award","Site","Scope",100m));
   var awardPath=folderService.ProvisionAdministrativeFolder("Proposal",awardProposal)!;
   var beforeAwardFolders=Directory.EnumerateDirectories(secondAdminRoot,"*",SearchOption.AllDirectories).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
   check(folderService.RecordProposalConflictReview(awardProposal,1,null,folderScreen,true).Disposition=="Clear","distinct number award screened");
   var awardHash=folderService.RecordProposalIssued(awardProposal,1);
   var awardProject=folderService.RecordProposalDecision(awardProposal,awardHash,true,"Synthetic accepted").ProjectId!.Value;
   var assigned=folderService.SearchPendingProjects().Single(x=>x.Id==awardProject);
   var originalNumber=folderService.SearchProposals().Single(x=>x.Id==awardProposal).Number;
   check(assigned.Number!=originalNumber&&folderService.ProvisionAdministrativeFolder("Project",awardProject)==awardPath,"independent mismatched project number resolves original proposal folder");
   check(assigned.ProposalNumber==originalNumber&&folderService.SearchPendingProjects(originalNumber).Any(x=>x.Id==awardProject),"project register exposes and searches original proposal number");
   check(folderService.ReadConfiguredProjectFolder(awardProject)==null,"acceptance alone does not create engineering folders");
   Refuse(()=>folderService.SetupProductionAcceptanceFolders(awardProject,folderService.ReadProjectFolderPreferences(awardProject).Template),"pending award cannot create engineering folder before authorization");
   check(Directory.EnumerateDirectories(secondAdminRoot,"*",SearchOption.AllDirectories).OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(beforeAwardFolders),"award creates no additional administrative project directory");
   check(ProjectFolderPolicy.Overlaps(manualAdmin,secondAdminRoot)&&!ProjectFolderPolicy.Overlaps(manualAdmin,adminRoot),"new record uses new administrative default");
   Directory.Move(adminProjectPath,adminProjectPath+"-offline");
   Refuse(()=>folderService.ProvisionAdministrativeFolder("Project",folderProject),"missing established admin folder is not silently recreated");
   check(!Directory.Exists(adminProjectPath),"missing administrative path remains absent");
   Directory.Move(adminProjectPath+"-offline",adminProjectPath);
   check(File.ReadAllText(adminFile)=="preserve","original restored administrative files retained");
   var newEngineeringRoot=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(parent,"engineering-new"));
   Refuse(()=>folderService.ChangeConfiguredEngineeringRoot(movedDefault.Revision,newEngineeringRoot,false),"engineering root change requires confirmation");
   var changedEngineering=folderService.ChangeConfiguredEngineeringRoot(movedDefault.Revision,newEngineeringRoot,true);
   check(folderService.ReadConfiguredProjectRoot()==newEngineeringRoot&&folderService.ReadConfiguredProjectFolder(folderProject)==folderPath&&File.ReadAllText(customFile)=="preserve","new engineering default retains established project path and existing files");
   Refuse(()=>folderService.ChangeConfiguredEngineeringRoot(movedDefault.Revision,proposedRoot,true),"stale engineering root change refused");
   Refuse(()=>folderService.SaveAdministrativeFolderSettings(changedEngineering.Revision,newEngineeringRoot,true),"administrative settings cannot overlap new engineering root");
   var priorAwardAgreement=folderService.RecordSignedAgreement(awardProject,awardHash,"test.pdf","%PDF-1.7\nSynthetic prior pending project\n%%EOF"u8.ToArray(),"Synthetic reviewed",true);
   ConflictReviewTests.Clear(folderService,awardProject);
   check(folderService.AuthorizeProjectStart(awardProject,awardHash,priorAwardAgreement.Id,priorAwardAgreement.PdfHash,true,"Synthetic start")=="Active","earlier pending project authorized after root change");
   var priorAwardPath=folderService.SetupProductionAcceptanceFolders(awardProject,folderService.ReadProjectFolderPreferences(awardProject).Template).ProjectDirectory;
   check(ProjectFolderPolicy.Overlaps(priorAwardPath,startupProjects)&&!ProjectFolderPolicy.Overlaps(priorAwardPath,newEngineeringRoot),"earlier pending record keeps previous root even if first provision occurs after change");
   var newProposal=folderService.CreateProposal(new(folderClient,"Synthetic new engineering location","Site","Scope",100m));
   var newHash=ConflictReviewTests.Issue(folderService,newProposal,1);
   var newProject=folderService.RecordProposalDecision(newProposal,newHash,true,"Synthetic accepted").ProjectId!.Value;
   var newAgreement=folderService.RecordSignedAgreement(newProject,newHash,"test.pdf","%PDF-1.7\nSynthetic new project\n%%EOF"u8.ToArray(),"Synthetic reviewed",true);
   ConflictReviewTests.Clear(folderService,newProject);
   var pendingNumber=folderService.SearchPendingProjects().Single(x=>x.Id==newProject).Number;
   var unmarked=ProjectFolderPolicy.ResolveReference(newEngineeringRoot,ProductionProjectFolderPolicy.RelativeProjectDirectory(pendingNumber,true));
   WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.GetDirectoryName(unmarked)!);
   WorkspaceConfidentiality.EnsureWorkspaceDirectory(unmarked);
   var unrelatedProjectFile=Path.Combine(unmarked,"unrelated.txt");File.WriteAllText(unrelatedProjectFile,"retain");
   Refuse(()=>folderService.AuthorizeProjectStart(newProject,newHash,newAgreement.Id,newAgreement.PdfHash,true,"Synthetic start"),"automatic folder preflight refuses an unmarked target before authorization");
   check(folderService.ReadProjectHandoff(newProject).State=="Pending"&&!folderService.ReadProjectHandoff(newProject).HasAuthorization&&File.ReadAllText(unrelatedProjectFile)=="retain","failed start preflight retains pending state and unrelated content");
   File.Delete(unrelatedProjectFile);Directory.Delete(unmarked); // disposable fixture only
   check(folderService.AuthorizeProjectStart(newProject,newHash,newAgreement.Id,newAgreement.PdfHash,true,"Synthetic start")=="Active","new project authorized");
   check(!Directory.Exists(unmarked),"successful start preflight does not create the engineering folder");
   var newPath=folderService.SetupProductionAcceptanceFolders(newProject,folderService.ReadProjectFolderPreferences(newProject).Template).ProjectDirectory;
   check(ProjectFolderPolicy.Overlaps(newPath,newEngineeringRoot)&&!ProjectFolderPolicy.Overlaps(newPath,startupProjects),"new project provisions under new approved root");
   check(folderService.ReadConfiguredProjectFolder(newProject)==newPath&&folderService.ReadConfiguredProjectFolder(folderProject)==folderPath,"new and original project roots resolved independently");
   var reopenedAdmin=ProductionWorkspaceStartupCandidate.Reopen(startupProfile).Service;
   try{reopenedAdmin.ReadAdministrativeFolder("Project",folderProject);throw new Exception("FAIL: anonymous administrative access");}catch(UnauthorizedAccessException){check(true,"administrative access requires authentication");}
   check(reopenedAdmin.Login("owner",pw)&&reopenedAdmin.ReadConfiguredFolderPreferences().AdministrativeRoot==movedDefault.AdministrativeRoot&&reopenedAdmin.ReadAdministrativeFolder("Project",folderProject)==adminProjectPath&&reopenedAdmin.ReadConfiguredProjectRoot()==newEngineeringRoot&&reopenedAdmin.ReadConfiguredProjectFolder(folderProject)==folderPath&&reopenedAdmin.ReadConfiguredProjectFolder(newProject)==newPath,"admin default and original binding persist after reopen");
   reopenedAdmin.Logout();
   firstReopen.Service.Logout();
   var upgradeProgram=InstalledProgramBoundary.InitializeNewInstallation(startupProfile);
   string Digest(string file){using var stream=File.OpenRead(file);return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant();}
   var upgradeHash=Digest(startupDatabase);
   var initialUpgradeDirectories=Directory.EnumerateDirectories(startupBackups,"upgrade-*").Count();
   Refuse(()=>ProductionWorkspaceStartupCandidate.PrepareClosedUpgrade(startupProfile,new string('0',64)),"upgrade preparation refuses incorrect closed source digest");
   check(Directory.EnumerateDirectories(startupBackups,"upgrade-*").Count()==initialUpgradeDirectories,"wrong source digest creates no rollback artifacts");
   using(var held=upgradeProgram.AcquireExistingLease())
   {
    try{ProductionWorkspaceStartupCandidate.PrepareClosedUpgrade(startupProfile,upgradeHash);throw new Exception("FAIL: upgrade while program lease held");}
    catch(IOException){check(true,"closed upgrade cannot run while installed program lease is held");}
   }
   var upgrade=ProductionWorkspaceStartupCandidate.PrepareClosedUpgrade(startupProfile,upgradeHash);
   check(upgrade.SourceSchema==50&&upgrade.TargetSchema==53&&upgrade.Workspace==firstRun.Identity&&upgrade.PreferenceRevisions==changedEngineering.Revision,"workspace-bound upgrade preserves explicit policy identity and preference history");
   check(Digest(upgrade.RollbackPath)==upgradeHash&&Digest(startupDatabase)==upgradeHash&&Digest(upgrade.StagedPath)==upgrade.TargetHash&&File.Exists(upgrade.ReceiptPath),"verified exact rollback and separately migrated copy leave source bytes unchanged");
   using(var staged=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=upgrade.StagedPath,Mode=Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly,Pooling=false}.ToString()))
   {
    staged.Open();using var q=staged.CreateCommand();
    q.CommandText="PRAGMA application_id";check(Convert.ToInt32(q.ExecuteScalar())==ProductionWorkspaceIdentityCandidate.ApplicationId,"staged migration retains original workspace identity marker");
    q.CommandText="SELECT mode FROM firm_compliance_policy WHERE id=1";check((string?)q.ExecuteScalar()=="Standard","workspace-bound staged migration preserves Standard screening");
    q.CommandText="SELECT count(*) FROM projects";check(Convert.ToInt32(q.ExecuteScalar())==3,"workspace-bound migration retains existing awarded projects");
   }
   check(ProductionWorkspaceStartupCandidate.Reopen(startupProfile).Identity==firstRun.Identity,"original workspace still reopens at original schema after staging");
   Directory.Move(startupBackups,startupBackups+"-offline");
   Refuse(()=>ProductionWorkspaceStartupCandidate.PrepareClosedUpgrade(startupProfile,upgradeHash),"upgrade preparation refuses unavailable configured backup destination");
   check(Digest(startupDatabase)==upgradeHash,"unavailable rollback destination leaves source unchanged");
   check(ProductionWorkspaceStartupCandidate.Reopen(startupProfile).Identity==firstRun.Identity,"offline backup does not redirect or recreate workspace");
   var historyReopen=ProductionWorkspaceStartupCandidate.Reopen(startupProfile).Service;
   try{historyReopen.ReadManagedBackupHistory();throw new Exception("FAIL: unauthenticated backup history");}catch(UnauthorizedAccessException){check(true,"managed backup history requires authorization");}
   check(historyReopen.Login("owner",pw)&&historyReopen.ReadManagedBackupHistory().Count==4&&historyReopen.ReadManagedBackupHistory().Any(x=>x.FileName==managed.FileName&&x.Sha256==managed.Sha256)&&historyReopen.ReadManagedBackupHistory().Contains(customManaged),"managed original digest survives restart and offline backup media");
    check(historyReopen.ReadManagedBackupSchedule()==disabledPolicy,"backup schedule revision survives workspace restart");
   historyReopen.Logout();

   check(!Directory.Exists(startupBackups),"offline backup path is not recreated");
   Directory.Move(startupBackups+"-offline",startupBackups); // disposable fixture only
   var startupBinding=Path.Combine(startupControl,"workspace-identity.txt");
   var bindingBytes=File.ReadAllBytes(startupBinding);
   File.WriteAllText(startupBinding,"CRC-WORKSPACE-STARTUP-V1:"+Guid.NewGuid().ToString("N"));
   var beforeRefusal=File.ReadAllBytes(startupDatabase);
   Refuse(()=>ProductionWorkspaceStartupCandidate.Reopen(startupProfile),"independent startup binding mismatch refuses reopen");
   check(File.ReadAllBytes(startupDatabase).SequenceEqual(beforeRefusal),"binding refusal preserves original database");
   File.WriteAllBytes(startupBinding,bindingBytes); // disposable fixture only
   File.Delete(startupBinding);
   Refuse(()=>ProductionWorkspaceStartupCandidate.Reopen(startupProfile),"interrupted startup binding cannot reopen");
   Refuse(()=>ProductionWorkspaceStartupCandidate.CreateNew(startupProfile,startupProjects,startupBackups),"interrupted setup cannot be initialized over");
   check(File.ReadAllBytes(startupDatabase).SequenceEqual(beforeRefusal),"interrupted setup preserves existing records");
   File.WriteAllBytes(startupBinding,bindingBytes); // disposable fixture only
   var setupProfile=Directory.CreateDirectory(Path.Combine(parent,"wa")).FullName;
   var prepared=WorkspaceSetupAcceptance.Prepare(setupProfile);
   var preparedRoot=Path.Combine(setupProfile,"CRC Practice Manager WORKSPACE ACCEPTANCE",prepared.SessionId);
   check(prepared.Projects.Length==2&&prepared.Backups.Length==2&&!Directory.Exists(Path.Combine(preparedRoot,"CRC Practice Manager DATA")),"synthetic preparation creates choices but no database");
   Refuse(()=>WorkspaceSetupAcceptance.Complete(setupProfile,prepared.SessionId,startupProjects,prepared.Backups[0]),"synthetic setup refuses external project folder");
   Refuse(()=>WorkspaceSetupAcceptance.Complete(setupProfile,prepared.SessionId,prepared.Projects[0],prepared.Projects[1]),"synthetic setup refuses project folder as backup");
   Refuse(()=>WorkspaceSetupAcceptance.Reopen(setupProfile,prepared.SessionId),"unfinished synthetic preparation refuses reopen");
   var configured=WorkspaceSetupAcceptance.Complete(setupProfile,prepared.SessionId,prepared.Projects[1],prepared.Backups[1]);
   check(configured.Service.IsProductionAcceptance&&!configured.Service.IsInitialized(),"selected synthetic storage opens uninitialized company");
   configured.Service.Bootstrap("Synthetic selectable workspace","owner",pw,"CL");
   var configuredAgain=WorkspaceSetupAcceptance.Reopen(setupProfile,prepared.SessionId);
   check(configuredAgain.Service.Login("owner",pw)&&configuredAgain.Service.FirmName()=="Synthetic selectable workspace","selected synthetic workspace reopens original company");
   var configuredBackup=configuredAgain.Service.CreateConfiguredAcceptanceBackup();
   check(Path.GetDirectoryName(configuredBackup.Path)==prepared.Backups[1],"selected backup choice persists");
   configuredAgain.Service.Logout();
   Refuse(()=>WorkspaceSetupAcceptance.Complete(setupProfile,prepared.SessionId,prepared.Projects[0],prepared.Backups[0]),"completed synthetic setup cannot replace workspace");
   check(!Directory.Exists(Path.Combine(setupProfile,"CRC Practice Manager DATA"))&&!Directory.Exists(Path.Combine(setupProfile,"CRC Practice Manager WORKSPACE")),"synthetic setup never creates real profile workspace");
   var desktopProfile=Directory.CreateDirectory(Path.Combine(parent,"pa")).FullName;
   var session=ProductionAcceptanceStartup.Open(desktopProfile,new[]{"--production-acceptance-new"});
   check(session.Service.IsProductionAcceptance&&!session.Service.IsInitialized(),"explicit acceptance startup creates isolated empty fixture");
   var sessionRoot=Path.Combine(desktopProfile,"CRC Practice Manager PRODUCTION ACCEPTANCE",session.SessionId);
   check(File.Exists(Path.Combine(sessionRoot,"CRC Practice Manager DATA","practice.db"))&&!Directory.Exists(Path.Combine(desktopProfile,"CRC Practice Manager DATA")),"acceptance does not create normal production database");
   session.Service.Bootstrap("Synthetic desktop acceptance","admin",pw,"CL");
   var reopened=ProductionAcceptanceStartup.Open(desktopProfile,new[]{"--production-acceptance-session",session.SessionId});
   check(reopened.Service.IsInitialized()&&reopened.Service.Login("admin",pw),"explicit acceptance reopens original company");
   void MigrationDenied(Action action,string label)
   {
    try{action();}catch(UnauthorizedAccessException){check(true,label);return;}
    throw new Exception("FAIL: "+label);
   }
   check(reopened.Service.Can("Administration.LegacyCrmImport")&&reopened.Service.Can("Administration.HistoricalProjectImport"),"production acceptance administrator retains migration grants without enabling deferred capability");
   var emptyTransfer=Array.Empty<byte>();var invalidDigest=new string('0',64);
   MigrationDenied(()=>reopened.Service.PreviewLegacyCrm(emptyTransfer),"production acceptance refuses legacy CRM preview before parsing");
   MigrationDenied(()=>reopened.Service.ImportLegacyCrm(emptyTransfer,invalidDigest,true,"Synthetic"),"production acceptance refuses direct legacy CRM import");
   check(!reopened.Service.CanImportHistoricalProjects(),"production acceptance reports historical import disabled");
   MigrationDenied(()=>reopened.Service.PreviewHistoricalProjects(emptyTransfer,emptyTransfer,emptyTransfer,invalidDigest,invalidDigest,invalidDigest,invalidDigest),"production acceptance refuses direct historical archive preview");
   MigrationDenied(()=>reopened.Service.ImportHistoricalProjects(emptyTransfer,emptyTransfer,emptyTransfer,invalidDigest,invalidDigest,invalidDigest,invalidDigest,true,"Synthetic"),"production acceptance refuses direct historical archive import");
   check(reopened.Service.ReadLegacyCrmHistory()==null&&reopened.Service.ReadHistoricalProjects().Count==0,"deferred import preserves empty mapping and archive read access");
   Refuse(()=>ProductionAcceptanceStartup.Open(desktopProfile,new[]{"--production-acceptance-session",Guid.NewGuid().ToString("N")}),"unknown acceptance session refused without creation");
   Refuse(()=>ProductionAcceptanceStartup.Open(desktopProfile,Array.Empty<string>()),"implicit acceptance startup refused");
   Refuse(()=>ProductionAcceptanceStartup.Open(desktopProfile,new[]{"--production-acceptance-session","../other"}),"invalid acceptance session refused");
   var sessionBackup=Path.Combine(sessionRoot,"synthetic-backups");
   var backupReceipt=reopened.Service.CreateConfiguredAcceptanceBackup();
   check(Path.GetDirectoryName(backupReceipt.Path)==sessionBackup&&File.Exists(backupReceipt.Path),"acceptance backup uses configured directory");
   Refuse(()=>reopened.Service.CreateRecoveryCopy(Path.Combine(root,"outside-backup.db")),"acceptance backup rejects outside destination");
   check(!File.Exists(Path.Combine(root,"outside-backup.db")),"refused backup does not create outside file");
   var restore=reopened.Service.VerifyConfiguredAcceptanceBackup(backupReceipt.Path,backupReceipt.Sha256);
   check(Path.GetDirectoryName(restore.Path)==sessionBackup&&restore.Path!=backupReceipt.Path&&restore.Sha256==backupReceipt.Sha256,"configured isolated restore preserves source and hash");
   var reviewLayout=ProductionStorageBoundary.Review(sessionRoot,Path.Combine(sessionRoot,"synthetic-projects"),sessionBackup);
   var recoveryWorkspace=ProductionWorkspaceIdentityCandidate.VerifyExisting(reviewLayout);
   var recoveryTime=DateTimeOffset.FromUnixTimeSeconds(1900000000);
   var recoveryBinding=new InstallerWorkspaceRecoveryReview.Binding(recoveryWorkspace,new string('a',40),new string('b',64),new string('c',64),
    47,49,backupReceipt.Sha256,backupReceipt.Bytes,1899999900,1900000100,new string('d',64),new string('e',64),new string('f',64));
   using(var recoverySigner=System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256))
   {
    var recoveryPublicKey=recoverySigner.ExportSubjectPublicKeyInfo();
    var recoveryPin=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(recoveryPublicKey)).ToLowerInvariant();
    byte[] SignRecovery(InstallerWorkspaceRecoveryReview.Binding binding)=>recoverySigner.SignData(InstallerWorkspaceRecoveryReview.CanonicalBytes(binding),
     System.Security.Cryptography.HashAlgorithmName.SHA256,System.Security.Cryptography.DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    var recoverySignature=SignRecovery(recoveryBinding);
    var upgradeRelease=new InstallerReleaseEvidence.Evidence(
     new(InstallerCoordinatorCandidate.Operation.Upgrade,recoveryBinding.Inventory,recoveryBinding.PreviousInventory,recoveryBinding.UninstallerSha256),
     recoveryBinding.Commit,recoveryBinding.PackageSha256,recoveryBinding.CoordinatorSha256,1899999800,1900000200);
    check(InstallerWorkspaceRecoveryReview.ReviewForRelease(recoveryBinding,recoverySignature,recoveryPublicKey,recoveryPin,upgradeRelease,recoveryWorkspace,49,reviewLayout,backupReceipt.Path,restore.Path,recoveryTime)==recoveryBinding,"workspace recovery is bound to exact reviewed upgrade artifacts");
    Refuse(()=>InstallerWorkspaceRecoveryReview.VerifyReleaseBinding(recoveryBinding,upgradeRelease with {PackageSha256=new string('0',64)},recoveryTime),"workspace recovery rejects substituted package digest");
    Refuse(()=>InstallerWorkspaceRecoveryReview.VerifyReleaseBinding(recoveryBinding,upgradeRelease with {CoordinatorSha256=new string('0',64)},recoveryTime),"workspace recovery rejects substituted coordinator digest");
    Refuse(()=>InstallerWorkspaceRecoveryReview.VerifyReleaseBinding(recoveryBinding,upgradeRelease with {Plan=upgradeRelease.Plan with {UninstallerSha256=new string('0',64)}},recoveryTime),"workspace recovery rejects substituted helper digest");
    Refuse(()=>InstallerWorkspaceRecoveryReview.VerifyReleaseBinding(recoveryBinding,upgradeRelease with {ExpiresUnix=1900000050},recoveryTime),"workspace recovery cannot outlive release approval");
    Refuse(()=>InstallerWorkspaceRecoveryReview.VerifyReleaseBinding(recoveryBinding,upgradeRelease with {Plan=new(InstallerCoordinatorCandidate.Operation.Fresh,recoveryBinding.Inventory,null,recoveryBinding.UninstallerSha256)},recoveryTime),"workspace recovery rejects fresh installation scope");
    Refuse(()=>InstallerWorkspaceRecoveryReview.VerifySignature(recoveryBinding with {PackageSha256=new string('0',64)},recoverySignature,recoveryPublicKey,recoveryPin,recoveryTime),"recovery signature authenticates package digest");

    InstallerWorkspaceRecoveryReview.Binding ReviewRecovery(InstallerWorkspaceRecoveryReview.Binding binding,byte[] signature,string workspace,string commit,string prior,string next,int schema,string source,string copy,DateTimeOffset time,string pin)
     =>InstallerWorkspaceRecoveryReview.Review(binding,signature,recoveryPublicKey,pin,workspace,commit,prior,next,schema,reviewLayout,source,copy,time);
    check(ReviewRecovery(recoveryBinding,recoverySignature,recoveryWorkspace,recoveryBinding.Commit,recoveryBinding.PreviousInventory,recoveryBinding.Inventory,49,backupReceipt.Path,restore.Path,recoveryTime,recoveryPin)==recoveryBinding,"signed workspace recovery review verifies exact isolated backup and restore");
    Refuse(()=>ReviewRecovery(recoveryBinding,recoverySignature,Guid.NewGuid().ToString("N"),recoveryBinding.Commit,recoveryBinding.PreviousInventory,recoveryBinding.Inventory,49,backupReceipt.Path,restore.Path,recoveryTime,recoveryPin),"signed recovery review rejects different expected workspace");
    Refuse(()=>ReviewRecovery(recoveryBinding,recoverySignature,recoveryWorkspace,new string('d',40),recoveryBinding.PreviousInventory,recoveryBinding.Inventory,49,backupReceipt.Path,restore.Path,recoveryTime,recoveryPin),"signed recovery review rejects different release revision");
    Refuse(()=>ReviewRecovery(recoveryBinding,recoverySignature,recoveryWorkspace,recoveryBinding.Commit,recoveryBinding.PreviousInventory,recoveryBinding.Inventory,48,backupReceipt.Path,restore.Path,recoveryTime,recoveryPin),"signed recovery review rejects different target schema");
    Refuse(()=>ReviewRecovery(recoveryBinding,recoverySignature,recoveryWorkspace,recoveryBinding.Commit,recoveryBinding.PreviousInventory,recoveryBinding.Inventory,49,backupReceipt.Path,backupReceipt.Path,recoveryTime,recoveryPin),"signed recovery review requires a distinct isolated restore");
    Refuse(()=>InstallerWorkspaceRecoveryReview.VerifySignature(recoveryBinding,recoverySignature,recoveryPublicKey,new string('0',64),recoveryTime),"signed recovery review refuses untrusted key pin");
    Refuse(()=>InstallerWorkspaceRecoveryReview.VerifySignature(recoveryBinding with {TargetSchema=48},recoverySignature,recoveryPublicKey,recoveryPin,recoveryTime),"signed recovery review rejects altered signed schema");
    Refuse(()=>InstallerWorkspaceRecoveryReview.VerifySignature(recoveryBinding,recoverySignature,recoveryPublicKey,recoveryPin,recoveryTime.AddMinutes(2)),"signed recovery review rejects expired evidence");
    var wrongHashBinding=recoveryBinding with {RecoverySha256=new string('0',64)};
    Refuse(()=>ReviewRecovery(wrongHashBinding,SignRecovery(wrongHashBinding),recoveryWorkspace,recoveryBinding.Commit,recoveryBinding.PreviousInventory,recoveryBinding.Inventory,49,backupReceipt.Path,restore.Path,recoveryTime,recoveryPin),"signed recovery review still verifies actual file bytes");
    var foreignBinding=recoveryBinding with {WorkspaceId=Guid.NewGuid().ToString("N")};
    Refuse(()=>ReviewRecovery(foreignBinding,SignRecovery(foreignBinding),foreignBinding.WorkspaceId,recoveryBinding.Commit,recoveryBinding.PreviousInventory,recoveryBinding.Inventory,49,backupReceipt.Path,restore.Path,recoveryTime,recoveryPin),"signed recovery review verifies actual stored workspace identity");
    check(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(backupReceipt.Path))).ToLowerInvariant()==backupReceipt.Sha256&&
     Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(restore.Path))).ToLowerInvariant()==backupReceipt.Sha256,"signed recovery review preserves both original artifacts");
   }

   try{_=new LocalPractice(restore.Path);throw new Exception("FAIL: recovery copy opened as development");}
   catch(InvalidOperationException){check(true,"recovery-only copy refused by normal opener");}
   Refuse(()=>reopened.Service.VerifyConfiguredAcceptanceBackup(backupReceipt.Path,new string('0',64)),"wrong recovery hash refused");
   var unrelated=ProductionAcceptanceStartup.Open(desktopProfile,new[]{"--production-acceptance-new"});
   unrelated.Service.Bootstrap("Other synthetic firm","admin",pw,"CL");
   check(unrelated.Service.Login("admin",pw),"separate acceptance fixture authenticates");
   var unrelatedBackup=Path.Combine(desktopProfile,"CRC Practice Manager PRODUCTION ACCEPTANCE",unrelated.SessionId,"synthetic-backups");
   var foreignPath=Path.Combine(unrelatedBackup,"foreign.db");
   File.Copy(backupReceipt.Path,foreignPath);
   WorkspaceConfidentiality.ProtectOwnedStagingFile(foreignPath);
   Refuse(()=>unrelated.Service.VerifyConfiguredAcceptanceBackup(foreignPath,backupReceipt.Sha256),"foreign workspace recovery rejected despite matching hash");
   check(reopened.Service.IsInitialized(),"active workspace remains open after recovery validation");
   var sessionMarker=Path.Combine(sessionRoot,"production-acceptance-session.txt");
   File.WriteAllText(sessionMarker,session.SessionId+":"+Guid.NewGuid().ToString("N"));
   Refuse(()=>ProductionAcceptanceStartup.Open(desktopProfile,new[]{"--production-acceptance-session",session.SessionId}),"changed session binding refuses reopen");
  }
 }
}
