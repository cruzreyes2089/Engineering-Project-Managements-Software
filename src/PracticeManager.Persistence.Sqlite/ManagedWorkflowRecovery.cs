using Microsoft.Data.Sqlite;
using PracticeManager.Core;
using System.Security.Cryptography;
using System.Text.Json;

namespace PracticeManager.Persistence;

public sealed partial class LocalPractice
{
 const string WorkflowRecoveryFormat="CRC-WorkflowRecovery-v1";
 const int WorkflowRecoveryMaxBytes=180*1024*1024;
 sealed record WorkflowRecoveryBundle(string Format,string Workspace,string DatabaseFile,string DatabaseSha256,byte[][] Records);

 // Read only the already verified isolated database image. The saved
 // preference bytes must agree with the audit events in that exact image.
 void VerifyWorkflowRecoveryDatabase(string path,string expectedHash,WorkflowRecoveryBundle bundle)
 {
  if(bundle.Format!=WorkflowRecoveryFormat||bundle.Workspace!=productionFixtureIdentity||
     bundle.Records==null||bundle.DatabaseSha256!=expectedHash||
     !ManagedBackupName.IsMatch(bundle.DatabaseFile))
   throw new ArgumentException("Workflow recovery identity mismatch.");
  using var image=new FileStream(LocalStoragePath.FilePath(path,mustExist:true,rejectSidecars:true),FileMode.Open,FileAccess.Read,FileShare.Read);
  if(!string.Equals(Convert.ToHexString(SHA256.HashData(image)),expectedHash,StringComparison.OrdinalIgnoreCase))
   throw new ArgumentException("Workflow recovery database digest mismatch.");
  using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly,ForeignKeys=true,Pooling=false,DefaultTimeout=10}.ToString());
  db.Open();Exec(db,null,"PRAGMA trusted_schema=OFF; PRAGMA query_only=ON");
  using var t=db.BeginTransaction(deferred:true);
  ProductionWorkspaceIdentityCandidate.VerifyRecoveryIdentity(db,t,bundle.Workspace,qualifiedSchema53,qualifiedSchema54);
  ProductionWorkspaceIdentityCandidate.VerifyConfiguredRoots(db,t,productionFixtureLayout!);
  _=ValidateWorkflowPreferenceBytes(bundle.Workspace,WorkflowPreferenceDigests(db,t),bundle.Records);
 }
 string WriteWorkflowRecoveryBundle(string path,byte[] bytes)
 {
  if(bytes.Length is <2 or >WorkflowRecoveryMaxBytes)throw new ArgumentException("Workflow recovery bundle size invalid.");
  var target=LocalStoragePath.FilePath(path,mustExist:false,mustBeNew:true,rejectSidecars:true);
  VerifyProductionRecoveryDestination(target);
  using(var stream=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None))
  {stream.Write(bytes);stream.Flush(true);}
  WorkspaceConfidentiality.ProtectOwnedStagingFile(target);
  var expected=Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
  using var read=new FileStream(target,FileMode.Open,FileAccess.Read,FileShare.Read);
  if(read.Length!=bytes.Length||!string.Equals(Convert.ToHexString(SHA256.HashData(read)),expected,StringComparison.OrdinalIgnoreCase))
   throw new InvalidOperationException("Workflow recovery bundle readback failed.");
  return expected;
 }
 string CreateManagedWorkflowBundle(RecoveryCopyResult database)
 {
  var bundle=new WorkflowRecoveryBundle(WorkflowRecoveryFormat,productionFixtureIdentity!,Path.GetFileName(database.Path),database.Sha256,ReadWorkflowPreferenceBytes().ToArray());
  VerifyWorkflowRecoveryDatabase(database.Path,database.Sha256,bundle);
  return WriteWorkflowRecoveryBundle(database.Path+".workflow.json",JsonSerializer.SerializeToUtf8Bytes(bundle));
 }
 byte[] ReadManagedWorkflowBundle(string path,ManagedBackupReceipt receipt)
 {
  var target=LocalStoragePath.FilePath(path+".workflow.json",mustExist:true,rejectSidecars:true);
  VerifyHistoricalRecoverySource(target);
  if(!WorkspaceConfidentiality.HasRestrictedFileAcl(target))throw new ArgumentException("Workflow recovery bundle permissions require review.");
  using var stream=new FileStream(target,FileMode.Open,FileAccess.Read,FileShare.Read);
  if(stream.Length is <2 or >WorkflowRecoveryMaxBytes)throw new ArgumentException("Workflow recovery bundle size invalid.");
  var bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);
  if(!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)),receipt.WorkflowSha256,StringComparison.OrdinalIgnoreCase))
   throw new ArgumentException("Workflow recovery bundle digest mismatch.");
  var bundle=JsonSerializer.Deserialize<WorkflowRecoveryBundle>(bytes)??throw new ArgumentException("Workflow recovery bundle invalid.");
  if(bundle.DatabaseFile!=receipt.FileName)throw new ArgumentException("Workflow recovery filename mismatch.");
  VerifyWorkflowRecoveryDatabase(path,receipt.Sha256,bundle);
  return bytes;
 }
}
