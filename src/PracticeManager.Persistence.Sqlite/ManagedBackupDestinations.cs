using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed record BackupDestinationSettings(int Revision,string Root);
public sealed partial class LocalPractice
{
 const string BackupRootPrefix="ManagedBackupRoot:";
 IReadOnlyList<string> BackupRootHistory(SqliteConnection c,SqliteTransaction t)
 {
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException("Configured workspace required.");
  var roots=new List<string>{layout.BackupRoot};
  using var q=Command(c,t,"SELECT action FROM audit_events WHERE entity='Firm' AND entity_id=1 AND action LIKE 'ManagedBackupRoot:%' ORDER BY id");
  using var rows=q.ExecuteReader();
  while(rows.Read())
  {
   var root=rows.GetString(0)[BackupRootPrefix.Length..];
   if(roots.Count>=1000||string.IsNullOrWhiteSpace(root)||roots.Any(x=>ProjectFolderPolicy.Overlaps(x,root)))throw new ArgumentException("Backup destination history requires review.");
   roots.Add(root);
  }
  return roots.AsReadOnly();
 }
 public BackupDestinationSettings ReadBackupDestinationSettings()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);Require(c,t,"Administration.RecoveryCopy");
  var roots=BackupRootHistory(c,t);return new(roots.Count-1,roots[^1]);
 }
 public BackupDestinationSettings ChangeManagedBackupDestination(int expectedRevision,string proposed,bool confirmed)
 {
  if(!confirmed)throw new ArgumentException("Confirm new backup destination.");
  using var lease=AcquireManagedBackupOperation();
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);Require(c,t,"Administration.RecoveryCopy");
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException();
  var roots=BackupRootHistory(c,t);
  if(expectedRevision!=roots.Count-1||roots.Count>=1000)throw new ArgumentException("Backup destination changed. Reload settings.");
  var root=ProductionStorageBoundary.ReviewProposedProjectDirectory(Path.GetDirectoryName(layout.DataRoot)!,proposed,layout.BackupRoot).ProjectRoot;
  RequireAcceptanceStorageRoot(root);
  if(roots.Concat(EngineeringRootHistory(c,t)).Concat(AdministrativeRootHistory(c,t)).Any(x=>ProjectFolderPolicy.Overlaps(x,root)))throw new ArgumentException("Select a separate dedicated backup folder, outside current and historical storage roots.");
  if(!Directory.Exists(root))WorkspaceConfidentiality.EnsureWorkspaceDirectory(root);
  if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(root)||Directory.EnumerateFileSystemEntries(root).Any())throw new ArgumentException("Choose an empty protected backup folder. Existing contents and permissions are not changed.");
  VerifyApprovedBackupRoot(root);
  Audit(c,t,actor,BackupRootPrefix+root,"Firm",1);t.Commit();return new(expectedRevision+1,root);
 }
 string VerifyApprovedBackupRoot(string root)
 {
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException();
  var reviewed=ProductionStorageBoundary.Review(Path.GetDirectoryName(layout.DataRoot)!,layout.ProjectRoot,root);
  if(reviewed.DataRoot!=layout.DataRoot||reviewed.BackupRoot!=root||!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(root))throw new ArgumentException("Backup location unavailable or requires permissions review.");
  return root;
 }
 string CurrentManagedBackupRoot()=>VerifyApprovedBackupRoot(ReadBackupDestinationSettings().Root);
 string ReceiptBackupRoot(ManagedBackupReceipt receipt)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);Require(c,t,"Administration.RecoveryCopy");
  var roots=BackupRootHistory(c,t);var root=receipt.DestinationRoot??roots[0];
  if(!roots.Contains(root,StringComparer.Ordinal))throw new ArgumentException("Backup receipt destination is not approved.");
  return root;
 }
 void VerifyHistoricalRecoverySource(string source)
 {
  if(productionFixtureLayout==null)return;
  using var c=Open();using var t=c.BeginTransaction(deferred:true);Require(c,t,"Administration.RecoveryCopy");
  var root=Path.GetDirectoryName(source)!;
  if(!BackupRootHistory(c,t).Contains(root,StringComparer.Ordinal))throw new ArgumentException("Choose a recovery source from an approved backup location.");
  VerifyApprovedBackupRoot(root);
 }
}
