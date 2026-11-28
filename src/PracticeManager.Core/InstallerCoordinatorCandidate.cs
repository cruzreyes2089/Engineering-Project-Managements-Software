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
  byte[] launchDocument,byte[] launchSignature,string packagePath)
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
    Operation.Fresh,packagePath,coordinator,launch.Reviewed.Commit,now);
  launch.Match(release);
  _=InstallerIntegrationReview.ReviewPublic(reservation,Operation.Fresh,releaseDocument,releaseSignature,projectSpki,pin,
    packagePath,coordinator,launch.Reviewed.Commit,now,null);
  // Retain executable read leases throughout the installation mutation.
  var helper=Path.Combine(reservation.Envelope,"CRC.Uninstall.exe");
  var source=Path.Combine(reservation.Envelope,"payload");
  using var packageLease=new InstallerExecutableAuthenticity.ArtifactLease(packagePath,release.Release.PackageSha256);
  using var selfLease=new InstallerExecutableAuthenticity.ArtifactLease(coordinator,release.Release.CoordinatorSha256);
  using var helperLease=new InstallerExecutableAuthenticity.ArtifactLease(helper,release.Release.Plan.UninstallerSha256);
  using var desktopLease=new InstallerExecutableAuthenticity.ArtifactLease(Path.Combine(source,"CRC.PracticeManager.exe"),release.DesktopSha256);
  packageLease.ReviewPublisher(release.PackagePublisherSha256);
  selfLease.ReviewPublisher(release.CoordinatorPublisherSha256);
  helperLease.ReviewPublisher(release.UninstallerPublisherSha256);
  desktopLease.ReviewPublisher(release.DesktopPublisherSha256);
  _=reservation.ReviewForHandoff(release.Release,DateTimeOffset.UtcNow);
  var profile=LocalStoragePath.DirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
  var shortcuts=LocalStoragePath.DirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.Programs));
  // A fresh install is not a recovery or upgrade path. Refuse retained
  // workspace state rather than opening or reinitializing business records.
  foreach(var name in new[]{"CRC Practice Manager DATA","CRC Practice Manager WORKSPACE"})
  {
   try{_=File.GetAttributes(Path.Combine(profile,name));throw new ArgumentException("Existing workspace requires the reviewed recovery or upgrade route.");}
   catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
  }
  using var hive=RegistryKey.OpenBaseKey(RegistryHive.CurrentUser,RegistryView.Registry64);
  using var parent=hive.OpenSubKey(WindowsRegistrationCandidate.UninstallParent,true)
   ??throw new InvalidOperationException("Windows registration parent unavailable.");
  _=InstalledVersionSelectionCandidate.InstallFreshRegistered(profile,inventory,source,raw,helper,
    release.Release.Plan.UninstallerSha256,parent,shortcuts,launch);
 }
 // The release coordinator is the entrypoint, with the separately signed
 // NSIS extraction package and detached authorization in its protected
 // distribution folder. No caller-defined paths, override or fallback.
 internal const string FreshStagingName="CRC Practice Manager INSTALL STAGING";
 [SupportedOSPlatform("windows")]
 static void DispatchFresh()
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
  var release=InstallerReleaseEvidence.VerifyPublicArtifacts(document,signature,spki,pin,Operation.Fresh,package,self,launch.Reviewed.Commit,now);
  launch.Match(release);
  var layout=InstalledPayloadVerification.ReviewInventory(inventoryBytes,inventory);
  if(layout.Files["CRC.PracticeManager.exe"].Hash!=release.DesktopSha256)throw new ArgumentException("Desktop inventory binding requires review.");
  using var packageLease=new InstallerExecutableAuthenticity.ArtifactLease(package,release.Release.PackageSha256);
  using var selfLease=new InstallerExecutableAuthenticity.ArtifactLease(self,release.Release.CoordinatorSha256);
  packageLease.ReviewPublisher(release.PackagePublisherSha256);
  selfLease.ReviewPublisher(release.CoordinatorPublisherSha256);
  var profile=LocalStoragePath.DirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
  var staging=Path.Combine(profile,FreshStagingName);
  if(ProjectFolderPolicy.Overlaps(staging,source))throw new ArgumentException("Release and staging locations must be separate.");
  foreach(var target in new[]{staging,Path.Combine(profile,"Programs","CRC Practice Manager"),Path.Combine(profile,"CRC Practice Manager DATA"),Path.Combine(profile,"CRC Practice Manager WORKSPACE")})
  {
   try{_=File.GetAttributes(target);throw new ArgumentException("Existing installation or staging requires review.");}
   catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
  }
  WorkspaceConfidentiality.EnsureWorkspaceDirectory(staging);
  using var reservation=InstallerExtractionReservation.Create(staging,release.Release);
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
  InstallAuthorizedFresh(reservation,document,signature,spki,launchDocument,launchSignature,package);
 }
 public static int Run(IReadOnlyList<string> args)
 {
  try
  {
   var action=Parse(args);
   if(!InstalledReleaseAuthorization.TrustProvisioned||action!=Operation.Fresh)
   {
    Console.Error.WriteLine("CRC installer is held. No installation changes were made.");
    return 3;
   }
   if(!OperatingSystem.IsWindows())return 2;
   DispatchFresh();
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
