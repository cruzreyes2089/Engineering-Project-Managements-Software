using PracticeManager.Core;
using Microsoft.Data.Sqlite;
namespace PracticeManager.Persistence;

public sealed partial class LocalPractice
{
 public bool IsProductionAcceptance=>productionFixtureLayout!=null;
 public bool SupportsPendingEngineeringFolders=>qualifiedSchema54&&productionFixtureLayout!=null;
 // Empty directory preparation is not authorization to perform work.
 // Only the explicitly qualified configured schema-54 route may prepare
 // accepted pending projects with intact signed evidence and current screening.
 bool MayPrepareEngineeringFolders(SqliteConnection c,SqliteTransaction t,long project,HandoffRow row)
 {
  var state=OperationalState(c,t,project);
  if(row.State=="Active"&&state=="Active")return ConflictCleared(c,t,project);
  if(!SupportsPendingEngineeringFolders||row.State!="Pending"||state!="Pending")return false;
  var agreement=CurrentAgreement(c,t,project);
  if(agreement==null||agreement.IssuedHash!=row.ProposalHash||!AgreementIntact(c,t,agreement))return false;
  if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM project_conflict_current WHERE project_id=$p",("$p",project)))!=0&&!ConflictCleared(c,t,project))return false;
  return Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM projects p JOIN engagements e ON e.id=p.engagement_id JOIN proposal_conflict_cleared r ON r.proposal_id=e.proposal_id AND r.snapshot_hash=$h WHERE p.id=$p",("$p",project),("$h",row.ProposalHash)))==1;
 }
 public string ProvisionConfiguredFoldersAfterAcceptance(long project,bool automatic=true)
 {
  if(!SupportsPendingEngineeringFolders)throw new ArgumentException("Accepted-project folder preparation unavailable.");
  var settings=ReadProjectFolderPreferences(project);
  if(automatic&&!settings.Automatic)return "Automatic engineering folders are disabled.";
  var result=SetupProductionFixtureFolders(project,settings.Template,automatic,settings.Revision);
  return "Engineering folders ready: "+result.ProjectDirectory;
 }
 const string FolderPlacementPrefix="ProjectFolderPlacement:";
 (bool? ByYear,string? Path,string Root,string? Relative) ReadProjectFolderPlacement(SqliteConnection c,SqliteTransaction t,long project,string number)
 {
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException();
  var identity=productionFixtureIdentity!;
  var root=EngineeringRootForProject(c,t,project,LoadFolderPreferences(c,t));
  var flat=ProductionProjectFolderPolicy.RelativeProjectDirectory(number,false);
  var annual=ProductionProjectFolderPolicy.RelativeProjectDirectory(number,true);
  string? binding=null;
  using(var q=Command(c,t,"SELECT action FROM audit_events WHERE entity='Project' AND entity_id=$p AND action LIKE 'ProjectFolderPlacement:%' ORDER BY id",("$p",project)))
  using(var rows=q.ExecuteReader())
  {
   if(rows.Read())binding=rows.GetString(0);
   if(rows.Read())throw new ArgumentException("Project folder location history requires review.");
  }
  bool completed=Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM audit_events WHERE entity='Project' AND entity_id=$p AND action='ProductionFixtureFolderSetupCompleted'",("$p",project)))>0;
  if(binding!=null)
  {
   var relative=binding[FolderPlacementPrefix.Length..];
   var byYear=annual!=flat&&(relative==annual||relative.StartsWith(annual+" - ",StringComparison.Ordinal));
   _=ProductionProjectFolderPolicy.ValidateBoundRelativeDirectory(number,byYear,relative);
   var path=ProductionProjectFolderCreationCandidate.ReadVerifiedFolder(layout,identity,number,byYear,root,qualifiedSchema53,qualifiedSchema54,relative);
   if(path==null&&completed)throw new ArgumentException("Recorded project folder unavailable. Restore or reconcile its location before retrying.");
   return(byYear,path,root,path==null?relative:Path.GetRelativePath(root,path).Replace('\\','/'));
  }
  var flatPath=ProductionProjectFolderCreationCandidate.ReadVerifiedFolder(layout,identity,number,false,root,qualifiedSchema53,qualifiedSchema54);
  var annualPath=annual==flat?null:ProductionProjectFolderCreationCandidate.ReadVerifiedFolder(layout,identity,number,true,root,qualifiedSchema53,qualifiedSchema54);
  if(flatPath!=null&&annualPath!=null)throw new ArgumentException("Multiple verified project folders require review.");
  if(flatPath!=null)return(false,flatPath,root,Path.GetRelativePath(root,flatPath).Replace('\\','/'));
  if(annualPath!=null)return(true,annualPath,root,Path.GetRelativePath(root,annualPath).Replace('\\','/'));
  if(completed)throw new ArgumentException("Recorded project folder unavailable. Restore or reconcile its location before retrying.");
  return(null,null,root,null);
 }
 string ProposedEngineeringPlacement(SqliteConnection c,SqliteTransaction t,long project,string number,bool byYear)
 {
  if(!IsReleaseBoundSchema54)return ProductionProjectFolderPolicy.RelativeProjectDirectory(number,byYear);
  var address=Scalar(c,t,"SELECT s.site FROM projects p JOIN engagements e ON e.id=p.engagement_id JOIN proposals s ON s.id=e.proposal_id WHERE p.id=$p",("$p",project)) as string;
  return ProductionProjectFolderPolicy.NamedRelativeProjectDirectory(number,byYear,address);
 }
 // Read-only start preflight under the same transaction as authorization.
 // Never create a directory or mark a project active during preflight.
 private void ReviewAutomaticFoldersBeforeStart(SqliteConnection c,SqliteTransaction t,long project)
 {
  var layout=productionFixtureLayout;
  if(layout==null)return;
  var company=LoadFolderPreferences(c,t);var settings=EffectiveFolderPreferences(company,project);
  if(!settings.Automatic)return;
  Require(c,t,"Projects.Setup");
  var p=ProjectRow(c,t,project);var placement=ReadProjectFolderPlacement(c,t,project,p.Number);
  var storage=ProductionStorageBoundary.ReviewForDailyUse(Path.GetDirectoryName(layout.DataRoot)!,placement.Root,layout.BackupRoot);
  if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(storage.ProjectRoot))throw new ArgumentException("Project storage permissions require review before start.");
  var byYear=placement.ByYear??company.OrganizeByYear;
  var relative=placement.Relative??ProposedEngineeringPlacement(c,t,project,p.Number,byYear);
  var target=ProductionProjectFolderPolicy.ResolveProjectDirectory(storage,p.Number,byYear,relative);
  var children=ProductionProjectFolderPolicy.ResolveTemplateDirectories(storage,p.Number,settings.Template,byYear,relative);
  void CheckExistingDirectory(string directory)
  {
   try{_=File.GetAttributes(directory);}
   catch(FileNotFoundException){return;}catch(DirectoryNotFoundException){return;}
   LocalStoragePath.DirectoryPath(directory);
   if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(directory))throw new ArgumentException("Existing project directory permissions require review before start.");
  }
  CheckExistingDirectory(Path.GetDirectoryName(target)!);
  CheckExistingDirectory(target);
  foreach(var child in children)CheckExistingDirectory(child);
 }
 public string? ReadConfiguredProjectFolder(long project)
 {
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException("Configured workspace required.");
  using var c=Open();using var t=c.BeginTransaction(deferred:true);
  RequireProjectView(c,t);
  var p=ProjectRow(c,t,project);
  return ReadProjectFolderPlacement(c,t,project,p.Number).Path;
 }

 public (string ProjectDirectory,int Created,int Existing) SetupProductionAcceptanceFolders(long project,IReadOnlyList<ProjectFolderTemplateItem> selection,int? expectedPreferences=null)
  =>SetupProductionFixtureFolders(project,selection,expectedPreferences:expectedPreferences);
 // Explicit synthetic acceptance route only. The fixture opener fixes the reviewed root and workspace
 // identity; no path or project number is supplied by the operator.
 internal (string ProjectDirectory,int Created,int Existing) SetupProductionFixtureFolders(long project,IReadOnlyList<ProjectFolderTemplateItem> selection,bool automatic=false,int? expectedPreferences=null)
 {
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException("Production fixture workspace required.");
  var identity=productionFixtureIdentity!;
  var frozen=selection.ToArray();
  _=ProjectFolderTemplate.Preview(frozen);
  EffectiveProjectFolderPreferences settings;
  var generation=sessionGeneration;
  string number;long actor;bool byYear;string root,relative;
  using(var c=Open())using(var t=c.BeginTransaction(deferred:false))
  {
   actor=Require(c,t,"Projects.Setup");RequireProjectView(c,t);
   var p=ProjectRow(c,t,project);ActiveClient(c,t,p.Client);
   var company=LoadFolderPreferences(c,t);settings=EffectiveFolderPreferences(company,project);
   if(expectedPreferences.HasValue&&settings.Revision!=expectedPreferences.Value)throw new ArgumentException("Folder preferences changed. Retry from project folder settings.");
   if(automatic&&!settings.Automatic)throw new ArgumentException("Automatic folder setup is disabled.");
   var allowed=settings.Template.Select(x=>x.Name).ToHashSet(StringComparer.Ordinal);
   if(frozen.Any(x=>!allowed.Contains(x.Name)))throw new ArgumentException("Select approved project folders.");
   if(!MayPrepareEngineeringFolders(c,t,project,p))
    throw new ArgumentException("Current signed acceptance and clear screening, or authorized active project, required for engineering folders.");
   number=p.Number;
   var placement=ReadProjectFolderPlacement(c,t,project,number);root=placement.Root;
   var storage=ProductionStorageBoundary.ReviewForDailyUse(Path.GetDirectoryName(layout.DataRoot)!,root,layout.BackupRoot);
   if(ReadEngineeringBinding(c,t,project)==null)Audit(c,t,actor,EngineeringBindingPrefix+root,"Project",project);
   var flat=ProductionProjectFolderPolicy.RelativeProjectDirectory(number,false);
   var annual=ProductionProjectFolderPolicy.RelativeProjectDirectory(number,true);
   byYear=annual!=flat&&(placement.ByYear??company.OrganizeByYear);
   relative=placement.Relative??ProposedEngineeringPlacement(c,t,project,number,byYear);
   _=ProductionProjectFolderPolicy.ResolveTemplateDirectories(storage,number,frozen,byYear,relative);
   if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM audit_events WHERE entity='Project' AND entity_id=$p AND action LIKE 'ProjectFolderPlacement:%'",("$p",project)))==0)
    Audit(c,t,actor,FolderPlacementPrefix+relative,"Project",project);
   Audit(c,t,actor,"ProductionFixtureFolderSetupRequested","Project",project);t.Commit();
  }
  using var connection=Open();using var transaction=connection.BeginTransaction(deferred:false);
  if(sessionGeneration!=generation||Require(connection,transaction,"Projects.Setup")!=actor)
   throw new UnauthorizedAccessException("Project setup authorization changed.");
  RequireProjectView(connection,transaction);
  var current=ProjectRow(connection,transaction,project);ActiveClient(connection,transaction,current.Client);
  if(current.Number!=number||!MayPrepareEngineeringFolders(connection,transaction,project,current))
   throw new ArgumentException("Project changed before folder setup.");
  var latest=EffectiveFolderPreferences(LoadFolderPreferences(connection,transaction),project);
  if(latest.Revision!=settings.Revision||latest.InheritsCompany!=settings.InheritsCompany||latest.Automatic!=settings.Automatic||!latest.Template.SequenceEqual(settings.Template))throw new ArgumentException("Folder preferences changed; reload.");
  if(automatic&&!latest.Automatic)throw new ArgumentException("Automatic folder setup is disabled.");
  var currentPlacement=ReadProjectFolderPlacement(connection,transaction,project,number);
  if(currentPlacement.ByYear!=byYear||currentPlacement.Root!=root||currentPlacement.Relative!=relative)throw new ArgumentException("Project folder location changed. Reload.");
  var result=ProductionProjectFolderCreationCandidate.CreateFixtureFolders(layout,identity,number,frozen,latest.Template,byYear,root,qualifiedSchema53,qualifiedSchema54,relative);
  if(sessionGeneration!=generation||Require(connection,transaction,"Projects.Setup")!=actor)
   throw new UnauthorizedAccessException("Folder outcome requires reconciliation.");
  Audit(connection,transaction,actor,"ProductionFixtureFolderSetupCompleted","Project",project);
  transaction.Commit();
  return result;
 }
}
