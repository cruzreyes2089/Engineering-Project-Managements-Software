namespace PracticeManager.Core;

// Local protected workspace coordination only; no scheduler authorization.
public static class BackupOperationLease
{
 public static IDisposable Acquire(string dataRoot)
 {
  var root=LocalStoragePath.DirectoryPath(dataRoot);
  if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(root))throw new ArgumentException("Backup coordination directory requires review.");
  var path=LocalStoragePath.FilePath(Path.Combine(root,"managed-backup.lock"),mustExist:false,rejectSidecars:true);
  var stream=new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
  try
  {
   if(stream.Length!=0||!WorkspaceConfidentiality.HasRestrictedWorkspaceFileHandleAcl(stream))
    throw new ArgumentException("Backup operation lock requires review.");
   return stream;
  }
  catch{stream.Dispose();throw;}
 }
}
