using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

// Exact local rollback evidence is NOT a portable sanitized recovery export.
// It may contain locally protected accounting credentials. Never attach/send
// it or open it as a second workspace. Retain the existing release/recovery
// authorization gates; no active database or installed program is replaced.
internal static class InstalledWorkspaceUpgradePreparation
{
 internal sealed record Result(string Workspace,int SourceSchema,int TargetSchema,string SourceHash,string TargetHash,long SourceBytes,string RecoveryDirectory,string RollbackPath,string StagedPath,string ReceiptPath,int PreferenceRevisions);
 sealed record Receipt(string Format,string Workspace,int SourceSchema,int TargetSchema,string SourceHash,string TargetHash,long SourceBytes,string PreferencesHash,int PreferenceRevisions,string CreatedUtc);
 static void Require(bool ok){if(!ok)throw new ArgumentException("Closed workspace upgrade requires review. Do not retry automatically; check retained recovery and pending evidence.");}
 static string Hash(Stream s){s.Position=0;return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();}
 static string HashFile(string path){using var s=new FileStream(LocalStoragePath.FilePath(path,mustExist:true,rejectSidecars:true),FileMode.Open,FileAccess.Read,FileShare.Read);return Hash(s);}
 static void Write(string path,byte[] bytes)
 {
  _=LocalStoragePath.FilePath(path,mustExist:false,mustBeNew:true,rejectSidecars:true);
  using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){output.Write(bytes);output.Flush(true);}
  WorkspaceConfidentiality.ProtectOwnedStagingFile(path);
  RecoveryStaging.VerifyIdentity(path,bytes.LongLength,Convert.ToHexString(SHA256.HashData(bytes)));
  Require(WorkspaceConfidentiality.HasRestrictedFileAcl(path));
 }
 static void Copy(Stream input,string target,long length,string hash)
 {
  _=LocalStoragePath.FilePath(target,mustExist:false,mustBeNew:true,rejectSidecars:true);input.Position=0;
  using(var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None)){input.CopyTo(output);output.Flush(true);Require(output.Length==length);}
  WorkspaceConfidentiality.ProtectOwnedStagingFile(target);
  RecoveryStaging.VerifyIdentity(target,length,hash);Require(WorkspaceConfidentiality.HasRestrictedFileAcl(target));
 }
 static SqliteConnection Open(string path,SqliteOpenMode mode)
 {
  var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=mode,Pooling=false,ForeignKeys=true,DefaultTimeout=10}.ToString());
  try{db.Open();Exec(db,null,"PRAGMA trusted_schema=OFF");Require(Number(db,null,"PRAGMA foreign_keys")==1&&Number(db,null,"PRAGMA trusted_schema")==0);return db;}catch{db.Dispose();throw;}
 }
 static SqliteCommand Q(SqliteConnection db,SqliteTransaction? t,string sql){var q=db.CreateCommand();q.Transaction=t;q.CommandText=sql;return q;}
 static long Number(SqliteConnection db,SqliteTransaction? t,string sql){using var q=Q(db,t,sql);return Convert.ToInt64(q.ExecuteScalar());}
 static void Exec(SqliteConnection db,SqliteTransaction? t,string sql){using var q=Q(db,t,sql);q.ExecuteNonQuery();}
 static void Integrity(SqliteConnection db,SqliteTransaction? t)
 {
  using(var q=Q(db,t,"PRAGMA integrity_check"))using(var rows=q.ExecuteReader())Require(rows.Read()&&rows.GetString(0)=="ok"&&!rows.Read());
  using(var q=Q(db,t,"PRAGMA foreign_key_check"))using(var rows=q.ExecuteReader())Require(!rows.Read());
 }
 // Called under the same closed program/workspace leases. This is not a
 // release authorization: the production installer must separately bind
 // the exact prepared result to the approved release and recovery signer.
 internal static void PromotePreparedFixture(ProductionStorageBoundary layout,string identity,Result prepared,Func<IReadOnlyList<byte[]>> readPreferences,string pendingPath)
 {
  Require(prepared.Workspace==identity&&prepared.SourceSchema is 47 or 50&&prepared.TargetSchema==53);
  ProductionWorkspaceIdentityCandidate.VerifyMarkerAndLayout(layout,identity);
  var root=layout.VerifyBackupDestination();
  var dir=LocalStoragePath.DirectoryPath(prepared.RecoveryDirectory);
  Require(Path.GetDirectoryName(dir)==root&&Path.GetFileName(dir).StartsWith("upgrade-",StringComparison.Ordinal)&&WorkspaceConfidentiality.HasRestrictedDirectoryAcl(dir));
  Require(prepared.RollbackPath==Path.Combine(dir,"rollback.db")&&prepared.StagedPath==Path.Combine(dir,"stage.db")&&prepared.ReceiptPath==Path.Combine(dir,"prepared.json"));
  byte[] ReadBounded(string path,long limit)
  {
   path=LocalStoragePath.FilePath(path,mustExist:true,rejectSidecars:true);
   Require(WorkspaceConfidentiality.HasRestrictedFileAcl(path));
   using var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
   Require(f.Length>0&&f.Length<=limit);var bytes=new byte[(int)f.Length];f.ReadExactly(bytes);return bytes;
  }
  var receiptBytes=ReadBounded(prepared.ReceiptPath,16384);
  var receipt=JsonSerializer.Deserialize<Receipt>(receiptBytes)??throw new ArgumentException("Prepared recovery receipt missing.");
  Require(JsonSerializer.SerializeToUtf8Bytes(receipt).SequenceEqual(receiptBytes)&&receipt.Format=="CRC-ClosedUpgradePreparation-v1"&&receipt.Workspace==identity&&receipt.SourceSchema==prepared.SourceSchema&&receipt.TargetSchema==53&&receipt.SourceHash==prepared.SourceHash&&receipt.TargetHash==prepared.TargetHash&&receipt.SourceBytes==prepared.SourceBytes&&receipt.PreferenceRevisions==prepared.PreferenceRevisions);
  var preferences=ReadBounded(Path.Combine(dir,"preferences.json"),180L*1024*1024);
  Require(Convert.ToHexString(SHA256.HashData(preferences)).ToLowerInvariant()==receipt.PreferencesHash&&JsonSerializer.SerializeToUtf8Bytes(readPreferences().ToArray()).SequenceEqual(preferences));
  var records=JsonSerializer.Deserialize<byte[][]>(preferences)??throw new ArgumentException("Prepared preferences missing.");
  Require(records.Length==receipt.PreferenceRevisions);
  var live=LocalStoragePath.FilePath(layout.DatabasePath,mustExist:true,rejectSidecars:true);
  Require(WorkspaceConfidentiality.HasRestrictedFileAcl(prepared.RollbackPath)&&WorkspaceConfidentiality.HasRestrictedFileAcl(prepared.StagedPath));
  RecoveryStaging.VerifyIdentity(prepared.RollbackPath,receipt.SourceBytes,receipt.SourceHash);
  RecoveryStaging.VerifyIdentity(live,receipt.SourceBytes,receipt.SourceHash);
  var targetBytes=new FileInfo(prepared.StagedPath).Length;
  RecoveryStaging.VerifyIdentity(prepared.StagedPath,targetBytes,receipt.TargetHash);
  using(var db=Open(prepared.StagedPath,SqliteOpenMode.ReadOnly))
  using(var t=db.BeginTransaction(deferred:true))
  {
   ProductionWorkspaceIdentityCandidate.VerifyConnectionIdentity(db,t,identity,true);
   ProductionWorkspaceIdentityCandidate.VerifyConfiguredRoots(db,t,layout);
   Require(Number(db,t,"PRAGMA user_version")==53);
   _=LocalPractice.ValidateWorkflowPreferenceBytes(identity,LocalPractice.WorkflowPreferenceDigests(db,t),records);Integrity(db,t);
  }
  // Make the replacement on the live volume, not across drives. Retain
  // both exact pre-upgrade copies. The pending marker prevents ordinary
  // startup on any interrupted transition. No automatic destructive rollback.
  var token=Guid.NewGuid().ToString("N");
  var target=Path.Combine(layout.DataRoot,"upgrade-target-"+token+".db");
  var retained=Path.Combine(layout.DataRoot,"upgrade-original-"+token+".db");
  _=LocalStoragePath.FilePath(retained,mustExist:false,mustBeNew:true,rejectSidecars:true);
  _=LocalStoragePath.FilePath(pendingPath,mustExist:false,mustBeNew:true,rejectSidecars:true);
  using(var stage=new RecoveryStaging(target))
  {
   using(var input=new FileStream(prepared.StagedPath,FileMode.Open,FileAccess.Read,FileShare.Read))
   {Require(Hash(input)==receipt.TargetHash);Copy(input,stage.FilePath,targetBytes,receipt.TargetHash);}
   stage.Publish(targetBytes,receipt.TargetHash);
  }
  Write(pendingPath,JsonSerializer.SerializeToUtf8Bytes(new{Format="CRC-UpgradePromotion-v1",Workspace=identity,Source=receipt.SourceHash,Target=receipt.TargetHash,Recovery=dir,Retained=retained,Replacement=target}));
  RecoveryStaging.VerifyIdentity(live,receipt.SourceBytes,receipt.SourceHash);
  RecoveryStaging.VerifyIdentity(target,targetBytes,receipt.TargetHash);
  // File.Replace merges Windows ACL metadata and may introduce duplicate
  // rules that fail the exact workspace policy. Instead, publish a second
  // verified original before the same-directory overwrite rename. The new
  // file already has the required explicit private DACL. No ACL is weakened,
  // and no original is deleted without two verified retained copies.
  using(var original=new FileStream(live,FileMode.Open,FileAccess.Read,FileShare.Read))
  {Require(Hash(original)==receipt.SourceHash);Copy(original,retained,receipt.SourceBytes,receipt.SourceHash);}
  RecoveryStaging.VerifyIdentity(prepared.RollbackPath,receipt.SourceBytes,receipt.SourceHash);
  RecoveryStaging.VerifyIdentity(live,receipt.SourceBytes,receipt.SourceHash);
  RecoveryStaging.VerifyIdentity(target,targetBytes,receipt.TargetHash);
  File.Move(target,live,true);
  Require(WorkspaceConfidentiality.HasRestrictedDirectoryAcl(layout.DataRoot)&&WorkspaceConfidentiality.HasRestrictedFileAcl(live)&&WorkspaceConfidentiality.HasRestrictedFileAcl(retained));
  RecoveryStaging.VerifyIdentity(live,targetBytes,receipt.TargetHash);
  RecoveryStaging.VerifyIdentity(retained,receipt.SourceBytes,receipt.SourceHash);
  RecoveryStaging.VerifyIdentity(prepared.RollbackPath,receipt.SourceBytes,receipt.SourceHash);
  Require(ProductionWorkspaceIdentityCandidate.VerifyExisting(layout,true)==identity);
  Require(JsonSerializer.SerializeToUtf8Bytes(readPreferences().ToArray()).SequenceEqual(preferences));
  // The test-only caller clears the marker after this exact verification.
  // Installed dispatch will also need successful program registration.
 }
 internal static Result Prepare(ProductionStorageBoundary layout,string identity,string expectedSourceHash,Func<IReadOnlyList<byte[]>> readPreferences,Func<bool> bindingStillCurrent)
 {
  Require(OperatingSystem.IsWindows()&&expectedSourceHash.Length==64&&expectedSourceHash.All(ch=>ch is >= '0' and <= '9' or >= 'a' and <= 'f'));
  ProductionWorkspaceIdentityCandidate.VerifyMarkerAndLayout(layout,identity);
  Require(bindingStillCurrent());
  var source=LocalStoragePath.FilePath(layout.DatabasePath,mustExist:true,rejectSidecars:true);
  var backupRoot=layout.VerifyBackupDestination();
  using var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read);
  var length=input.Length;Require(length is >=512 and <=4L*1024*1024*1024&&Hash(input)==expectedSourceHash);
  // Read preferences while the source database cannot be written. Their exact
  // audit digest sequence is checked against the immutable rollback image.
  var records=readPreferences().ToArray();
  var directory=Path.Combine(backupRoot,"upgrade-"+Guid.NewGuid().ToString("N"));
  Require(!File.Exists(directory)&&!Directory.Exists(directory));
  var rollback=Path.Combine(directory,"rollback.db");var staged=Path.Combine(directory,"stage.db");
  RecoveryStaging.ReviewDatabasePathLength(rollback);RecoveryStaging.ReviewDatabasePathLength(staged);
  WorkspaceConfidentiality.EnsureWorkspaceDirectory(directory);
  Require(WorkspaceConfidentiality.HasRestrictedDirectoryAcl(directory)&&!Directory.EnumerateFileSystemEntries(directory).Any());
  Copy(input,rollback,length,expectedSourceHash);
  int initial;string? originalMode=null;string before;
  using(var db=Open(rollback,SqliteOpenMode.ReadOnly))
  using(var t=db.BeginTransaction(deferred:true))
  {
   ProductionWorkspaceIdentityCandidate.VerifyConnectionIdentity(db,t,identity);
   ProductionWorkspaceIdentityCandidate.VerifyConfiguredRoots(db,t,layout);
   initial=(int)Number(db,t,"PRAGMA user_version");Require(initial is 47 or 50&&Number(db,t,"SELECT count(*) FROM firms WHERE id=1")==1);
   if(initial==50)originalMode=LocalPractice.VerifyFirmComplianceLayout(db,t);
   _=LocalPractice.ValidateWorkflowPreferenceBytes(identity,LocalPractice.WorkflowPreferenceDigests(db,t),records);
   Integrity(db,t);before=DatabasePreservationWitness.Capture(db,t,initial,false);
  }
  // Exact owner-local preference bytes are separately recoverable, including
  // all historical root bindings and template revisions referenced by the DB.
  var preferenceBytes=JsonSerializer.SerializeToUtf8Bytes(records);
  var preferenceHash=Convert.ToHexString(SHA256.HashData(preferenceBytes)).ToLowerInvariant();
  Write(Path.Combine(directory,"preferences.json"),preferenceBytes);
  using(var backup=new FileStream(rollback,FileMode.Open,FileAccess.Read,FileShare.Read))Copy(backup,staged,length,expectedSourceHash);
  using(var db=Open(staged,SqliteOpenMode.ReadWrite))
  {
   using(var t=db.BeginTransaction(deferred:false))
   {
    ProductionWorkspaceIdentityCandidate.VerifyConnectionIdentity(db,t,identity);ProductionWorkspaceIdentityCandidate.VerifyConfiguredRoots(db,t,layout);
    Require(DatabasePreservationWitness.Capture(db,t,initial,false)==before);
    // Only the detached staged file changes its application_id temporarily.
    // The existing migration entry points continue rejecting live identities.
    Exec(db,t,"PRAGMA application_id=0");
    _=DirectWorkTargetMigrationCandidate.Apply(db,t);t.Commit();
   }
   DirectWorkLedgerMigrationCandidate.Apply(db);
   ProposalIntakeMigrationCandidate.Apply(db);
   using(var t=db.BeginTransaction(deferred:false))
   {
    DirectWorkLedgerMigrationCandidate.Verify(db,t);ProposalIntakeMigrationCandidate.Verify(db,t);
    ProductionWorkspaceIdentityCandidate.VerifyConfiguredRoots(db,t,layout);
    using(var q=Q(db,t,"SELECT workspace_id FROM production_workspace_identity WHERE singleton=1"))Require(q.ExecuteScalar() is string id&&id==identity);
    if(originalMode!=null)Require(LocalPractice.VerifyFirmComplianceLayout(db,t)==originalMode);
    else Require(Number(db,t,"SELECT count(*) FROM sqlite_schema WHERE name='firm_compliance_policy'")==0);
    _=LocalPractice.ValidateWorkflowPreferenceBytes(identity,LocalPractice.WorkflowPreferenceDigests(db,t),records);
    Integrity(db,t);
    Exec(db,t,$"PRAGMA application_id={ProductionWorkspaceIdentityCandidate.ApplicationId}");t.Commit();
   }
   Integrity(db,null);Require(Number(db,null,"PRAGMA user_version")==53&&Number(db,null,"PRAGMA application_id")==ProductionWorkspaceIdentityCandidate.ApplicationId);
  }
  // No successful receipt until both closed files and original source are
  // checked again; interrupted preparation leaves evidence, not a live change.
  WorkspaceConfidentiality.ProtectOwnedStagingFile(staged);
  Require(WorkspaceConfidentiality.HasRestrictedFileAcl(staged)&&HashFile(rollback)==expectedSourceHash);
  var targetHash=HashFile(staged);
  _=LocalStoragePath.FilePath(source,mustExist:true,rejectSidecars:true);
  Require(input.Length==length&&Hash(input)==expectedSourceHash&&bindingStillCurrent()&&layout.VerifyBackupDestination()==backupRoot);
  Require(readPreferences().Select(x=>Convert.ToHexString(SHA256.HashData(x))).SequenceEqual(records.Select(x=>Convert.ToHexString(SHA256.HashData(x)))));
  var receipt=new Receipt("CRC-ClosedUpgradePreparation-v1",identity,initial,53,expectedSourceHash,targetHash,length,preferenceHash,records.Length,DateTimeOffset.UtcNow.ToString("O"));
  var receiptPath=Path.Combine(directory,"prepared.json");Write(receiptPath,JsonSerializer.SerializeToUtf8Bytes(receipt));
  return new(identity,initial,53,expectedSourceHash,targetHash,length,directory,rollback,staged,receiptPath,records.Length);
 }
 // Qualification only: prepare an exact rollback and detached target from a
 // closed schema-53 workspace. The detached copy is deliberately marked CRCR.
 // No promotion, activation, installation or active workspace modification.
 internal static Result PrepareSchema54Rehearsal(ProductionStorageBoundary layout,string identity,string expectedSourceHash,Func<IReadOnlyList<byte[]>> readPreferences,Func<bool> bindingStillCurrent)
 {
  Require(OperatingSystem.IsWindows()&&expectedSourceHash.Length==64&&expectedSourceHash.All(ch=>ch is >= '0' and <= '9' or >= 'a' and <= 'f'));
  ProductionWorkspaceIdentityCandidate.VerifyMarkerAndLayout(layout,identity);Require(bindingStillCurrent());
  var source=LocalStoragePath.FilePath(layout.DatabasePath,mustExist:true,rejectSidecars:true);
  var root=layout.VerifyBackupDestination();
  using var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read);
  var length=input.Length;Require(length is >=512 and <=4L*1024*1024*1024&&Hash(input)==expectedSourceHash);
  var records=readPreferences().ToArray();
  using(var db=Open(source,SqliteOpenMode.ReadOnly))
  using(var t=db.BeginTransaction(deferred:true))
  {
   ProductionWorkspaceIdentityCandidate.VerifyConnectionIdentity(db,t,identity,true);
   ProductionWorkspaceIdentityCandidate.VerifyConfiguredRoots(db,t,layout);
   Require(Number(db,t,"PRAGMA user_version")==53);
   _=LocalPractice.ValidateWorkflowPreferenceBytes(identity,LocalPractice.WorkflowPreferenceDigests(db,t),records);
   Integrity(db,t);
  }
  var directory=Path.Combine(root,"schema54-rehearsal-"+Guid.NewGuid().ToString("N"));
  Require(!File.Exists(directory)&&!Directory.Exists(directory));
  var rollback=Path.Combine(directory,"rollback.db");var staged=Path.Combine(directory,"stage.db");
  RecoveryStaging.ReviewDatabasePathLength(rollback);RecoveryStaging.ReviewDatabasePathLength(staged);
  WorkspaceConfidentiality.EnsureWorkspaceDirectory(directory);
  Require(WorkspaceConfidentiality.HasRestrictedDirectoryAcl(directory)&&!Directory.EnumerateFileSystemEntries(directory).Any());
  Copy(input,rollback,length,expectedSourceHash);
  var preferenceBytes=JsonSerializer.SerializeToUtf8Bytes(records);
  var preferenceHash=Convert.ToHexString(SHA256.HashData(preferenceBytes)).ToLowerInvariant();
  Write(Path.Combine(directory,"preferences.json"),preferenceBytes);
  using(var backup=new FileStream(rollback,FileMode.Open,FileAccess.Read,FileShare.Read))Copy(backup,staged,length,expectedSourceHash);
  using(var db=Open(staged,SqliteOpenMode.ReadWrite))
  {
   using(var t=db.BeginTransaction(deferred:false))
   {
    ProductionWorkspaceIdentityCandidate.VerifyConnectionIdentity(db,t,identity,true);
    ProductionWorkspaceIdentityCandidate.VerifyConfiguredRoots(db,t,layout);
    Require(Number(db,t,"PRAGMA user_version")==53);
    Exec(db,t,"PRAGMA application_id=0");t.Commit();
   }
   DirectExpenseMigrationCandidate.Apply(db);
   using(var t=db.BeginTransaction(deferred:false))
   {
    DirectExpenseMigrationCandidate.Verify(db,t);
    ProductionWorkspaceIdentityCandidate.VerifyConfiguredRoots(db,t,layout);
    using(var q=Q(db,t,"SELECT workspace_id FROM production_workspace_identity WHERE singleton=1"))Require(q.ExecuteScalar() is string id&&id==identity);
    _=LocalPractice.ValidateWorkflowPreferenceBytes(identity,LocalPractice.WorkflowPreferenceDigests(db,t),records);
    Require(Number(db,t,"SELECT count(*) FROM weekly_time_drafts")==0);
    Integrity(db,t);
    Exec(db,t,$"PRAGMA application_id={ProductionWorkspaceIdentityCandidate.RecoveryApplicationId}");t.Commit();
   }
   using(var t=db.BeginTransaction(deferred:true)){DirectExpenseMigrationCandidate.Verify(db,t,ProductionWorkspaceIdentityCandidate.RecoveryApplicationId);Integrity(db,t);}
  }
  WorkspaceConfidentiality.ProtectOwnedStagingFile(staged);
  Require(WorkspaceConfidentiality.HasRestrictedFileAcl(staged)&&HashFile(rollback)==expectedSourceHash);
  var targetHash=HashFile(staged);
  _=LocalStoragePath.FilePath(source,mustExist:true,rejectSidecars:true);
  Require(input.Length==length&&Hash(input)==expectedSourceHash&&bindingStillCurrent()&&layout.VerifyBackupDestination()==root);
  Require(JsonSerializer.SerializeToUtf8Bytes(readPreferences().ToArray()).SequenceEqual(preferenceBytes));
  var receipt=new Receipt("CRC-DetachedSchema54Rehearsal-v1",identity,53,54,expectedSourceHash,targetHash,length,preferenceHash,records.Length,DateTimeOffset.UtcNow.ToString("O"));
  var receiptPath=Path.Combine(directory,"prepared.json");Write(receiptPath,JsonSerializer.SerializeToUtf8Bytes(receipt));
  return new(identity,53,54,expectedSourceHash,targetHash,length,directory,rollback,staged,receiptPath,records.Length);
 }

 // A same-schema update does not migrate, replace or write the active DB.
 // The caller owns exclusive program/workspace leases and holds the source
 // read lease through registration and origin rebinding.
 internal sealed record SameSchema54Backup(string Directory,string Database,string Preferences,string Origin,string Receipt,string Hash,long Bytes);
 internal static SameSchema54Backup PrepareSameSchema54(ProductionStorageBoundary layout,string identity,FileStream input,
  InstalledReleaseAuthorization.Binding previous,InstalledReleaseAuthorization.Binding next,Func<IReadOnlyList<byte[]>> readPreferences)
 {
  Require(previous.Inventory!=next.Inventory);
  ProductionWorkspaceIdentityCandidate.VerifyMarkerAndLayout(layout,identity);
  FreshSchema54Workspace.Verify(layout.DataRoot,identity,previous);
  var live=LocalStoragePath.FilePath(layout.DatabasePath,mustExist:true,rejectSidecars:true);
  Require(input.Name==live&&WorkspaceConfidentiality.HasWorkspaceFileAcl(live));
  var root=layout.VerifyBackupDestination();
  var length=input.Length;Require(length is >=512 and <=4L*1024*1024*1024);
  var hash=Hash(input);var records=readPreferences().ToArray();
  void CheckDatabase(string path)
  {
   using var db=Open(path,SqliteOpenMode.ReadOnly);using var t=db.BeginTransaction(deferred:true);
   ProductionWorkspaceIdentityCandidate.VerifyConnectionIdentity(db,t,identity,allow54:true);
   ProductionWorkspaceIdentityCandidate.VerifyConfiguredRoots(db,t,layout);
   Require(Number(db,t,"PRAGMA user_version")==54);
   DirectExpenseMigrationCandidate.Verify(db,t,ProductionWorkspaceIdentityCandidate.ApplicationId);
   _=LocalPractice.ValidateWorkflowPreferenceBytes(identity,LocalPractice.WorkflowPreferenceDigests(db,t),records);
   Integrity(db,t);
  }
  CheckDatabase(live);
  var directory=Path.Combine(root,"schema54-update-"+Guid.NewGuid().ToString("N"));
  Require(!File.Exists(directory)&&!Directory.Exists(directory));
  var rollback=Path.Combine(directory,"rollback.db");RecoveryStaging.ReviewDatabasePathLength(rollback);
  WorkspaceConfidentiality.EnsureWorkspaceDirectory(directory);
  Require(WorkspaceConfidentiality.HasRestrictedDirectoryAcl(directory)&&!Directory.EnumerateFileSystemEntries(directory).Any());
  Copy(input,rollback,length,hash);
  CheckDatabase(rollback);
  var preferences=Path.Combine(directory,"preferences.json");var preferenceBytes=JsonSerializer.SerializeToUtf8Bytes(records);
  Write(preferences,preferenceBytes);
  var origin=Path.Combine(directory,"previous-origin.json");
  var originBytes=File.ReadAllBytes(LocalStoragePath.FilePath(Path.Combine(layout.DataRoot,FreshSchema54Workspace.FileName),mustExist:true,rejectSidecars:true));
  Write(origin,originBytes);
  FreshSchema54Workspace.Verify(layout.DataRoot,identity,previous);
  Require(Hash(input)==hash&&input.Length==length&&HashFile(rollback)==hash&&
   JsonSerializer.SerializeToUtf8Bytes(readPreferences().ToArray()).SequenceEqual(preferenceBytes)&&layout.VerifyBackupDestination()==root);
  var receipt=Path.Combine(directory,"prepared.json");
  Write(receipt,JsonSerializer.SerializeToUtf8Bytes(new{Format="CRC-SameSchema54UpdateBackup-v1",Workspace=identity,Previous=previous,Next=next,Schema=54,SourceSha256=hash,SourceBytes=length,PreferencesSha256=HashFile(preferences),OriginSha256=HashFile(origin)}));
  return new(directory,rollback,preferences,origin,receipt,hash,length);
 }

}
