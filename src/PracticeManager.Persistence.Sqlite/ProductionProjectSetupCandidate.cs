using PracticeManager.Core;
using Microsoft.Data.Sqlite;
namespace PracticeManager.Persistence;

public sealed partial class LocalPractice
{
 public bool IsProductionAcceptance=>productionFixtureLayout!=null;
 const string FolderPlacementPrefix="ProjectFolderPlacement:";
 (bool? ByYear,string? Path,string Root) ReadProjectFolderPlacement(SqliteConnection c,SqliteTransaction t,long project,string number)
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
   if(binding!=FolderPlacementPrefix+flat&&binding!=FolderPlacementPrefix+annual)throw new ArgumentException("Project folder location binding requires review.");
   var byYear=annual!=flat&&binding==FolderPlacementPrefix+annual;
   var path=ProductionProjectFolderCreationCandidate.ReadVerifiedFolder(layout,identity,number,byYear,root,qualifiedSchema53,qualifiedSchema54);
   if(path==null&&completed)throw new ArgumentException("Recorded project folder unavailable. Restore or reconcile its location before retrying.");
   return(byYear,path,root);
  }
  var flatPath=ProductionProjectFolderCreationCandidate.ReadVerifiedFolder(layout,identity,number,false,root,qualifiedSchema53,qualifiedSchema54);
  var annualPath=annual==flat?null:ProductionProjectFolderCreationCandidate.ReadVerifiedFolder(layout,identity,number,true,root,qualifiedSchema53,qualifiedSchema54);
  if(flatPath!=null&&annualPath!=null)throw new ArgumentException("Multiple verified project folders require review.");
  if(flatPath!=null)return(false,flatPath,root);
  if(annualPath!=null)return(true,annualPath,root);
  if(completed)throw new ArgumentException("Recorded project folder unavailable. Restore or reconcile its location before retrying.");
  return(null,null,root);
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
  var target=ProductionProjectFolderPolicy.ResolveProjectDirectory(storage,p.Number,byYear);
  var children=ProductionProjectFolderPolicy.ResolveTemplateDirectories(storage,p.Number,settings.Template,byYear);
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
  string number;long actor;bool byYear;string root;
  using(var c=Open())using(var t=c.BeginTransaction(deferred:false))
  {
   actor=Require(c,t,"Projects.Setup");RequireProjectView(c,t);
   var p=ProjectRow(c,t,project);ActiveClient(c,t,p.Client);
   var company=LoadFolderPreferences(c,t);settings=EffectiveFolderPreferences(company,project);
   if(expectedPreferences.HasValue&&settings.Revision!=expectedPreferences.Value)throw new ArgumentException("Folder preferences changed. Retry from project folder settings.");
   if(automatic&&(!settings.Automatic||p.State!="Active"||!ConflictCleared(c,t,project)))throw new ArgumentException("Automatic setup requires current authorized active project.");
   var allowed=settings.Template.Select(x=>x.Name).ToHashSet(StringComparer.Ordinal);
   if(frozen.Any(x=>!allowed.Contains(x.Name)))throw new ArgumentException("Select approved project folders.");
   if(p.State!="Active"||OperationalState(c,t,project)!="Active"||!ConflictCleared(c,t,project))
    throw new ArgumentException("Authorize project start before creating engineering folders.");
   number=p.Number;
   var placement=ReadProjectFolderPlacement(c,t,project,number);root=placement.Root;
   var storage=ProductionStorageBoundary.ReviewForDailyUse(Path.GetDirectoryName(layout.DataRoot)!,root,layout.BackupRoot);
   if(ReadEngineeringBinding(c,t,project)==null)Audit(c,t,actor,EngineeringBindingPrefix+root,"Project",project);
   var flat=ProductionProjectFolderPolicy.RelativeProjectDirectory(number,false);
   var annual=ProductionProjectFolderPolicy.RelativeProjectDirectory(number,true);
   byYear=annual!=flat&&(placement.ByYear??company.OrganizeByYear);
   _=ProductionProjectFolderPolicy.ResolveTemplateDirectories(storage,number,frozen,byYear);
   if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM audit_events WHERE entity='Project' AND entity_id=$p AND action LIKE 'ProjectFolderPlacement:%'",("$p",project)))==0)
    Audit(c,t,actor,FolderPlacementPrefix+ProductionProjectFolderPolicy.RelativeProjectDirectory(number,byYear),"Project",project);
   Audit(c,t,actor,"ProductionFixtureFolderSetupRequested","Project",project);t.Commit();
  }
  using var connection=Open();using var transaction=connection.BeginTransaction(deferred:false);
  if(sessionGeneration!=generation||Require(connection,transaction,"Projects.Setup")!=actor)
   throw new UnauthorizedAccessException("Project setup authorization changed.");
  RequireProjectView(connection,transaction);
  var current=ProjectRow(connection,transaction,project);ActiveClient(connection,transaction,current.Client);
  if(current.Number!=number||current.State!="Active"||OperationalState(connection,transaction,project)!="Active"||!ConflictCleared(connection,transaction,project))
   throw new ArgumentException("Project changed before folder setup.");
  var latest=EffectiveFolderPreferences(LoadFolderPreferences(connection,transaction),project);
  if(latest.Revision!=settings.Revision||latest.InheritsCompany!=settings.InheritsCompany||latest.Automatic!=settings.Automatic||!latest.Template.SequenceEqual(settings.Template))throw new ArgumentException("Folder preferences changed; reload.");
  if(automatic&&(!latest.Automatic||current.State!="Active"||!ConflictCleared(connection,transaction,project)))throw new ArgumentException("Automatic setup requires current authorized active project.");
  var currentPlacement=ReadProjectFolderPlacement(connection,transaction,project,number);
  if(currentPlacement.ByYear!=byYear||currentPlacement.Root!=root)throw new ArgumentException("Project folder location changed. Reload.");
  var result=ProductionProjectFolderCreationCandidate.CreateFixtureFolders(layout,identity,number,frozen,latest.Template,byYear,root,qualifiedSchema53,qualifiedSchema54);
  if(sessionGeneration!=generation||Require(connection,transaction,"Projects.Setup")!=actor)
   throw new UnauthorizedAccessException("Folder outcome requires reconciliation.");
  Audit(connection,transaction,actor,"ProductionFixtureFolderSetupCompleted","Project",project);
  transaction.Commit();
  return result;
 }
}
