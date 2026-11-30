using System.Text.Json;
using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed record ProjectFolderOverride(long ProjectId,bool Automatic,IReadOnlyList<ProjectFolderTemplateItem> Template);
public sealed record EffectiveProjectFolderPreferences(int Revision,bool InheritsCompany,bool Automatic,IReadOnlyList<ProjectFolderTemplateItem> Template);
public sealed record ConfiguredFolderPreferences(int Revision,bool Automatic,IReadOnlyList<ProjectFolderTemplateItem> Template,string Workspace,IReadOnlyList<string>? Phases=null,IReadOnlyList<string>? Activities=null,IReadOnlyList<ProjectFolderOverride>? ProjectOverrides=null,bool OrganizeByYear=true,string? AdministrativeRoot=null,bool AutomaticAdministrativeFolders=true,string? EngineeringRoot=null);
public sealed partial class LocalPractice
{
 // Preferences do not change the reviewed root or relocate any existing folder.
 // Immutable version files live under the protected practice-data directory.
 string? FolderPreferencesDirectory(bool create)
 {
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException("Configured workspace required.");
  layout.VerifyExistingPrivateDataLayout();
  var dir=Path.Combine(layout.DataRoot,"folder-preferences");
  try{_=File.GetAttributes(dir);}
  catch(FileNotFoundException){if(!create)return null;}
  catch(DirectoryNotFoundException){if(!create)return null;}
  if(create)WorkspaceConfidentiality.EnsureWorkspaceDirectory(dir);
  if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(dir))throw new ArgumentException("Folder preferences permissions require review.");
  return dir;
 }
 const int MaxWorkflowPreferenceBytes=131072;
 const int MaxWorkflowPreferenceRevisions=1000;
 // The exact version bytes, rather than reserialized settings, are the
 // evidence bound to the audit digest. Used by both daily use and recovery.
 internal static IReadOnlyList<string> WorkflowPreferenceDigests(SqliteConnection c,SqliteTransaction t)
 {
  var digests=new List<string>();
  using(var q=Command(c,t,"SELECT action FROM audit_events WHERE entity='Firm' AND entity_id=1 AND action LIKE 'SaveConfiguredFolderPreferences:%' ORDER BY id"))
  using(var rows=q.ExecuteReader())while(rows.Read())
  {
   if(digests.Count>=MaxWorkflowPreferenceRevisions)throw new ArgumentException("Folder preferences history requires review.");
   digests.Add(rows.GetString(0));
  }
  return digests;
 }
 internal IReadOnlyList<byte[]> ReadWorkflowPreferenceBytes()
 {
  var dir=FolderPreferencesDirectory(false);
  if(dir==null)return Array.Empty<byte[]>();
  var files=Directory.EnumerateFileSystemEntries(dir).Take(MaxWorkflowPreferenceRevisions+1).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
  if(files.Length>MaxWorkflowPreferenceRevisions)throw new ArgumentException("Folder preferences history requires review.");
  var result=new List<byte[]>();
  foreach(var entry in files)
  {
   var path=LocalStoragePath.FilePath(entry,mustExist:true,rejectSidecars:true);
   if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(path)||Path.GetFileName(path)!=$"{result.Count+1:D6}.json")throw new ArgumentException("Folder preferences history invalid.");
   using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
   if(stream.Length is <2 or >MaxWorkflowPreferenceBytes)throw new ArgumentException("Folder preferences record invalid.");
   var bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);result.Add(bytes);
  }
  return result;
 }
 internal static ConfiguredFolderPreferences ValidateWorkflowPreferenceBytes(string workspace,IReadOnlyList<string> digests,IReadOnlyList<byte[]> records)
 {
  var current=new ConfiguredFolderPreferences(0,false,ProjectFolderTemplate.Defaults,workspace);
  if(records.Count!=digests.Count||records.Count>MaxWorkflowPreferenceRevisions)throw new ArgumentException("Folder preferences history and audit require review.");
  foreach(var bytes in records)
  {
   if(bytes==null||bytes.Length is <2 or >MaxWorkflowPreferenceBytes||digests[current.Revision]!="SaveConfiguredFolderPreferences:"+Convert.ToHexString(SHA256.HashData(bytes)))throw new ArgumentException("Folder preferences audit digest mismatch.");
   var stored=JsonSerializer.Deserialize<ConfiguredFolderPreferences>(bytes)??throw new ArgumentException("Folder preferences record invalid.");
   if(stored.Revision!=current.Revision+1||stored.Template==null||stored.Workspace!=workspace)throw new ArgumentException("Folder preferences revision invalid.");
   _=ProjectFolderTemplate.Preview(stored.Template);
   current=stored with{Template=Array.AsReadOnly(stored.Template.ToArray()),Phases=ReviewPlanningNames(stored.Phases??PlanningSuggestions.Phases,120),Activities=ReviewPlanningNames(stored.Activities??PlanningSuggestions.Activities,200),ProjectOverrides=ReviewProjectOverrides(stored.ProjectOverrides??Array.Empty<ProjectFolderOverride>())};
  }
  return current;
 }
 ConfiguredFolderPreferences LoadFolderPreferences(SqliteConnection c,SqliteTransaction t)
 {
  var settings=ValidateWorkflowPreferenceBytes(productionFixtureIdentity??throw new UnauthorizedAccessException("Configured workspace required."),WorkflowPreferenceDigests(c,t),ReadWorkflowPreferenceBytes());
  var initial=Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM audit_events WHERE entity='Firm' AND entity_id=1 AND action='InitializeAutomaticProjectFolders'"));
  if(initial>1)throw new ArgumentException("Initial folder policy requires review.");
  // Explicit subsequent preferences always override the original default.
  return settings.Revision==0&&initial==1?settings with{Automatic=true}:settings;
 }
 static IReadOnlyList<ProjectFolderOverride> ReviewProjectOverrides(IReadOnlyList<ProjectFolderOverride> input)
 {
  if(input.Count>500||input.Any(x=>x==null||x.ProjectId<=0||x.Template==null)||input.Select(x=>x.ProjectId).Distinct().Count()!=input.Count)
   throw new ArgumentException("Project folder preference history requires review.");
  var rows=new List<ProjectFolderOverride>();
  foreach(var item in input.OrderBy(x=>x.ProjectId))
  {
   var template=item.Template.ToArray();_=ProjectFolderTemplate.Preview(template);
   rows.Add(item with{Template=Array.AsReadOnly(template)});
  }
  return rows.AsReadOnly();
 }
 static EffectiveProjectFolderPreferences EffectiveFolderPreferences(ConfiguredFolderPreferences settings,long project)
 {
  var item=settings.ProjectOverrides?.SingleOrDefault(x=>x.ProjectId==project);
  return item==null?new(settings.Revision,true,settings.Automatic,settings.Template):new(settings.Revision,false,item.Automatic,item.Template);
 }
 public EffectiveProjectFolderPreferences ReadProjectFolderPreferences(long project)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireProjectView(c,t);Require(c,t,"Projects.Setup");
  _=ProjectRow(c,t,project);
  return EffectiveFolderPreferences(LoadFolderPreferences(c,t),project);
 }
 public EffectiveProjectFolderPreferences SaveProjectFolderPreferences(long project,int expectedRevision,bool inheritCompany,bool automatic,IReadOnlyList<ProjectFolderTemplateItem> template)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);RequireProjectView(c,t);var actor=Require(c,t,"Projects.Setup");
  var p=ProjectRow(c,t,project);ActiveClient(c,t,p.Client);RequireOpenOperations(c,t,project);
  if(p.State is not ("Pending" or "Active"))throw new ArgumentException("Current project required.");
  var prior=LoadFolderPreferences(c,t);
  if(prior.Revision!=expectedRevision||prior.Revision>=MaxWorkflowPreferenceRevisions)throw new ArgumentException("Folder settings changed. Reload.");
  var items=(prior.ProjectOverrides??Array.Empty<ProjectFolderOverride>()).Where(x=>x.ProjectId!=project).ToList();
  if(!inheritCompany)items.Add(new(project,automatic,template));
  var frozen=ReviewProjectOverrides(items);
  var next=prior with{Revision=prior.Revision+1,ProjectOverrides=frozen};
  Audit(c,t,actor,inheritCompany?"InheritCompanyFolderPreferences":"SaveProjectFolderOverride","Project",project);
  return EffectiveFolderPreferences(PublishWorkflowPreferences(c,t,actor,next),project);
 }
 static IReadOnlyList<string> ReviewPlanningNames(IReadOnlyList<string> input,int maxLength)
 {
  if(input.Count is <1 or >100)throw new ArgumentException("Use 1–100 suggested names.");
  var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(var name in input)
   if(string.IsNullOrWhiteSpace(name)||name.Length>maxLength||name!=name.Trim()||name.Any(char.IsControl)||!seen.Add(name))
    throw new ArgumentException("Use unique nonblank activity or phase names within the supported length.");
  return Array.AsReadOnly(input.ToArray());
 }
 public (IReadOnlyList<string> Phases,IReadOnlyList<string> Activities) ReadConfiguredPlanningSuggestions()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequirePlan(c,t);
  if(productionFixtureLayout==null)return(PlanningSuggestions.Phases,PlanningSuggestions.Activities);
  var settings=LoadFolderPreferences(c,t);
  return(settings.Phases??PlanningSuggestions.Phases,settings.Activities??PlanningSuggestions.Activities);
 }
 public ConfiguredFolderPreferences ReadConfiguredFolderPreferences()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);
  bool admin=true;try{RequireAdministration(c,t);}catch(UnauthorizedAccessException){admin=false;RequireProjectView(c,t);Require(c,t,"Projects.Setup");}
  var result=LoadFolderPreferences(c,t);
  return admin?result:result with{AdministrativeRoot=null,AutomaticAdministrativeFolders=false};
 }
 public string ReadConfiguredProjectRoot()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireAdministration(c,t);
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException();
  return CurrentEngineeringRoot(c,t,LoadFolderPreferences(c,t));
 }
 // Preflight only. A future root is not an active location and is never
 // substituted into workspace identity verification or existing project lookup.
 public (string CurrentRoot,string ProposedRoot,long ProjectRecords) ReviewNewProjectStorageRoot(string proposed)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireAdministration(c,t);
  var settings=LoadFolderPreferences(c,t);
  return(CurrentEngineeringRoot(c,t,settings),ReviewEngineeringRootChange(c,t,proposed),Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM projects")));
 }
 const string EngineeringRootPrefix="EngineeringStorageRoot:";
 const string EngineeringBindingPrefix="EngineeringFolderRoot:";
 const string InitialEngineeringCorrectionPrefix="EngineeringInitialRootCorrection:";
 IReadOnlyList<string> EngineeringRootHistory(SqliteConnection c,SqliteTransaction t)
 {
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException("Configured workspace required.");
  var roots=new List<string>{layout.ProjectRoot};
  var initialCorrection=Scalar(c,t,"SELECT action FROM audit_events WHERE entity='Firm' AND entity_id=1 AND action LIKE 'EngineeringInitialRootCorrection:%' ORDER BY id LIMIT 1") as string;
  using var q=Command(c,t,"SELECT action FROM audit_events WHERE entity='Firm' AND entity_id=1 AND action LIKE 'EngineeringStorageRoot:%' ORDER BY id");
  using var rows=q.ExecuteReader();while(rows.Read()){if(roots.Count>=1000)throw new ArgumentException("Engineering root history requires review.");var root=rows.GetString(0)[EngineeringRootPrefix.Length..];if(string.IsNullOrWhiteSpace(root)||roots.Any(x=>ProjectFolderPolicy.Overlaps(x,root))&&!(roots.Count==1&&root!=roots[0]&&!string.Equals(root,roots[0],StringComparison.OrdinalIgnoreCase)&&initialCorrection==InitialEngineeringCorrectionPrefix+root))throw new ArgumentException("Engineering root history requires review.");roots.Add(root);}return roots.AsReadOnly();
 }
 string CurrentEngineeringRoot(SqliteConnection c,SqliteTransaction t,ConfiguredFolderPreferences settings)
 {
  var roots=EngineeringRootHistory(c,t);
  var selected=settings.EngineeringRoot??roots[0];
  if(roots[^1]!=selected)throw new ArgumentException("Engineering root history does not match current settings.");
  return selected;
 }
 // Only an unused original root can be corrected to a parent or child.
 // Verify that the two directories contain no content other than their connecting
 // empty directory chain. No adoption, deletion, move or ACL changes.
 static bool EmptyConnectingDirectoryChain(string first,string second)
 {
  var outer=first.Length<second.Length?first:second;var inner=first.Length<second.Length?second:first;
  var current=outer;
  while(true)
  {
   if(!Directory.Exists(current))return true;
   LocalStoragePath.DirectoryPath(current);
   if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(current))return false;
   var entries=Directory.EnumerateFileSystemEntries(current).Take(2).ToArray();
   if(string.Equals(current,inner,StringComparison.OrdinalIgnoreCase))return entries.Length==0;
   var rest=Path.GetRelativePath(current,inner);
   var next=Path.Combine(current,rest.Split(Path.DirectorySeparatorChar)[0]);
   if(entries.Length==0)return !Directory.Exists(next);
   if(entries.Length!=1||!string.Equals(entries[0],next,StringComparison.OrdinalIgnoreCase)||!Directory.Exists(next))return false;
   current=next;
  }
 }
 bool IsUnusedInitialEngineeringCorrection(SqliteConnection c,SqliteTransaction t,IReadOnlyList<string> roots,string proposed)
 {
  return roots.Count==1&&!string.Equals(roots[0],proposed,StringComparison.OrdinalIgnoreCase)&&ProjectFolderPolicy.Overlaps(roots[0],proposed)&&
   Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM projects"))==0&&Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM audit_events WHERE entity='Project' AND action LIKE 'EngineeringFolderRoot:%'"))==0&&EmptyConnectingDirectoryChain(roots[0],proposed);
 }
 string ReviewEngineeringRootChange(SqliteConnection c,SqliteTransaction t,string proposed,bool create=false)
 {
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException("Configured workspace required.");
  var candidate=ProductionStorageBoundary.ReviewProposedProjectDirectory(Path.GetDirectoryName(layout.DataRoot)!,proposed,layout.BackupRoot);
  var root=candidate.ProjectRoot;RequireAcceptanceStorageRoot(root);var roots=EngineeringRootHistory(c,t);
  if(AdministrativeRootHistory(c,t).Concat(BackupRootHistory(c,t)).Any(x=>ProjectFolderPolicy.Overlaps(x,root)))throw new ArgumentException("Engineering storage cannot overlap administrative storage.");
  var initial=IsUnusedInitialEngineeringCorrection(c,t,roots,root);
  if(roots.Any(x=>ProjectFolderPolicy.Overlaps(x,root))&&!initial)throw new ArgumentException("Choose a separate new engineering directory. Only an unused initial location can be corrected to a parent or child.");
  if(Directory.Exists(root))
  {
   if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(root))throw new ArgumentException("New project root requires permissions review.");
   if(!initial&&Directory.EnumerateFileSystemEntries(root).Any())throw new ArgumentException("Select an empty new project directory; existing content requires separate migration review.");
  }
  else if(create)
  {
   WorkspaceConfidentiality.EnsureWorkspaceDirectory(root);
   if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(root)||Directory.EnumerateFileSystemEntries(root).Any())throw new ArgumentException("New project directory requires review.");
  }
  return root;
 }
 string? ReadEngineeringBinding(SqliteConnection c,SqliteTransaction t,long project)
 {
  using var q=Command(c,t,"SELECT action FROM audit_events WHERE entity='Project' AND entity_id=$p AND action LIKE 'EngineeringFolderRoot:%' ORDER BY id",("$p",project));
  using var rows=q.ExecuteReader();if(!rows.Read())return null;var root=rows.GetString(0)[EngineeringBindingPrefix.Length..];if(rows.Read())throw new ArgumentException("Engineering folder root binding requires review.");return root;
 }
 string EngineeringRootForProject(SqliteConnection c,SqliteTransaction t,long project,ConfiguredFolderPreferences settings)
 {
  var current=CurrentEngineeringRoot(c,t,settings);
  var root=ReadEngineeringBinding(c,t,project)??current;
  if(!EngineeringRootHistory(c,t).Contains(root,StringComparer.Ordinal))throw new ArgumentException("Engineering folder root was not approved.");
  return root;
 }
 public ConfiguredFolderPreferences ChangeConfiguredEngineeringRoot(int expectedRevision,string proposed,bool confirmed)
 {
  if(!confirmed)throw new ArgumentException("Confirm the new default explicitly.");
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);
  var prior=LoadFolderPreferences(c,t);
  if(prior.Revision!=expectedRevision||prior.Revision>=MaxWorkflowPreferenceRevisions)throw new ArgumentException("Company settings changed. Reload.");
  var current=CurrentEngineeringRoot(c,t,prior);var root=ReviewEngineeringRootChange(c,t,proposed,true);
  if(IsUnusedInitialEngineeringCorrection(c,t,EngineeringRootHistory(c,t),root))Audit(c,t,actor,InitialEngineeringCorrectionPrefix+root,"Firm",1);
  // Freeze all existing records at the previous root, including pending projects
  // not yet authorized. New records created after this transaction use the new root.
  var ids=new List<long>();
  using(var q=Command(c,t,"SELECT id FROM projects p WHERE NOT EXISTS(SELECT 1 FROM audit_events a WHERE a.entity='Project' AND a.entity_id=p.id AND a.action LIKE 'EngineeringFolderRoot:%') ORDER BY id LIMIT 100001"))
  using(var rows=q.ExecuteReader())while(rows.Read()){if(ids.Count>=100000)throw new ArgumentException("Project location history exceeds review limit.");ids.Add(rows.GetInt64(0));}
  foreach(var id in ids)Audit(c,t,actor,EngineeringBindingPrefix+current,"Project",id);
  Audit(c,t,actor,EngineeringRootPrefix+root,"Firm",1);
  return PublishWorkflowPreferences(c,t,actor,prior with{Revision=prior.Revision+1,EngineeringRoot=root});
 }
 public ConfiguredFolderPreferences SaveConfiguredFolderPreferences(int expectedRevision,bool automatic,IReadOnlyList<ProjectFolderTemplateItem> template,bool? organizeByYear=null)
 {
  var frozen=template.ToArray();_=ProjectFolderTemplate.Preview(frozen);
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);
  var prior=LoadFolderPreferences(c,t);
  if(prior.Revision!=expectedRevision||prior.Revision>=1000)throw new ArgumentException("Folder settings changed or require review. Reload.");
  var next=prior with{Revision=prior.Revision+1,Automatic=automatic,Template=Array.AsReadOnly(frozen),OrganizeByYear=organizeByYear??prior.OrganizeByYear};
  return PublishWorkflowPreferences(c,t,actor,next);
 }
 public ConfiguredFolderPreferences SaveConfiguredPlanningSuggestions(int expectedRevision,IReadOnlyList<string> phases,IReadOnlyList<string> activities)
 {
  var phaseNames=ReviewPlanningNames(phases,120);var activityNames=ReviewPlanningNames(activities,200);
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);
  var prior=LoadFolderPreferences(c,t);
  if(prior.Revision!=expectedRevision||prior.Revision>=1000)throw new ArgumentException("Company settings changed. Reload.");
  var next=prior with{Revision=prior.Revision+1,Phases=phaseNames,Activities=activityNames};
  return PublishWorkflowPreferences(c,t,actor,next);
 }
 ConfiguredFolderPreferences PublishWorkflowPreferences(SqliteConnection c,SqliteTransaction t,long actor,ConfiguredFolderPreferences next)
 {
  var dir=FolderPreferencesDirectory(true)!;
  var path=LocalStoragePath.FilePath(Path.Combine(dir,$"{next.Revision:D6}.json"),mustExist:false,mustBeNew:true,rejectSidecars:true);
  var bytes=JsonSerializer.SerializeToUtf8Bytes(next);
  if(bytes.Length>MaxWorkflowPreferenceBytes)throw new ArgumentException("Company preference history record exceeds storage limit.");
  using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
  {stream.Write(bytes);stream.Flush(true);}
  Audit(c,t,actor,"SaveConfiguredFolderPreferences:"+Convert.ToHexString(SHA256.HashData(bytes)),"Firm",1);
  var read=LoadFolderPreferences(c,t);
  if(read.Revision!=next.Revision||read.Automatic!=next.Automatic||read.OrganizeByYear!=next.OrganizeByYear||read.AdministrativeRoot!=next.AdministrativeRoot||read.EngineeringRoot!=next.EngineeringRoot||read.AutomaticAdministrativeFolders!=next.AutomaticAdministrativeFolders||!read.Template.SequenceEqual(next.Template)||!read.Phases!.SequenceEqual(next.Phases??PlanningSuggestions.Phases)||!read.Activities!.SequenceEqual(next.Activities??PlanningSuggestions.Activities))throw new InvalidOperationException("Company preference readback failed.");
  if(!JsonSerializer.SerializeToUtf8Bytes(read.ProjectOverrides??Array.Empty<ProjectFolderOverride>()).SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(next.ProjectOverrides??Array.Empty<ProjectFolderOverride>())))throw new InvalidOperationException("Project folder preference readback failed.");
  t.Commit();return read;
 }
 // Called only after start authorization commits. Failure is reported separately
 // and must never undo authorization or cause duplicate project creation.
 public string ProvisionConfiguredFoldersAfterStart(long project)
 {
  if(productionFixtureLayout==null)return "Folder automation unavailable.";
  using(var c=Open())using(var t=c.BeginTransaction(deferred:true))
  {
   Require(c,t,"Projects.Setup");RequireProjectView(c,t);
   if(OperationalState(c,t,project)!="Active"||!ConflictCleared(c,t,project))throw new ArgumentException("Current authorized active project required.");
  }
  var settings=ReadProjectFolderPreferences(project);if(!settings.Automatic)return "Automatic folder creation is disabled.";
  var result=SetupProductionFixtureFolders(project,settings.Template,true,settings.Revision);
  return $"Project folders ready: {result.ProjectDirectory}";
 }
}
