using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed partial class LocalPractice
{
 public bool IsProductionAcceptance=>productionFixtureLayout!=null;
 public string? ReadConfiguredProjectFolder(long project)
 {
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException("Configured workspace required.");
  using var c=Open();using var t=c.BeginTransaction(deferred:true);
  RequireProjectView(c,t);
  var p=ProjectRow(c,t,project);
  return ProductionProjectFolderCreationCandidate.ReadVerifiedFolder(layout,productionFixtureIdentity!,p.Number);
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
  string number;long actor;
  using(var c=Open())using(var t=c.BeginTransaction(deferred:false))
  {
   actor=Require(c,t,"Projects.Setup");RequireProjectView(c,t);
   var p=ProjectRow(c,t,project);ActiveClient(c,t,p.Client);
   settings=EffectiveFolderPreferences(LoadFolderPreferences(c,t),project);
   if(expectedPreferences.HasValue&&settings.Revision!=expectedPreferences.Value)throw new ArgumentException("Folder preferences changed. Retry from project folder settings.");
   if(automatic&&(!settings.Automatic||p.State!="Active"||!ConflictCleared(c,t,project)))throw new ArgumentException("Automatic setup requires current authorized active project.");
   var allowed=settings.Template.Select(x=>x.Name).ToHashSet(StringComparer.Ordinal);
   if(frozen.Any(x=>!allowed.Contains(x.Name)))throw new ArgumentException("Select approved project folders.");
   if(p.State is not ("Pending" or "Active")||OperationalState(c,t,project)=="OperationalClosed")
    throw new ArgumentException("Current open project required.");
   number=p.Number;
   _=ProductionProjectFolderPolicy.ResolveTemplateDirectories(layout,number,frozen);
   Audit(c,t,actor,"ProductionFixtureFolderSetupRequested","Project",project);t.Commit();
  }
  using var connection=Open();using var transaction=connection.BeginTransaction(deferred:false);
  if(sessionGeneration!=generation||Require(connection,transaction,"Projects.Setup")!=actor)
   throw new UnauthorizedAccessException("Project setup authorization changed.");
  RequireProjectView(connection,transaction);
  var current=ProjectRow(connection,transaction,project);ActiveClient(connection,transaction,current.Client);
  if(current.Number!=number||current.State is not ("Pending" or "Active")||OperationalState(connection,transaction,project)=="OperationalClosed")
   throw new ArgumentException("Project changed before folder setup.");
  var latest=EffectiveFolderPreferences(LoadFolderPreferences(connection,transaction),project);
  if(latest.Revision!=settings.Revision||latest.InheritsCompany!=settings.InheritsCompany||latest.Automatic!=settings.Automatic||!latest.Template.SequenceEqual(settings.Template))throw new ArgumentException("Folder preferences changed; reload.");
  if(automatic&&(!latest.Automatic||current.State!="Active"||!ConflictCleared(connection,transaction,project)))throw new ArgumentException("Automatic setup requires current authorized active project.");
  var result=ProductionProjectFolderCreationCandidate.CreateFixtureFolders(layout,identity,number,frozen,latest.Template);
  if(sessionGeneration!=generation||Require(connection,transaction,"Projects.Setup")!=actor)
   throw new UnauthorizedAccessException("Folder outcome requires reconciliation.");
  Audit(connection,transaction,actor,"ProductionFixtureFolderSetupCompleted","Project",project);
  transaction.Commit();
  return result;
 }
}
