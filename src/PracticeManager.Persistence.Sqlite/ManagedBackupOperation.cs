using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed partial class LocalPractice
{
 // Shared across processes on the same protected local workspace. A crash
 // releases the OS file handle; the empty lock file is deliberately retained.
 // This is not a remote file lock, a scheduler identity or authorization.
 internal IDisposable AcquireManagedBackupOperation()
 {
  var actor=RequireManagedBackupAccess();var generation=sessionGeneration;
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException("Configured workspace required.");
  layout.VerifyExistingPrivateDataLayout();
  var path=LocalStoragePath.FilePath(Path.Combine(layout.DataRoot,"managed-backup.lock"),mustExist:false,rejectSidecars:true);
  if(File.Exists(path)&&!WorkspaceConfidentiality.HasWorkspaceFileAcl(path))
   throw new ArgumentException("Backup operation lock permissions require review.");
  var stream=new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
  try
  {
   // The file has no payload, is never truncated, and cannot be repurposed.
   if(stream.Length!=0||!WorkspaceConfidentiality.HasWorkspaceFileAcl(path))
    throw new ArgumentException("Backup operation lock requires review.");
   if(generation!=sessionGeneration||RequireManagedBackupAccess()!=actor)throw new UnauthorizedAccessException();
   return stream;
  }
  catch{stream.Dispose();throw;}
 }
}
