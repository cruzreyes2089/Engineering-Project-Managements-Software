using System.Text;
using PracticeManager.Core;

namespace PracticeManager.Persistence;

// Fixed-profile first-run lifecycle for the future installed application.
// Internal only: current callers are disposable tests. A production caller
// must first establish exact release approval and retain its installed launch
// lease. This class does not authorize execution or change fixture-only holds.
internal static class ProductionWorkspaceStartupCandidate
{
 const string ControlName="CRC Practice Manager WORKSPACE";
 const string LockName="workspace.lock";
 const string BindingName="workspace-identity.txt";
 const string Prefix="CRC-WORKSPACE-STARTUP-V1:";
 internal sealed record Opened(string Identity,LocalPractice Service);
 static void Require(bool condition)
 {if(!condition)throw new ArgumentException("Workspace setup or recovery requires review. Existing records were not replaced.");}
 static bool Exists(string path)
 {
  try{_=File.GetAttributes(path);return true;}
  catch(FileNotFoundException){return false;}
  catch(DirectoryNotFoundException){return false;}
 }
 static string Control(string profile)=>Path.Combine(profile,ControlName);
 static void ReviewControl(string directory,bool bound)
 {
  Require(WorkspaceConfidentiality.HasRestrictedDirectoryAcl(LocalStoragePath.DirectoryPath(directory)));
  var names=Directory.EnumerateFileSystemEntries(directory).Take(3).Select(Path.GetFileName).ToArray();
  var expected=bound?new[]{LockName,BindingName}:new[]{LockName};
  Require(names.Length==expected.Length&&names.ToHashSet(StringComparer.Ordinal).SetEquals(expected));
 }
 static FileStream Acquire(string directory,bool create)
 {
  Require(WorkspaceConfidentiality.HasRestrictedDirectoryAcl(LocalStoragePath.DirectoryPath(directory)));
  var path=LocalStoragePath.FilePath(Path.Combine(directory,LockName),mustExist:!create,mustBeNew:create,rejectSidecars:true);
  var lease=new FileStream(path,create?FileMode.CreateNew:FileMode.Open,FileAccess.ReadWrite,FileShare.None);
  try
  {
   Require(lease.Length==0&&WorkspaceConfidentiality.HasRestrictedWorkspaceFileHandleAcl(lease));
   if(create)lease.Flush(true);
   ReviewControl(directory,!create);
   return lease;
  }
  catch{lease.Dispose();throw;}
 }
 static string ReadBinding(string directory)
 {
  var path=LocalStoragePath.FilePath(Path.Combine(directory,BindingName),mustExist:true,rejectSidecars:true);
  Require(WorkspaceConfidentiality.HasWorkspaceFileAcl(path));
  using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
  Require(input.Length==Prefix.Length+32);
  var bytes=new byte[(int)input.Length];input.ReadExactly(bytes);
  var text=Encoding.ASCII.GetString(bytes);
  Require(text.StartsWith(Prefix,StringComparison.Ordinal));
  var id=text[Prefix.Length..];
  Require(Guid.TryParseExact(id,"N",out var parsed)&&parsed!=Guid.Empty&&parsed.ToString("N")==id);
  return id;
 }
 // The UI must ask for the two storage roots explicitly. Existing protected
 // directories are required, never silently relocated or repaired.
 internal static Opened CreateNew(string localAppData,string projectRoot,string backupRoot,InstalledReleaseAuthorization.Binding? freshRelease=null)
 {
  if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Windows workspace setup required.");
  var profile=LocalStoragePath.DirectoryPath(localAppData);
  var control=Control(profile);
  var layout=ProductionStorageBoundary.Review(profile,projectRoot,backupRoot);
  Require(!Exists(control)&&!Exists(layout.DataRoot));
  Require(WorkspaceConfidentiality.HasRestrictedDirectoryAcl(layout.ProjectRoot)&&
          WorkspaceConfidentiality.HasRestrictedDirectoryAcl(layout.BackupRoot));
  // Do not adopt existing project or recovery contents during a new setup.
  Require(!Directory.EnumerateFileSystemEntries(layout.ProjectRoot).Any()&&
          !Directory.EnumerateFileSystemEntries(layout.BackupRoot).Any());
  WorkspaceConfidentiality.EnsureWorkspaceDirectory(control);
  using var lease=Acquire(control,true);
  Require(!Exists(layout.DataRoot));
  var id=ProductionWorkspaceIdentityCandidate.InitializeNewFixture(layout,fresh54:freshRelease!=null);
  if(freshRelease!=null)FreshSchema54Workspace.Write(layout,id,freshRelease);
  var binding=LocalStoragePath.FilePath(Path.Combine(control,BindingName),mustExist:false,mustBeNew:true,rejectSidecars:true);
  using(var output=new FileStream(binding,FileMode.CreateNew,FileAccess.Write,FileShare.None))
  {output.Write(Encoding.ASCII.GetBytes(Prefix+id));output.Flush(true);}
  // The binding is last. A partial setup is not a new workspace on restart.
  return freshRelease==null?OpenUnderLease(profile,control):OpenAuthorizedUnderLease(profile,control,freshRelease);
 }
 internal static Opened Reopen(string localAppData,Action<ProductionStorageBoundary>? reviewLayout=null)
 {
  if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Windows workspace setup required.");
  var profile=LocalStoragePath.DirectoryPath(localAppData);
  var control=Control(profile);
  using var lease=Acquire(control,false);
  return OpenUnderLease(profile,control,reviewLayout);
 }
 // Closed-workspace upgrade preparation. The installed program lease prevents
 // concurrent ordinary desktop sessions. No release authorization is granted
 // by this internal preparation, and the original database is not replaced.
 internal static InstalledWorkspaceUpgradePreparation.Result PrepareClosedUpgrade(string localAppData,string expectedSourceHash)
 {
  var profile=LocalStoragePath.DirectoryPath(localAppData);
  var program=InstalledProgramBoundary.ReviewInitialized(profile);
  using var programLease=program.AcquireExistingLease();
  var control=Control(profile);
  using var workspaceLease=Acquire(control,false);
  var opened=OpenUnderLease(profile,control);
  var layout=ProductionWorkspaceIdentityCandidate.ReadStoredLayout(profile,opened.Identity);
  var result=InstalledWorkspaceUpgradePreparation.Prepare(layout,opened.Identity,expectedSourceHash,opened.Service.ReadWorkflowPreferenceBytes,()=>ReadBinding(control)==opened.Identity);
  ReviewControl(control,true);
  return result;
 }
 // Internal closed-copy rehearsal, not a live upgrade or release gate.
 internal static InstalledWorkspaceUpgradePreparation.Result PrepareClosedSchema54Rehearsal(string localAppData,string expectedSourceHash)
 {
  var profile=LocalStoragePath.DirectoryPath(localAppData);
  var program=InstalledProgramBoundary.ReviewInitialized(profile);
  using var programLease=program.AcquireExistingLease();
  var control=Control(profile);using var workspaceLease=Acquire(control,false);
  ReviewControl(control,true);var id=ReadBinding(control);
  var layout=ProductionWorkspaceIdentityCandidate.ReadStoredLayout(profile,id,true);
  var service=LocalPractice.OpenQualifiedUpgradeFixture(layout,id);
  var result=InstalledWorkspaceUpgradePreparation.PrepareSchema54Rehearsal(layout,id,expectedSourceHash,service.ReadWorkflowPreferenceBytes,()=>ReadBinding(control)==id);
  ReviewControl(control,true);return result;
 }
 // Called by the authorized installer while the core registration routine
 // already holds the program lease. Retain the workspace lease until commit.
 internal static IDisposable AcquireSchema53Upgrade(string localAppData,InstallerReleaseEvidence.Evidence release,int sourceSchema,string pin)
 {
  var profile=LocalStoragePath.DirectoryPath(localAppData);
  var control=Control(profile);var lease=Acquire(control,false);
  try
  {
   var opened=OpenUnderLease(profile,control);
   var layout=ProductionWorkspaceIdentityCandidate.ReadStoredLayout(profile,opened.Identity);
   var proof=InstallerSchema53Approval.ReadApproval(layout.VerifyBackupDestination());
   var approval=InstallerSchema53Approval.VerifyForRelease(proof,pin,release,opened.Identity,sourceSchema,DateTimeOffset.UtcNow);
   _=LocalStoragePath.FilePath(Path.Combine(layout.DataRoot,InstallerSchema53Approval.ActivationName),mustExist:false,mustBeNew:true,rejectSidecars:true);
   var prepared=InstalledWorkspaceUpgradePreparation.Prepare(layout,opened.Identity,approval.SourceSha256,opened.Service.ReadWorkflowPreferenceBytes,()=>ReadBinding(control)==opened.Identity);
   Require(prepared.SourceSchema==approval.SourceSchema&&prepared.SourceBytes==approval.SourceBytes&&prepared.SourceHash==approval.SourceSha256);
   return new Schema53Commit(lease,control,layout,opened,prepared,proof,pin,release,sourceSchema);
  }
  catch{lease.Dispose();throw;}
 }
 sealed class Schema53Commit(FileStream lease,string control,ProductionStorageBoundary layout,Opened opened,InstalledWorkspaceUpgradePreparation.Result prepared,InstallerSchema53Approval.Evidence proof,string pin,InstallerReleaseEvidence.Evidence release,int sourceSchema):IInstallerWorkspaceCommit
 {
  bool disposed,committed;
  public void PromoteAndVerify()
  {
   ObjectDisposedException.ThrowIf(disposed,this);Require(!committed&&ReadBinding(control)==opened.Identity);
   ReviewControl(control,true);
   var approval=InstallerSchema53Approval.VerifyForRelease(proof,pin,release,opened.Identity,sourceSchema,DateTimeOffset.UtcNow);
   Require(approval.SourceSha256==prepared.SourceHash&&approval.SourceBytes==prepared.SourceBytes);
   var pending=Path.Combine(control,"upgrade-pending.json");
   InstalledWorkspaceUpgradePreparation.PromotePreparedFixture(layout,opened.Identity,prepared,opened.Service.ReadWorkflowPreferenceBytes,pending);
   InstallerSchema53Approval.WriteActivation(layout,proof,prepared);
   Require(ReadBinding(control)==opened.Identity);
   File.Delete(pending);ReviewControl(control,true);committed=true;
  }
  public void Dispose(){if(disposed)return;disposed=true;lease.Dispose();}
 }

 // Called only under the existing registration transaction's program lease.
 // No migration or database replacement is permitted on this route.
 internal static IDisposable AcquireSameSchema54Update(InstallerReleaseEvidence.Evidence release,string localAppData,InstalledReleaseAuthorization.Binding next)
 {
  Require(release.SameSchema54&&release.Plan.Action==InstallerCoordinatorCandidate.Operation.Upgrade&&
   release.Plan.Version==next.Inventory&&release.Commit==next.Commit&&release.Plan.UninstallerSha256==next.UninstallerSha256);
  var profile=LocalStoragePath.DirectoryPath(localAppData);
  var boundary=InstalledProgramBoundary.ReviewInitialized(profile);
  var previous=InstalledReleaseAuthorization.ReadInstalledBinding(boundary,release.Plan.PreviousVersion!);
  var control=Control(profile);var lease=Acquire(control,false);
  FileStream? input=null;
  try
  {
   var opened=OpenAuthorizedUnderLease(profile,control,previous);
   Require(opened.Service.IsReleaseBoundSchema54);
   var layout=ProductionWorkspaceIdentityCandidate.ReadStoredLayout(profile,opened.Identity,allow54:true);
   var live=LocalStoragePath.FilePath(layout.DatabasePath,mustExist:true,rejectSidecars:true);
   input=new FileStream(live,FileMode.Open,FileAccess.Read,FileShare.Read);
   var backup=InstalledWorkspaceUpgradePreparation.PrepareSameSchema54(layout,opened.Identity,input,previous,next,opened.Service.ReadWorkflowPreferenceBytes);
   Require(ReadBinding(control)==opened.Identity);
   return new SameSchema54Commit(lease,input,control,layout,opened,previous,next,backup,release);
  }
  catch{input?.Dispose();lease.Dispose();throw;}
 }
 sealed class SameSchema54Commit(FileStream lease,FileStream input,string control,ProductionStorageBoundary layout,Opened opened,
  InstalledReleaseAuthorization.Binding previous,InstalledReleaseAuthorization.Binding next,
  InstalledWorkspaceUpgradePreparation.SameSchema54Backup backup,InstallerReleaseEvidence.Evidence release):IInstallerWorkspaceCommit
 {
  bool disposed,committed;
  string LiveHash(){input.Position=0;return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input)).ToLowerInvariant();}
  public void PromoteAndVerify()
  {
   ObjectDisposedException.ThrowIf(disposed,this);
   Require(!committed&&ReadBinding(control)==opened.Identity&&DateTimeOffset.UtcNow.ToUnixTimeSeconds()<release.ExpiresUnix);
   ReviewControl(control,true);
   Require(input.Length==backup.Bytes&&LiveHash()==backup.Hash&&WorkspaceConfidentiality.HasRestrictedDirectoryAcl(backup.Directory)&&
    WorkspaceConfidentiality.HasRestrictedFileAcl(backup.Database)&&WorkspaceConfidentiality.HasRestrictedFileAcl(backup.Preferences)&&WorkspaceConfidentiality.HasRestrictedFileAcl(backup.Receipt));
   RecoveryStaging.VerifyIdentity(backup.Database,backup.Bytes,backup.Hash);
   Require(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(opened.Service.ReadWorkflowPreferenceBytes().ToArray()).SequenceEqual(File.ReadAllBytes(backup.Preferences)));
   ProductionWorkspaceIdentityCandidate.VerifyMarkerAndLayout(layout,opened.Identity);
   FreshSchema54Workspace.RebindForSameSchemaUpdate(layout,opened.Identity,previous,next,backup.Origin);
   Require(input.Length==backup.Bytes&&LiveHash()==backup.Hash&&ReadBinding(control)==opened.Identity);
   FreshSchema54Workspace.Verify(layout.DataRoot,opened.Identity,next);
   ReviewControl(control,true);committed=true;
  }
  public void Dispose(){if(disposed)return;disposed=true;input.Dispose();lease.Dispose();}
 }
 internal static Opened ReopenAuthorizedInstalled(string localAppData,InstalledReleaseAuthorization.Binding launch)
 {
  var profile=LocalStoragePath.DirectoryPath(localAppData);
  var control=Control(profile);using var lease=Acquire(control,false);
  return OpenAuthorizedUnderLease(profile,control,launch);
 }
 static Opened OpenAuthorizedUnderLease(string profile,string control,InstalledReleaseAuthorization.Binding launch)
 {
  ReviewControl(control,true);
  var data=ProductionStorageBoundary.ReviewExistingDataDirectory(profile);
  var fresh=Exists(Path.Combine(data,FreshSchema53Workspace.FileName));
  var fresh54=Exists(Path.Combine(data,FreshSchema54Workspace.FileName));
  var upgraded=Exists(Path.Combine(data,InstallerSchema53Approval.ActivationName));
  Require((fresh?1:0)+(fresh54?1:0)+(upgraded?1:0)<=1);
  if(!fresh&&!fresh54&&!upgraded)return OpenUnderLease(profile,control);
  var id=ReadBinding(control);
  if(fresh54)FreshSchema54Workspace.Verify(data,id,launch);
  else if(fresh)FreshSchema53Workspace.Verify(data,id,launch);
  else InstallerSchema53Approval.VerifyActivation(data,id,InstallerUpgradeWorkspaceReview.RecoveryKeyPin,launch);
  var layout=ProductionWorkspaceIdentityCandidate.ReadStoredLayout(profile,id,allow53:!fresh54,allow54:fresh54);
  // A fresh authorized installed workspace uses the exact configured54 ledger.
  // No acceptance session is opened, and no existing schema53 is upgraded here.
  var service=fresh54?LocalPractice.OpenReleaseBoundSchema54(layout,id,launch):LocalPractice.OpenQualifiedUpgradeFixture(layout,id);
  Require(ReadBinding(control)==id);ReviewControl(control,true);
  return new(id,service);
 }
 // Internal fixture only; ordinary installed startup still rejects schema 53.
 internal static void PromoteClosedUpgradeFixture(string localAppData,InstalledWorkspaceUpgradePreparation.Result prepared)
 {
  var profile=LocalStoragePath.DirectoryPath(localAppData);
  var program=InstalledProgramBoundary.ReviewInitialized(profile);
  using var programLease=program.AcquireExistingLease();
  var control=Control(profile);
  using var workspaceLease=Acquire(control,false);
  var opened=OpenUnderLease(profile,control);
  var layout=ProductionWorkspaceIdentityCandidate.ReadStoredLayout(profile,opened.Identity);
  var pending=Path.Combine(control,"upgrade-pending.json");
  InstalledWorkspaceUpgradePreparation.PromotePreparedFixture(layout,opened.Identity,prepared,opened.Service.ReadWorkflowPreferenceBytes,pending);
  Require(ReadBinding(control)==opened.Identity);
  // No deletion of either rollback copy, staged evidence or preferences.
  File.Delete(pending);
  ReviewControl(control,true);
 }
 static Opened OpenUnderLease(string profile,string control,Action<ProductionStorageBoundary>? reviewLayout=null)
 {
  ReviewControl(control,true);
  var id=ReadBinding(control);
  var layout=ProductionWorkspaceIdentityCandidate.ReadStoredLayout(profile,id);
  reviewLayout?.Invoke(layout);
  Require(WorkspaceConfidentiality.HasRestrictedDirectoryAcl(layout.ProjectRoot));
  // Existing backup may be offline; no substitute destination is created.
  var service=LocalPractice.OpenProductionFixture(layout,id);
  Require(ReadBinding(control)==id);
  ReviewControl(control,true);
  return new(id,service);
 }
}
