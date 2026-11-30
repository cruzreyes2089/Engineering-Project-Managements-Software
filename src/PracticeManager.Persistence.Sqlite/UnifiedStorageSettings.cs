using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;
public sealed record StorageSettingsSnapshot(ConfiguredFolderPreferences Folders,BackupDestinationSettings Backup);
public sealed partial class LocalPractice
{
 public StorageSettingsSnapshot SaveUnifiedStorageSettings(int folderRevision,int backupRevision,string engineering,string administration,string backup,bool autoEngineering,bool autoAdministration,bool byYear,bool confirmed)
 {
  if(!confirmed)throw new ArgumentException("Confirm storage settings.");
  using var lease=AcquireManagedBackupOperation();using var c=Open();using var t=c.BeginTransaction(deferred:false);
  var actor=RequireAdministration(c,t);Require(c,t,"Administration.RecoveryCopy");
  return SaveUnifiedStorageSettingsCore(c,t,actor,folderRevision,backupRevision,engineering,administration,backup,autoEngineering,autoAdministration,byYear);
 }
 // Shared by authenticated company settings and the single uninitialized-company bootstrap transaction.
 private StorageSettingsSnapshot SaveUnifiedStorageSettingsCore(SqliteConnection c,SqliteTransaction t,long actor,int folderRevision,int backupRevision,string engineering,string administration,string backup,bool autoEngineering,bool autoAdministration,bool byYear)
 {
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException("Configured workspace required.");
  var prior=LoadFolderPreferences(c,t);var er=EngineeringRootHistory(c,t);var ar=AdministrativeRootHistory(c,t);var br=BackupRootHistory(c,t);
  if(prior.Revision!=folderRevision||prior.Revision>=MaxWorkflowPreferenceRevisions||br.Count-1!=backupRevision||br.Count>=1000)throw new ArgumentException("Storage settings changed. Reopen settings.");
  var current=CurrentEngineeringRoot(c,t,prior);
  if(prior.AdministrativeRoot!=null&&(ar.Count==0||ar[^1]!=prior.AdministrativeRoot))throw new ArgumentException("Administrative history requires review.");
  string Normalize(string value)=>LocalStoragePath.Normalize(value.Trim());
  engineering=Normalize(engineering);administration=Normalize(administration);backup=Normalize(backup);
  if(ProjectFolderPolicy.Overlaps(engineering,administration)||ProjectFolderPolicy.Overlaps(engineering,backup)||ProjectFolderPolicy.Overlaps(administration,backup))throw new ArgumentException("Project files, administrative documents and backups must use separate locations.");
  var ec=!string.Equals(current,engineering,StringComparison.OrdinalIgnoreCase);var ac=!string.Equals(prior.AdministrativeRoot,administration,StringComparison.OrdinalIgnoreCase);var bc=!string.Equals(br[^1],backup,StringComparison.OrdinalIgnoreCase);
  if(ec)engineering=ReviewEngineeringRootChange(c,t,engineering);
  else engineering=current;
  string Preflight(string value,IEnumerable<string> excluded,string label)
  {
   var root=ProductionStorageBoundary.ReviewProposedProjectDirectory(Path.GetDirectoryName(layout.DataRoot)!,value,layout.BackupRoot).ProjectRoot;RequireAcceptanceStorageRoot(root);
   if(excluded.Any(r=>ProjectFolderPolicy.Overlaps(r,root)))throw new ArgumentException(label+" overlaps current or historical storage.");
   if(Directory.Exists(root)&&(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(root)||Directory.EnumerateFileSystemEntries(root).Any()))throw new ArgumentException(label+" must be an empty protected folder.");
   return root;
  }
  if(ac)administration=Preflight(administration,ar.Concat(er).Concat(br),"Administrative location");
  else administration=AdministrativeFolderPolicy.ReviewRoot(layout,prior.AdministrativeRoot!);
  if(bc)backup=Preflight(backup,br.Concat(er).Concat(ar),"Backup location");else backup=br[^1];
  // All path checks precede creation. Newly created empty directories may remain if later I/O fails; no existing files are moved or deleted.
  if(ec)engineering=ReviewEngineeringRootChange(c,t,engineering,true);
  if(ac){if(!Directory.Exists(administration))WorkspaceConfidentiality.EnsureWorkspaceDirectory(administration);administration=AdministrativeFolderPolicy.ReviewRoot(layout,administration);if(Directory.EnumerateFileSystemEntries(administration).Any())throw new ArgumentException("Administrative directory is not empty.");}
  if(bc){if(!Directory.Exists(backup))WorkspaceConfidentiality.EnsureWorkspaceDirectory(backup);if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(backup)||Directory.EnumerateFileSystemEntries(backup).Any())throw new ArgumentException("Backup directory is not empty and protected.");VerifyApprovedBackupRoot(backup);}
  if(ec)
  {
   if(IsUnusedInitialEngineeringCorrection(c,t,er,engineering))Audit(c,t,actor,InitialEngineeringCorrectionPrefix+engineering,"Firm",1);
   var ids=new List<long>();using(var q=Command(c,t,"SELECT id FROM projects p WHERE NOT EXISTS(SELECT 1 FROM audit_events a WHERE a.entity='Project' AND a.entity_id=p.id AND a.action LIKE 'EngineeringFolderRoot:%') ORDER BY id LIMIT 100001"))using(var rows=q.ExecuteReader())while(rows.Read()){if(ids.Count>=100000)throw new ArgumentException("Project location history exceeds review limit.");ids.Add(rows.GetInt64(0));}
   foreach(var id in ids)Audit(c,t,actor,EngineeringBindingPrefix+current,"Project",id);
   Audit(c,t,actor,EngineeringRootPrefix+engineering,"Firm",1);
  }
  if(ac)Audit(c,t,actor,AdminRootPrefix+administration,"Firm",1);
  if(bc)Audit(c,t,actor,BackupRootPrefix+backup,"Firm",1);
  var next=PublishWorkflowPreferences(c,t,actor,prior with{Revision=prior.Revision+1,EngineeringRoot=ec?engineering:prior.EngineeringRoot,AdministrativeRoot=administration,Automatic=autoEngineering,AutomaticAdministrativeFolders=autoAdministration,OrganizeByYear=byYear});
  return new(next,new(backupRevision+(bc?1:0),backup));
 }
}
