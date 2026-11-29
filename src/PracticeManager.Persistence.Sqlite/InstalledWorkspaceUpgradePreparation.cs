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
 static void Require(bool ok){if(!ok)throw new ArgumentException("Closed workspace upgrade preparation requires review. Active data has not been replaced.");}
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
}
