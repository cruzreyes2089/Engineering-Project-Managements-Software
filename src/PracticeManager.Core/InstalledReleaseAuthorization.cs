using System.Security.Cryptography;
using System.Text.Json;
namespace PracticeManager.Core;

// Installed startup has no subscription, network activation or daily expiry.
// The independent project trust anchor is part of reviewed source, never
// accepted from the package, command line, environment or local registry.
// Owner-provisioned public metadata trust anchor. This is not an approval of any artifact.
public sealed class InstalledReleaseAuthorization : IDisposable
{
 internal static readonly string TrustedProjectKeySha256="3d4333d471462cf45461362541871909ec6e7b7730f542c9564491cd4b23f317";
 internal static bool TrustProvisioned=>Digest(TrustedProjectKeySha256);
 readonly IDisposable lease;
 bool disposed;
 public string Profile {get;}
 internal Binding Reviewed{get;}
 InstalledReleaseAuthorization(string profile,IDisposable lease,Binding binding)
 {Profile=profile;this.lease=lease;Reviewed=binding;}
 static bool Digest(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
 static void Require(bool condition)
 {if(!condition)throw new ArgumentException("Installed release authorization requires review.");}
 static string Hash(byte[] value)=>Convert.ToHexString(SHA256.HashData(value)).ToLowerInvariant();
 static byte[] ReadBounded(string path,int maximum)
 {
  var full=LocalStoragePath.FilePath(path,mustExist:true,rejectSidecars:true);
  Require(WorkspaceConfidentiality.HasWorkspaceFileAcl(full));
  using var input=new FileStream(full,FileMode.Open,FileAccess.Read,FileShare.Read);
  Require(input.Length>0&&input.Length<=maximum);
  var bytes=new byte[(int)input.Length];input.ReadExactly(bytes);return bytes;
 }
 internal sealed record Binding(string Commit,string Inventory,string DesktopSha256,string DesktopPublisherSha256,string UninstallerSha256,string UninstallerPublisherSha256);
 internal static Binding Verify(byte[] document,byte[] signature,byte[] spki,string trustedPin,string expectedInventory)
 {
  Require(Digest(trustedPin)&&Digest(expectedInventory)&&document.Length is >0 and <=16384&&signature.Length==64&&spki.Length is >0 and <=512&&Hash(spki)==trustedPin);
  using var key=ECDsa.Create();
  key.ImportSubjectPublicKeyInfo(spki,out int consumed);
  Require(consumed==spki.Length&&key.KeySize==256&&key.ExportParameters(false).Curve.Oid.Value=="1.2.840.10045.3.1.7");
  Require(key.VerifyData(document,signature,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
  using var parsed=JsonDocument.Parse(document,new JsonDocumentOptions{MaxDepth=3});
  var root=parsed.RootElement;
  Require(root.ValueKind==JsonValueKind.Object);
  string[] fields=["format","product","commit","inventory","desktopSha256","desktopPublisherSha256","uninstallerSha256","uninstallerPublisherSha256","purpose"];
  var actual=root.EnumerateObject().Select(x=>x.Name).ToArray();
  Require(actual.Length==fields.Length&&actual.ToHashSet(StringComparer.Ordinal).SetEquals(fields));
  string Read(string name)
  {
   var value=root.GetProperty(name);Require(value.ValueKind==JsonValueKind.String);return value.GetString()!;
  }
  var format=Read("format");
  var optionalSigning=format=="CRC-Installed-Launch-v3";
  Require((format=="CRC-Installed-Launch-v2"||optionalSigning)&&Read("product")=="CRC.PracticeManager.win-x64"&&Read("purpose")=="approved-production-launch");
  var commit=Read("commit");var inventory=Read("inventory");var desktop=Read("desktopSha256");var publisher=Read("desktopPublisherSha256");
  var helper=Read("uninstallerSha256");var helperPublisher=Read("uninstallerPublisherSha256");
  Require(commit.Length==40&&commit.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f')&&inventory==expectedInventory&&Digest(desktop)&&Digest(helper)&&
   (optionalSigning?InstallerExecutableAuthenticity.IsApprovedPublisherBinding(publisher)&&InstallerExecutableAuthenticity.IsApprovedPublisherBinding(helperPublisher)&&(publisher==InstallerExecutableAuthenticity.Unsigned||helperPublisher==InstallerExecutableAuthenticity.Unsigned):Digest(publisher)&&Digest(helperPublisher)));
  return new(commit,inventory,desktop,publisher,helper,helperPublisher);
 }
 // Carry the exact authenticated launch record through the installation
 // transaction. Copies are private and rechecked before persistence.
 internal sealed class LaunchRecord
 {
  readonly byte[] document,signature,spki;
  internal Binding Reviewed {get;}
  internal LaunchRecord(byte[] document,byte[] signature,byte[] spki,string inventory)
  {
   this.document=document.ToArray();this.signature=signature.ToArray();this.spki=spki.ToArray();
   Reviewed=Verify(this.document,this.signature,this.spki,TrustedProjectKeySha256,inventory);
  }
  internal void Match(InstallerReleaseEvidence.PublicEvidence release)
  {
   Require(Reviewed.Commit==release.Release.Commit&&Reviewed.Inventory==release.Release.Plan.Version&&
    Reviewed.DesktopSha256==release.DesktopSha256&&Reviewed.DesktopPublisherSha256==release.DesktopPublisherSha256&&
    Reviewed.UninstallerSha256==release.Release.Plan.UninstallerSha256&&Reviewed.UninstallerPublisherSha256==release.UninstallerPublisherSha256);
  }
  internal void MatchRetained(InstalledProgramBoundary boundary,string inventory)
  {
   Require(ReadInstalledBinding(boundary,inventory)==Reviewed);
  }
  // Must be called under the existing program lease and registration intent,
  // before the registration routine clears that intent. Never overwrite.
  internal void Persist(InstalledProgramBoundary boundary,string inventory)
  {
   Require(Verify(document,signature,spki,TrustedProjectKeySha256,inventory)==Reviewed);
   var executable=Path.Combine(boundary.ReviewExistingVersion(inventory),"CRC.PracticeManager.exe");
   InstallerExecutableAuthenticity.ReviewAuthorized(executable,Reviewed.DesktopSha256,Reviewed.DesktopPublisherSha256);
   InstallerExecutableAuthenticity.ReviewAuthorized(Path.Combine(boundary.ProgramRoot,"CRC.Uninstall.exe"),Reviewed.UninstallerSha256,Reviewed.UninstallerPublisherSha256);
   InstalledPayloadVerification.Verify(boundary,inventory);
   var manifests=LocalStoragePath.DirectoryPath(Path.Combine(boundary.ProgramRoot,"manifests"));
   Require(WorkspaceConfidentiality.HasRestrictedDirectoryAcl(manifests));
   var basis=Path.Combine(manifests,inventory+".launch");
   var records=new[]{(Path:basis+".json",Bytes:document,Max:16384),(Path:basis+".sig",Bytes:signature,Max:64),(Path:basis+".spki",Bytes:spki,Max:512)};
   foreach(var row in records)_=LocalStoragePath.FilePath(row.Path,mustExist:false,mustBeNew:true,rejectSidecars:true);
   foreach(var row in records)
   {
    using(var stream=new FileStream(row.Path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
    {stream.Write(row.Bytes);stream.Flush(true);}
    Require(ReadBounded(row.Path,row.Max).SequenceEqual(row.Bytes));
   }
   Require(Verify(ReadBounded(basis+".json",16384),ReadBounded(basis+".sig",64),ReadBounded(basis+".spki",512),TrustedProjectKeySha256,inventory)==Reviewed);
  }
 }
 internal static Binding ReadInstalledBinding(InstalledProgramBoundary boundary,string version)
 {
  Require(TrustProvisioned&&Digest(version));
  var manifests=LocalStoragePath.DirectoryPath(Path.Combine(boundary.ProgramRoot,"manifests"));
  Require(WorkspaceConfidentiality.HasRestrictedDirectoryAcl(manifests));
  var basis=Path.Combine(manifests,version+".launch");
  return Verify(ReadBounded(basis+".json",16384),ReadBounded(basis+".sig",64),ReadBounded(basis+".spki",512),TrustedProjectKeySha256,version);
 }
 // Called only from ordinary installed startup. The returned object owns
 // the existing program launch lease for the entire application lifetime.
 public static InstalledReleaseAuthorization OpenCurrent()
 {
  Require(Digest(TrustedProjectKeySha256)); // deliberate hold until independent trust provisioning
  if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException();
  var profile=LocalStoragePath.DirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
  var boundary=InstalledProgramBoundary.ReviewInitialized(profile);
  var executable=LocalStoragePath.FilePath(Environment.ProcessPath??throw new InvalidOperationException(),mustExist:true,rejectSidecars:true);
  var version=Path.GetFileName(Path.GetDirectoryName(executable))??"";
  Require(Digest(version));
  var lease=InstalledVersionSelectionCandidate.AcquireSelectedLaunchLease(boundary,executable);
  try
  {
   var binding=ReadInstalledBinding(boundary,version);
   // Verify native trust and the exact independently authorized executable.
   InstallerExecutableAuthenticity.ReviewAuthorized(executable,binding.DesktopSha256,binding.DesktopPublisherSha256);
   InstalledPayloadVerification.Verify(boundary,version);
   return new(profile,lease,binding);
  }
  catch{lease.Dispose();throw;}
 }
 internal void VerifyLive()
 {ObjectDisposedException.ThrowIf(disposed,this);}
 public void Dispose()
 {if(disposed)return;disposed=true;lease.Dispose();}
}
