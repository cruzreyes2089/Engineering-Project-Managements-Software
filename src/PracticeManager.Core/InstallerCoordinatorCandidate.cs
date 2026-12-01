using Microsoft.Win32;
using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace PracticeManager.Core;

// Central entry contract for a future approved installer package. Only exact
// operations; no caller-supplied destination, registry or shortcut paths.
// A local digest/receipt is not independent release authorization.
public static class InstallerCoordinatorCandidate
{
 internal enum Operation { Fresh, Upgrade, Remove }
 internal sealed record ReviewedPlan(Operation Action,string Version,string? PreviousVersion,string UninstallerSha256);
 internal static Operation Parse(IReadOnlyList<string> args)
 {
  if(args.Count!=1)throw new ArgumentException("Choose one exact installer operation.");
  return args[0] switch
  {
   "--install"=>Operation.Fresh,
   "--upgrade"=>Operation.Upgrade,
   "--uninstall"=>Operation.Remove,
   _=>throw new ArgumentException("Unsupported installer operation.")
  };
 }
 // Production fresh-install integration. The same process that owns the
 // sealed extraction must call this after independently qualifying the
 // parent/child handoff. A detached release and launch record must match.
 // The public entrypoint below remains held pending that dispatch wiring.
 [SupportedOSPlatform("windows")]
 internal static void InstallAuthorizedFresh(InstallerExtractionReservation reservation,
  byte[] releaseDocument,byte[] releaseSignature,byte[] projectSpki,
  byte[] launchDocument,byte[] launchSignature,string packagePath,bool reinstall=false,
  Operation operation=Operation.Fresh,InstallerIntegrationReview.RecoveryInput? migration=null,
  Func<InstallerReleaseEvidence.Evidence,string,IDisposable?>? reviewWorkspace=null,
  Func<InstallerReleaseEvidence.Evidence,string,int,IDisposable?>? reviewSchema53=null,
  Func<InstallerReleaseEvidence.Evidence,string,InstalledReleaseAuthorization.Binding,IDisposable>? reviewSameSchema54=null)
 {
  if(!InstalledReleaseAuthorization.TrustProvisioned)
   throw new ArgumentException("Production release trust not provisioned.");
  var coordinator=LocalStoragePath.FilePath(Environment.ProcessPath??throw new InvalidOperationException(),mustExist:true,rejectSidecars:true);
  if(!string.Equals(Path.GetFileName(coordinator),"CRC.InstallerCoordinator.exe",StringComparison.OrdinalIgnoreCase))
   throw new ArgumentException("Executing coordinator identity requires review.");
  var raw=ReadBoundedInventory(Path.Combine(reservation.Envelope,"inventory.json"));
  var inventory=Convert.ToHexString(SHA256.HashData(raw)).ToLowerInvariant();
  var launch=new InstalledReleaseAuthorization.LaunchRecord(launchDocument,launchSignature,projectSpki,inventory);
  var pin=InstalledReleaseAuthorization.TrustedProjectKeySha256;
  var now=DateTimeOffset.UtcNow;
  var release=InstallerReleaseEvidence.VerifyPublicArtifacts(releaseDocument,releaseSignature,projectSpki,pin,
    operation,packagePath,coordinator,launch.Reviewed.Commit,now);
  launch.Match(release);
  _=InstallerIntegrationReview.ReviewPublic(reservation,operation,releaseDocument,releaseSignature,projectSpki,pin,
    packagePath,coordinator,launch.Reviewed.Commit,now,migration);
  // Retain executable read leases throughout the installation mutation.
  var helper=Path.Combine(reservation.Envelope,"CRC.Uninstall.exe");
  var source=Path.Combine(reservation.Envelope,"payload");
  using var packageLease=new InstallerExecutableAuthenticity.ArtifactLease(packagePath,release.Release.PackageSha256);
  using var selfLease=new InstallerExecutableAuthenticity.ArtifactLease(coordinator,release.Release.CoordinatorSha256);
  using var helperLease=new InstallerExecutableAuthenticity.ArtifactLease(helper,release.Release.Plan.UninstallerSha256);
  using var desktopLease=new InstallerExecutableAuthenticity.ArtifactLease(Path.Combine(source,"CRC.PracticeManager.exe"),release.DesktopSha256);
  packageLease.ReviewAuthorizedPublisher(release.PackagePublisherSha256);
  selfLease.ReviewAuthorizedPublisher(release.CoordinatorPublisherSha256);
  helperLease.ReviewAuthorizedPublisher(release.UninstallerPublisherSha256);
  desktopLease.ReviewAuthorizedPublisher(release.DesktopPublisherSha256);
  _=reservation.ReviewForHandoff(release.Release,DateTimeOffset.UtcNow);
  var profile=LocalStoragePath.DirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
  var shortcuts=LocalStoragePath.DirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.Programs));
  // Only an exact, authenticated reinstall may retain existing workspace
  // state. No database is opened or modified by either installer route.
  if(!reinstall&&operation==Operation.Fresh)foreach(var name in new[]{"CRC Practice Manager DATA","CRC Practice Manager WORKSPACE"})
  {
   try{_=File.GetAttributes(Path.Combine(profile,name));throw new ArgumentException("Existing workspace requires the reviewed recovery or upgrade route.");}
   catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
  }
  using var hive=RegistryKey.OpenBaseKey(RegistryHive.CurrentUser,RegistryView.Registry64);
  using var parent=hive.OpenSubKey(WindowsRegistrationCandidate.UninstallParent,true)
   ??throw new InvalidOperationException("Windows registration parent unavailable.");
  if(operation==Operation.Upgrade)
  {
   if(release.Release.SameSchema54)
   {
    if(reinstall||migration!=null||reviewSameSchema54==null)throw new ArgumentException("Same-schema update requires an active installed workspace and verified recovery.");
   }
   else if(migration==null||(migration.Binding.TargetSchema==53?reviewSchema53==null:reviewWorkspace==null))throw new ArgumentException("Reviewed upgrade and recovery required.");
   var boundary=InstalledProgramBoundary.ReviewInitialized(profile);
   IDisposable? ReviewRecovery()
   {
    if(release.Release.SameSchema54)return reviewSameSchema54!(release.Release,profile,launch.Reviewed);
    _=InstallerRecoveryBindingCandidate.Review(release.Release,migration!.Binding,migration.Source,migration.Rehearsal,DateTimeOffset.UtcNow);
    if(migration.Binding.TargetSchema==53)return reviewSchema53!(release.Release,profile,migration.Binding.SourceSchema);
    return reviewWorkspace!(release.Release,profile);
   }
   if(reinstall)InstalledVersionSelectionCandidate.ReinstallAuthorizedUpgrade(boundary,release.Release.Plan.PreviousVersion!,inventory,
    source,raw,parent,shortcuts,helper,launch,ReviewRecovery);
   else InstalledVersionSelectionCandidate.UpgradeAuthorizedRegistered(boundary,release.Release.Plan.PreviousVersion!,inventory,
    source,raw,parent,shortcuts,helper,launch,ReviewRecovery);
  }
  else if(reinstall)
  {
   var boundary=InstalledProgramBoundary.ReviewInitialized(profile);
   InstalledVersionSelectionCandidate.ReinstallRemovedRegistered(boundary,inventory,source,raw,
    release.Release.Plan.UninstallerSha256,parent,shortcuts,launch);
  }
  else _=InstalledVersionSelectionCandidate.InstallFreshRegistered(profile,inventory,source,raw,helper,
    release.Release.Plan.UninstallerSha256,parent,shortcuts,launch);
 }
 // The release coordinator is the entrypoint, with the separately signed
 // NSIS extraction package and detached authorization in its protected
 // distribution folder. No caller-defined paths, override or fallback.
 internal const string FreshStagingName="CRC Practice Manager INSTALL STAGING";
 internal const string HistoryName="CRC Practice Manager INSTALL HISTORY";
 static bool Exists(string path)
 {
  try{_=File.GetAttributes(path);return true;}
  catch(FileNotFoundException){return false;}catch(DirectoryNotFoundException){return false;}
 }
 [SupportedOSPlatform("windows")]
 static void DispatchInstall(Operation operation,Func<InstallerReleaseEvidence.Evidence,string,IDisposable?>? reviewWorkspace,Func<InstallerReleaseEvidence.Evidence,string,int,IDisposable?>? reviewSchema53,Func<InstallerReleaseEvidence.Evidence,string,InstalledReleaseAuthorization.Binding,IDisposable>? reviewSameSchema54)
 {
  var self=LocalStoragePath.FilePath(Environment.ProcessPath??throw new InvalidOperationException(),mustExist:true,rejectSidecars:true);
  if(Path.GetFileName(self)!="CRC.InstallerCoordinator.exe")throw new ArgumentException("Coordinator identity requires review.");
  var source=Path.GetDirectoryName(self)!;
  if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(source))throw new ArgumentException("Release folder permissions require review.");
  byte[] Read(string name,int maximum)
  {
   var path=LocalStoragePath.FilePath(Path.Combine(source,name),mustExist:true,rejectSidecars:true);
   if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(path))throw new ArgumentException("Release evidence permissions require review.");
   using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
   if(stream.Length<=0||stream.Length>maximum)throw new ArgumentException("Release evidence length requires review.");
   var bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);return bytes;
  }
  var package=Path.Combine(source,"CRC-Practice-Manager-Setup.exe");
  var document=Read("release.json",16384);var signature=Read("release.sig",64);var spki=Read("release.spki",512);
  var launchDocument=Read("launch.json",16384);var launchSignature=Read("launch.sig",64);
  var inventoryBytes=Read("inventory.json",2*1024*1024);
  var inventory=Convert.ToHexString(SHA256.HashData(inventoryBytes)).ToLowerInvariant();
  var launch=new InstalledReleaseAuthorization.LaunchRecord(launchDocument,launchSignature,spki,inventory);
  var pin=InstalledReleaseAuthorization.TrustedProjectKeySha256;
  var now=DateTimeOffset.UtcNow;
  var release=InstallerReleaseEvidence.VerifyPublicArtifacts(document,signature,spki,pin,operation,package,self,launch.Reviewed.Commit,now);
  launch.Match(release);
  InstallerIntegrationReview.RecoveryInput? migration=null;
  if(release.Release.SameSchema54)
  {
   if(operation!=Operation.Upgrade||reviewSameSchema54==null||Exists(Path.Combine(source,"migration.json"))||Exists(Path.Combine(source,"migration.sig")))throw new ArgumentException("Explicit same-schema update scope requires review.");
  }
  else if(operation==Operation.Upgrade)
  {
   if(reviewWorkspace==null&&reviewSchema53==null)throw new ArgumentException("Workspace upgrade verifier unavailable.");
   var migrationDocument=Read("migration.json",16384);
   var migrationSignature=Read("migration.sig",64);
   using var key=ECDsa.Create();
   key.ImportSubjectPublicKeyInfo(spki,out int consumed);
   if(consumed!=spki.Length||migrationSignature.Length!=64||!key.VerifyData(migrationDocument,migrationSignature,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
    throw new ArgumentException("Migration rehearsal approval requires review.");
   var binding=System.Text.Json.JsonSerializer.Deserialize<InstallerRecoveryBindingCandidate.Binding>(migrationDocument)
     ??throw new ArgumentException("Missing migration rehearsal binding.");
   if(!System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(binding).SequenceEqual(migrationDocument)||!((binding.SourceSchema==47&&binding.TargetSchema==47&&reviewWorkspace!=null)||(binding.SourceSchema is 47 or 50&&binding.TargetSchema==53&&reviewSchema53!=null)))
    throw new ArgumentException("Exact reviewed schema upgrade and workspace verifier required.");
   migration=new(binding,Path.Combine(source,"migration-source","practice.db"),Path.Combine(source,"migration-rehearsal","practice.db"));
   _=InstallerRecoveryBindingCandidate.Review(release.Release,binding,migration.Source,migration.Rehearsal,now);
  }
  var layout=InstalledPayloadVerification.ReviewInventory(inventoryBytes,inventory);
  if(layout.Files["CRC.PracticeManager.exe"].Hash!=release.DesktopSha256)throw new ArgumentException("Desktop inventory binding requires review.");
  using var packageLease=new InstallerExecutableAuthenticity.ArtifactLease(package,release.Release.PackageSha256);
  using var selfLease=new InstallerExecutableAuthenticity.ArtifactLease(self,release.Release.CoordinatorSha256);
  packageLease.ReviewAuthorizedPublisher(release.PackagePublisherSha256);
  selfLease.ReviewAuthorizedPublisher(release.CoordinatorPublisherSha256);
  var profile=LocalStoragePath.DirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
  var staging=Path.Combine(profile,FreshStagingName);
  if(ProjectFolderPolicy.Overlaps(staging,source))throw new ArgumentException("Release and staging locations must be separate.");
  if(Exists(staging))throw new ArgumentException("Existing staging requires review.");
  var program=Path.Combine(profile,"Programs","CRC Practice Manager");
  var reinstall=operation==Operation.Fresh&&Exists(program);
  if(operation==Operation.Upgrade)
  {
   var existing=InstalledProgramBoundary.ReviewInitialized(profile);
   var current=InstalledVersionSelectionCandidate.ReviewCurrent(existing);
   if(current==null&&Exists(Path.Combine(program,"reinstall-ready.json")))
   {
    if(release.Release.SameSchema54)throw new ArgumentException("Same-schema update requires an active installed workspace.");
    _=InstalledReleaseAuthorization.ReadInstalledBinding(existing,release.Release.Plan.PreviousVersion!);
    reinstall=true;
   }
   else if(current!=release.Release.Plan.PreviousVersion)
    throw new ArgumentException("Upgrade must match the active or last removed installed version.");
  }
  else if(reinstall)
  {
   var existing=InstalledProgramBoundary.ReviewInitialized(profile);
   if(InstalledVersionSelectionCandidate.ReviewCurrent(existing)!=null||!Exists(Path.Combine(program,"reinstall-ready.json")))
    throw new ArgumentException("Existing installation requires a reviewed upgrade or completed removal.");
   launch.MatchRetained(existing,inventory);
  }
  else if(Exists(Path.Combine(profile,"CRC Practice Manager DATA"))||Exists(Path.Combine(profile,"CRC Practice Manager WORKSPACE")))
   throw new ArgumentException("Existing workspace requires review.");
  var history=Path.Combine(profile,HistoryName);
  if(ProjectFolderPolicy.Overlaps(history,source))throw new ArgumentException("Release and history locations must be separate.");
  WorkspaceConfidentiality.EnsureWorkspaceDirectory(history);
  if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(history))throw new ArgumentException("Installation history permissions require review.");
  WorkspaceConfidentiality.EnsureWorkspaceDirectory(staging);
  using(var reservation=InstallerExtractionReservation.Create(staging,release.Release))
  {
  var extraction=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(reservation.Envelope,"payload"));
  foreach(var directory in layout.Subdirectories.Reverse())
   WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(extraction,directory.Replace('/',Path.DirectorySeparatorChar)));
  // The fixed NSIS package performs extraction only. No installation writes,
  // registration, data access or app launch are delegated to it.
  packageLease.ReviewBytes();selfLease.ReviewBytes();
  var startInfo=new System.Diagnostics.ProcessStartInfo(package){UseShellExecute=false,WorkingDirectory=source};
  startInfo.ArgumentList.Add("/CRCExtract");
  using var child=System.Diagnostics.Process.Start(startInfo)??throw new InvalidOperationException("Cannot start reviewed extraction.");
  if(!child.WaitForExit(300000)||child.ExitCode!=0)throw new ArgumentException("Package extraction did not complete; staging retained.");
  packageLease.ReviewBytes();selfLease.ReviewBytes();
  if(!ReadBoundedInventory(Path.Combine(reservation.Envelope,"inventory.json")).SequenceEqual(inventoryBytes))
   throw new ArgumentException("Extracted inventory differs from reviewed inventory.");
  _=reservation.SealForReview();
  InstallAuthorizedFresh(reservation,document,signature,spki,launchDocument,launchSignature,package,reinstall,operation,migration,reviewWorkspace,reviewSchema53,reviewSameSchema54);
  }
  // Only a completed operation may retire the staging reservation. Preserve
  // the exact evidence without recursive deletion or reusing an old stage.
  Directory.Move(staging,Path.Combine(history,Guid.NewGuid().ToString("N")));
 }
 [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
 [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
 static extern int MessageBoxW(IntPtr window,string text,string title,uint type);
 [SupportedOSPlatform("windows")]
 static void DispatchRemove()
 {
  var profile=LocalStoragePath.DirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
  var boundary=InstalledProgramBoundary.ReviewInitialized(profile);
  var self=LocalStoragePath.FilePath(Environment.ProcessPath??throw new InvalidOperationException(),mustExist:true,rejectSidecars:true);
  if(!string.Equals(self,Path.Combine(boundary.ProgramRoot,"CRC.Uninstall.exe"),StringComparison.OrdinalIgnoreCase))
   throw new ArgumentException("Installed uninstaller location required.");
  var active=InstalledVersionSelectionCandidate.ReviewCurrent(boundary)??throw new ArgumentException("No installed program.");
  var binding=InstalledReleaseAuthorization.ReadInstalledBinding(boundary,active);
  using var helperLease=new InstallerExecutableAuthenticity.ArtifactLease(self,binding.UninstallerSha256);
  helperLease.ReviewAuthorizedPublisher(binding.UninstallerPublisherSha256);
  // Yes/No with No as the default. No silent removal.
  if(MessageBoxW(IntPtr.Zero,"Remove CRC Practice Manager? Company records, project files and backups will be retained.","CRC Practice Manager",0x4|0x20|0x100)!=6)return;
  var shortcuts=LocalStoragePath.DirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.Programs));
  using var hive=RegistryKey.OpenBaseKey(RegistryHive.CurrentUser,RegistryView.Registry64);
  using var parent=hive.OpenSubKey(WindowsRegistrationCandidate.UninstallParent,true)
   ??throw new InvalidOperationException("Windows registration parent unavailable.");
  _=InstalledVersionSelectionCandidate.RemoveRegisteredInstallation(boundary,active,parent,shortcuts,receipt=>{
    if(InstalledReleaseAuthorization.ReadInstalledBinding(boundary,active)!=binding||receipt.UninstallerHash!=binding.UninstallerSha256)
     throw new ArgumentException("Removal authorization changed.");
    helperLease.ReviewAuthorizedPublisher(binding.UninstallerPublisherSha256);
    InstallerExecutableAuthenticity.ReviewAuthorized(receipt.Executable,binding.DesktopSha256,binding.DesktopPublisherSha256);
  });
 }
 public static int Run(IReadOnlyList<string> args)=>Run(args,null);
 internal static int Run(IReadOnlyList<string> args,Func<InstallerReleaseEvidence.Evidence,string,IDisposable?>? reviewWorkspace,Func<InstallerReleaseEvidence.Evidence,string,int,IDisposable?>? reviewSchema53=null,
  Func<InstallerReleaseEvidence.Evidence,string,InstalledReleaseAuthorization.Binding,IDisposable>? reviewSameSchema54=null)
 {
  try
  {
   var action=Parse(args);
   // An approved key is not an approved release or an executable identity.
   // Refuse library/fixture callers before accessing any installed workspace.
   var expectedHost=action==Operation.Remove?"CRC.Uninstall.exe":"CRC.InstallerCoordinator.exe";
   if(!InstalledReleaseAuthorization.TrustProvisioned||
      !string.Equals(Path.GetFileName(Environment.ProcessPath),expectedHost,StringComparison.OrdinalIgnoreCase)||
      (action==Operation.Upgrade&&reviewWorkspace==null&&reviewSchema53==null&&reviewSameSchema54==null))
   {
    Console.Error.WriteLine("CRC installer is held. No installation changes were made.");
    return 3;
   }
   if(!OperatingSystem.IsWindows())return 2;
   if(action==Operation.Remove)DispatchRemove();else DispatchInstall(action,reviewWorkspace,reviewSchema53,reviewSameSchema54);
   return 0;
  }
  catch(Exception)
  {
   Console.Error.WriteLine("CRC installation requires review. No automatic retry or rollback.");
   return 2;
  }
 }
 static bool Digest(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
 internal static void Validate(ReviewedPlan plan)
 {
  if(!Digest(plan.Version)||!Digest(plan.UninstallerSha256)||
     (plan.Action==Operation.Upgrade?(!Digest(plan.PreviousVersion)||plan.PreviousVersion==plan.Version):plan.PreviousVersion!=null)||
     !Enum.IsDefined(plan.Action))
   throw new ArgumentException("Exact reviewed installation identity required.");
 }
 static byte[] ReadBoundedInventory(string path)
 {
  var full=LocalStoragePath.FilePath(path,mustExist:true,rejectSidecars:true);
  using var input=new FileStream(full,FileMode.Open,FileAccess.Read,FileShare.Read);
  if(input.Length is <=0 or >2*1024*1024)throw new ArgumentException("Invalid installer inventory.");
  var raw=new byte[(int)input.Length];input.ReadExactly(raw);return raw;
 }
}
