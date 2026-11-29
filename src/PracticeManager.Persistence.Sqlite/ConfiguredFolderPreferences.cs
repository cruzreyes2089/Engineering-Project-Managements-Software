using System.Text.Json;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed record ConfiguredFolderPreferences(int Revision,bool Automatic,IReadOnlyList<ProjectFolderTemplateItem> Template,string Workspace);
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
 ConfiguredFolderPreferences LoadFolderPreferences()
 {
  var current=new ConfiguredFolderPreferences(0,false,ProjectFolderTemplate.Defaults,productionFixtureIdentity??throw new UnauthorizedAccessException("Configured workspace required."));
  var dir=FolderPreferencesDirectory(false);if(dir==null)return current;
  var files=Directory.EnumerateFileSystemEntries(dir).Take(1001).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
  if(files.Length>1000)throw new ArgumentException("Folder preferences history requires review.");
  foreach(var entry in files)
  {
   var path=LocalStoragePath.FilePath(entry,mustExist:true,rejectSidecars:true);
   if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(path)||Path.GetFileName(path)!=$"{current.Revision+1:D6}.json")throw new ArgumentException("Folder preferences history invalid.");
   using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
   if(stream.Length is <2 or >16384)throw new ArgumentException("Folder preferences record invalid.");
   var stored=JsonSerializer.Deserialize<ConfiguredFolderPreferences>(stream)??throw new ArgumentException("Folder preferences record invalid.");
   if(stored.Revision!=current.Revision+1||stored.Template==null||stored.Workspace!=current.Workspace)throw new ArgumentException("Folder preferences revision invalid.");
   _=ProjectFolderTemplate.Preview(stored.Template);
   current=stored with{Template=Array.AsReadOnly(stored.Template.ToArray())};
  }
  return current;
 }
 public ConfiguredFolderPreferences ReadConfiguredFolderPreferences()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);
  try{RequireAdministration(c,t);}catch(UnauthorizedAccessException){RequireProjectView(c,t);Require(c,t,"Projects.Setup");}
  return LoadFolderPreferences();
 }
 public string ReadConfiguredProjectRoot()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireAdministration(c,t);
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException();
  return layout.ProjectRoot;
 }
 public ConfiguredFolderPreferences SaveConfiguredFolderPreferences(int expectedRevision,bool automatic,IReadOnlyList<ProjectFolderTemplateItem> template)
 {
  var frozen=template.ToArray();_=ProjectFolderTemplate.Preview(frozen);
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);
  var prior=LoadFolderPreferences();
  if(prior.Revision!=expectedRevision||prior.Revision>=1000)throw new ArgumentException("Folder settings changed or require review. Reload.");
  var next=new ConfiguredFolderPreferences(prior.Revision+1,automatic,Array.AsReadOnly(frozen),prior.Workspace);
  var dir=FolderPreferencesDirectory(true)!;
  var path=LocalStoragePath.FilePath(Path.Combine(dir,$"{next.Revision:D6}.json"),mustExist:false,mustBeNew:true,rejectSidecars:true);
  using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
  {stream.Write(JsonSerializer.SerializeToUtf8Bytes(next));stream.Flush(true);}
  var read=LoadFolderPreferences();
  if(read.Revision!=next.Revision||read.Automatic!=automatic||!read.Template.SequenceEqual(frozen))throw new InvalidOperationException("Folder preference readback failed.");
  Audit(c,t,actor,"SaveConfiguredFolderPreferences","Firm",1);t.Commit();return read;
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
  var settings=ReadConfiguredFolderPreferences();if(!settings.Automatic)return "Automatic folder creation is disabled.";
  var result=SetupProductionFixtureFolders(project,settings.Template,true,settings.Revision);
  return $"Project folders ready: {result.ProjectDirectory}";
 }
}
