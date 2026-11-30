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
  var stream=BackupOperationLease.Acquire(layout.DataRoot);
  try
  {
   if(generation!=sessionGeneration||RequireManagedBackupAccess()!=actor)throw new UnauthorizedAccessException();
   return stream;
  }
  catch{stream.Dispose();throw;}
 }
}
