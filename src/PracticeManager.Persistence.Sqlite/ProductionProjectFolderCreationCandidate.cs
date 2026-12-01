using System.Text;
using PracticeManager.Core;

namespace PracticeManager.Persistence;

// Unwired candidate: exercised only with disposable synthetic workspaces.
// Future caller must bind the project number, approved root, template, actor
// and project state to the current authorized production transaction.
internal static class ProductionProjectFolderCreationCandidate
{
 const string MarkerName=".crc-project-identity";
 static bool Exists(string path)
 {
  try{_=File.GetAttributes(path);return true;}
  catch(FileNotFoundException){return false;}
  catch(DirectoryNotFoundException){return false;}
 }
 static void VerifyDirectory(string path)
 {
  _=LocalStoragePath.DirectoryPath(path);
  if(!OperatingSystem.IsWindows()||!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(path))
   throw new ArgumentException("Project directory permissions require review.");
 }
 static void VerifyMarker(string directory,byte[] expected)
 {
  VerifyDirectory(directory);
  var path=LocalStoragePath.FilePath(Path.Combine(directory,MarkerName),mustExist:true,rejectSidecars:true);
  if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(path))throw new ArgumentException("Project identity permissions require review.");
  using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
  if(stream.Length!=expected.Length)throw new ArgumentException("Project directory identity requires review.");
  var actual=new byte[expected.Length];stream.ReadExactly(actual);
  if(!actual.SequenceEqual(expected))throw new ArgumentException("Project directory identity requires review.");
 }
 // Read-only lookup: never create or adopt an unmarked directory.
 internal static string? ReadVerifiedFolder(ProductionStorageBoundary layout,string expectedWorkspaceId,string projectNumber,bool byYear=false,string? approvedRoot=null,bool qualified=false,bool schema54=false,string? boundRelative=null)
 {
  var current=ProductionStorageBoundary.ReviewForDailyUse(Path.GetDirectoryName(layout.DataRoot)!,layout.ProjectRoot,layout.BackupRoot);
  if(current.DatabasePath!=layout.DatabasePath||ProductionWorkspaceIdentityCandidate.VerifyExisting(current,qualified,schema54)!=expectedWorkspaceId)
   throw new ArgumentException("Workspace identity changed; folder lookup stopped.");
  var storage=approvedRoot==null?layout:ProductionStorageBoundary.ReviewForDailyUse(Path.GetDirectoryName(layout.DataRoot)!,approvedRoot,layout.BackupRoot);
  VerifyDirectory(storage.ProjectRoot);
  var target=ProductionProjectFolderPolicy.ResolveProjectDirectory(storage,projectNumber,byYear,boundRelative);
  if(!Exists(target))return null;
  VerifyMarker(target,Encoding.ASCII.GetBytes("CRC-PROJECT-V1:"+expectedWorkspaceId+":"+projectNumber));
  return target;
 }
 internal static (string ProjectDirectory,int Created,int Existing) CreateFixtureFolders(
  ProductionStorageBoundary layout,string expectedWorkspaceId,string projectNumber,
  IReadOnlyList<ProjectFolderTemplateItem> selection,IReadOnlyList<ProjectFolderTemplateItem>? approvedTemplate=null,bool byYear=false,string? approvedRoot=null,bool qualified=false,bool schema54=false,string? boundRelative=null)
 {
  var frozen=selection.ToArray();
  var allowed=(approvedTemplate??ProjectFolderTemplate.Defaults).Select(x=>x.Name).ToHashSet(StringComparer.Ordinal);
  if(frozen.Any(x=>!allowed.Contains(x.Name)))throw new ArgumentException("Select only approved project folder names.");
  void VerifyWorkspace()
  {
   var current=ProductionStorageBoundary.ReviewForDailyUse(Path.GetDirectoryName(layout.DataRoot)!,layout.ProjectRoot,layout.BackupRoot);
   if(current.DatabasePath!=layout.DatabasePath||
      ProductionWorkspaceIdentityCandidate.VerifyExisting(current,qualified,schema54)!=expectedWorkspaceId)
    throw new ArgumentException("Workspace identity changed; folder setup stopped.");
  }
  VerifyWorkspace();
  var storage=approvedRoot==null?layout:ProductionStorageBoundary.ReviewForDailyUse(Path.GetDirectoryName(layout.DataRoot)!,approvedRoot,layout.BackupRoot);
  VerifyDirectory(storage.ProjectRoot);
  var target=ProductionProjectFolderPolicy.ResolveProjectDirectory(storage,projectNumber,byYear,boundRelative);
  var children=ProductionProjectFolderPolicy.ResolveTemplateDirectories(storage,projectNumber,frozen,byYear,boundRelative);
  var expected=Encoding.ASCII.GetBytes("CRC-PROJECT-V1:"+expectedWorkspaceId+":"+projectNumber);
  if(Exists(target))VerifyMarker(target,expected);
  else
  {
   VerifyWorkspace();VerifyDirectory(storage.ProjectRoot);
   var parent=Path.GetDirectoryName(target)!;
   if(parent!=storage.ProjectRoot){if(!Exists(parent))WorkspaceConfidentiality.EnsureWorkspaceDirectory(parent);VerifyDirectory(parent);}
   if(Exists(target))throw new ArgumentException("Project directory appeared; review before retrying.");
   WorkspaceConfidentiality.EnsureWorkspaceDirectory(target);
   VerifyDirectory(target);
   if(Directory.EnumerateFileSystemEntries(target).Any())throw new ArgumentException("New project directory is not empty; review before retrying.");
   var marker=LocalStoragePath.FilePath(Path.Combine(target,MarkerName),mustExist:false,mustBeNew:true,rejectSidecars:true);
   using(var stream=new FileStream(marker,FileMode.CreateNew,FileAccess.Write,FileShare.None))
   {stream.Write(expected);stream.Flush(true);}
   VerifyMarker(target,expected);
  }
  int created=0,existing=0;
  foreach(var child in children)
  {
   VerifyWorkspace();VerifyDirectory(storage.ProjectRoot);VerifyMarker(target,expected);
   if(Exists(child)){VerifyDirectory(child);existing++;continue;}
   WorkspaceConfidentiality.EnsureWorkspaceDirectory(child);
   VerifyDirectory(child);created++;
  }
  VerifyWorkspace();VerifyMarker(target,expected);
  // A partial failure deliberately leaves completed folders and marker intact.
  // No rollback deletes user files. A retry rechecks the complete current plan.
  return(target,created,existing);
 }
}
