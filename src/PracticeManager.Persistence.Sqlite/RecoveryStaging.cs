using PracticeManager.Core;
using System.Security.Cryptography;
namespace PracticeManager.Persistence;

// Application-owned, same-volume staging in the requested destination parent.
// No recursive deletion or alteration of existing destination/source ACLs.
internal sealed class RecoveryStaging:IDisposable
{
 readonly string directory;
 readonly string target;
 public string FilePath{get;}
 public RecoveryStaging(string destination)
 {
  target=LocalStoragePath.FilePath(destination,mustExist:false,mustBeNew:true,rejectSidecars:true);
  directory=Path.Combine(Path.GetDirectoryName(target)!,".r-"+Guid.NewGuid().ToString("N"));
  if(Directory.Exists(directory)||File.Exists(directory))throw new InvalidOperationException("Recovery staging collision.");
  // Reserve space for SQLite journal suffix and terminating null before creating anything.
  // Short internal names keep the full random GUID and same-volume private staging.
  FilePath=Path.Combine(directory,"b");
  ReviewDatabasePathLength(FilePath);
  WorkspaceConfidentiality.EnsureWorkspaceDirectory(directory);
  VerifyPrivateDirectory();
 }
 internal static void ReviewDatabasePathLength(string path)
 {
  if(OperatingSystem.IsWindows()&&path.Length+"-journal".Length>=260)
   throw new ArgumentException("The backup location is too deeply nested for SQLite journal files. Choose a shorter local backup folder; existing files were not changed.");
 }
 internal void VerifyPrivateDirectory()
 {
  LocalStoragePath.DirectoryPath(directory);
  if(OperatingSystem.IsWindows()&&!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(directory))
   throw new InvalidOperationException("Recovery staging permissions require manual review.");
 }
 internal static void VerifyIdentity(string path,long expectedBytes,string expectedHash)
 {
  var full=LocalStoragePath.FilePath(path,mustExist:true,rejectSidecars:true);
  using var read=new FileStream(full,FileMode.Open,FileAccess.Read,FileShare.Read);
  if(expectedBytes<1||read.Length!=expectedBytes||
     !string.Equals(Convert.ToHexString(SHA256.HashData(read)),expectedHash,StringComparison.OrdinalIgnoreCase)||
     read.Length!=expectedBytes)
   throw new InvalidOperationException("File content verification failed; review any published file manually.");
 }
 public void Publish(long expectedBytes,string expectedHash)
 {
  VerifyPrivateDirectory();
  LocalStoragePath.FilePath(FilePath,mustExist:true,rejectSidecars:true);
  LocalStoragePath.FilePath(target,mustExist:false,mustBeNew:true,rejectSidecars:true);
  WorkspaceConfidentiality.ProtectOwnedStagingFile(FilePath);
  VerifyIdentity(FilePath,expectedBytes,expectedHash);
  File.Move(FilePath,target,false);
  // Do not report success if the destination filesystem did not retain the protected DACL.
  // Leave any already-published file intact for manual review; never silently delete it.
  if(OperatingSystem.IsWindows()&&!WorkspaceConfidentiality.HasRestrictedFileAcl(target))
   throw new InvalidOperationException("Recovery file published but permissions require manual review.");
  VerifyIdentity(target,expectedBytes,expectedHash);
 }
 public void Dispose()
 {
  LocalStoragePath.DirectoryPath(directory);
  foreach(var name in new[]{"b","b-journal","b-wal","b-shm"})
  {
   var path=Path.Combine(directory,name);
   FileAttributes a;
   try{a=File.GetAttributes(path);}catch(FileNotFoundException){continue;}
   if((a&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)
    throw new InvalidOperationException("Unexpected staging entry; manual cleanup required.");
   File.Delete(path);
  }
  Directory.Delete(directory,false);
 }
}
