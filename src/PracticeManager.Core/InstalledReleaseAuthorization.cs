using System.Security.Cryptography;
using System.Text.Json;
namespace PracticeManager.Core;

// Installed startup has no subscription, network activation or daily expiry.
// The independent project trust anchor is part of reviewed source, never
// accepted from the package, command line, environment or local registry.
// No production anchor has been provisioned in this revision.
public sealed class InstalledReleaseAuthorization : IDisposable
{
 static readonly string TrustedProjectKeySha256="";
 readonly IDisposable lease;
 bool disposed;
 public string Profile {get;}
 InstalledReleaseAuthorization(string profile,IDisposable lease)
 {Profile=profile;this.lease=lease;}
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
 internal sealed record Binding(string Commit,string Inventory,string DesktopSha256,string DesktopPublisherSha256);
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
  string[] fields=["format","product","commit","inventory","desktopSha256","desktopPublisherSha256","purpose"];
  var actual=root.EnumerateObject().Select(x=>x.Name).ToArray();
  Require(actual.Length==fields.Length&&actual.ToHashSet(StringComparer.Ordinal).SetEquals(fields));
  string Read(string name)
  {
   var value=root.GetProperty(name);Require(value.ValueKind==JsonValueKind.String);return value.GetString()!;
  }
  Require(Read("format")=="CRC-Installed-Launch-v1"&&Read("product")=="CRC.PracticeManager.win-x64"&&Read("purpose")=="approved-production-launch");
  var commit=Read("commit");var inventory=Read("inventory");var desktop=Read("desktopSha256");var publisher=Read("desktopPublisherSha256");
  Require(commit.Length==40&&commit.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f')&&inventory==expectedInventory&&Digest(desktop)&&Digest(publisher));
  return new(commit,inventory,desktop,publisher);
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
   var manifests=LocalStoragePath.DirectoryPath(Path.Combine(boundary.ProgramRoot,"manifests"));
   Require(WorkspaceConfidentiality.HasRestrictedDirectoryAcl(manifests));
   var basis=Path.Combine(manifests,version+".launch");
   var binding=Verify(ReadBounded(basis+".json",16384),ReadBounded(basis+".sig",64),ReadBounded(basis+".spki",512),TrustedProjectKeySha256,version);
   // Verify native trust and the exact independently authorized executable.
   InstallerExecutableAuthenticity.Review(executable,binding.DesktopSha256,binding.DesktopPublisherSha256);
   InstalledPayloadVerification.Verify(boundary,version);
   return new(profile,lease);
  }
  catch{lease.Dispose();throw;}
 }
 internal void VerifyLive()
 {ObjectDisposedException.ThrowIf(disposed,this);}
 public void Dispose()
 {if(disposed)return;disposed=true;lease.Dispose();}
}
