using System.Security.Cryptography;
using System.Text.Json;

namespace PracticeManager.Core;

// Detached signature verification only. An independently trusted key pin
// must be provisioned by a reviewed release process, not by the package or
// command line. No key is provisioned and no release is authorized today.
// External evidence avoids a self-referential package or uninstaller hash.
internal static class InstallerReleaseEvidence
{
 internal sealed record Evidence(InstallerCoordinatorCandidate.ReviewedPlan Plan,string Commit,string PackageSha256,
  string CoordinatorSha256,long NotBeforeUnix,long ExpiresUnix,bool SameSchema54=false);
 // Version 2 binds every exact executable to its own verified leaf. The
 // project authorization signer is a separate independently pinned key.
 internal sealed record PublicEvidence(Evidence Release,string DesktopSha256,
  string PackagePublisherSha256,string CoordinatorPublisherSha256,string UninstallerPublisherSha256,string DesktopPublisherSha256);
 static bool Hex(string? value,int length)=>value!=null&&value.Length==length&&value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
 static void Require(bool ok)
 {if(!ok)throw new ArgumentException("Detached installer evidence requires review.");}
 static string Hash(byte[] value)=>Convert.ToHexString(SHA256.HashData(value)).ToLowerInvariant();
 static string ReadString(JsonElement root,string name)
 {
  var value=root.GetProperty(name);Require(value.ValueKind==JsonValueKind.String);
  return value.GetString()!;
 }
 static long ReadLong(JsonElement root,string name)
 {
  var value=root.GetProperty(name);
  if(value.ValueKind!=JsonValueKind.Number||!value.TryGetInt64(out var result))throw new ArgumentException("Invalid evidence time.");
  return result;
 }
 // Hash the actual candidate bytes, not a supplied textual checksum. This
 // read-only check is not a launch lease or a proof against same-user races.
 static string ObserveArtifact(string path,long maximum)
 {
  var full=LocalStoragePath.FilePath(path,mustExist:true,rejectSidecars:true);
  using var stream=new FileStream(full,FileMode.Open,FileAccess.Read,FileShare.Read);
  var length=stream.Length;
  Require(length>0&&length<=maximum);
  using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
  var buffer=new byte[65536];long count=0;int read;
  while((read=stream.Read(buffer,0,buffer.Length))!=0)
  {count+=read;Require(count<=length);hash.AppendData(buffer,0,read);}
  Require(count==length&&stream.Length==length);
  return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
 }
 internal static Evidence VerifyArtifacts(byte[] document,byte[] signature,byte[] publicKeySpki,string independentlyTrustedKeySha256,
  InstallerCoordinatorCandidate.Operation requestedOperation,string packagePath,string coordinatorPath,string expectedCommit,DateTimeOffset now)
  =>Verify(document,signature,publicKeySpki,independentlyTrustedKeySha256,requestedOperation,
    ObserveArtifact(packagePath,1024L*1024*1024),ObserveArtifact(coordinatorPath,250L*1024*1024),expectedCommit,now);
 internal static Evidence Verify(byte[] document,byte[] signature,byte[] publicKeySpki,string independentlyTrustedKeySha256,
  InstallerCoordinatorCandidate.Operation requestedOperation,string observedPackageSha256,string observedCoordinatorSha256,
  string expectedCommit,DateTimeOffset now)
  =>VerifyCore(document,signature,publicKeySpki,independentlyTrustedKeySha256,requestedOperation,
   observedPackageSha256,observedCoordinatorSha256,expectedCommit,now,false).Release;
 internal static PublicEvidence VerifyPublicArtifacts(byte[] document,byte[] signature,byte[] publicKeySpki,string independentlyTrustedKeySha256,
  InstallerCoordinatorCandidate.Operation requestedOperation,string packagePath,string coordinatorPath,string expectedCommit,DateTimeOffset now)
  =>VerifyPublic(document,signature,publicKeySpki,independentlyTrustedKeySha256,requestedOperation,
    ObserveArtifact(packagePath,1024L*1024*1024),ObserveArtifact(coordinatorPath,250L*1024*1024),expectedCommit,now);
 internal static PublicEvidence VerifyPublic(byte[] document,byte[] signature,byte[] publicKeySpki,string independentlyTrustedKeySha256,
  InstallerCoordinatorCandidate.Operation requestedOperation,string observedPackageSha256,string observedCoordinatorSha256,
  string expectedCommit,DateTimeOffset now)
  =>VerifyCore(document,signature,publicKeySpki,independentlyTrustedKeySha256,requestedOperation,
   observedPackageSha256,observedCoordinatorSha256,expectedCommit,now,true);
 static PublicEvidence VerifyCore(byte[] document,byte[] signature,byte[] publicKeySpki,string independentlyTrustedKeySha256,
  InstallerCoordinatorCandidate.Operation requestedOperation,string observedPackageSha256,string observedCoordinatorSha256,
  string expectedCommit,DateTimeOffset now,bool publicFormat)
 {
  Require(document.Length is >0 and <=16384&&signature.Length==64&&publicKeySpki.Length is >0 and <=512);
  Require(Hex(independentlyTrustedKeySha256,64)&&Hash(publicKeySpki)==independentlyTrustedKeySha256);
  // Verify the exact raw bytes; never reserialize the signed object.
  using var key=ECDsa.Create();
  key.ImportSubjectPublicKeyInfo(publicKeySpki,out int consumed);
  Require(consumed==publicKeySpki.Length&&key.KeySize==256&&key.ExportParameters(false).Curve.Oid.Value=="1.2.840.10045.3.1.7");
  Require(key.VerifyData(document,signature,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
  using var json=JsonDocument.Parse(document,new JsonDocumentOptions{MaxDepth=4});
  var root=json.RootElement;
  Require(root.ValueKind==JsonValueKind.Object);
  var names=root.EnumerateObject().Select(x=>x.Name).ToArray();
  string[] expected=["format","product","operation","commit","inventory","previousInventory","uninstallerSha256","packageSha256","coordinatorSha256","notBeforeUnix","expiresUnix"];
  string[] publisherFields=["desktopSha256","packagePublisherSha256","coordinatorPublisherSha256","uninstallerPublisherSha256","desktopPublisherSha256"];
  if(publicFormat)expected=[..expected,..publisherFields];
  Require(names.Length==expected.Length&&names.ToHashSet(StringComparer.Ordinal).SetEquals(expected));
  var format=ReadString(root,"format");
  var sameSchema54=publicFormat&&format=="CRC-Detached-Schema54-Update-v1";
  var optionalSigning=publicFormat&&(format=="CRC-Detached-Installer-Evidence-v3"||sameSchema54);
  Require((format==(publicFormat?"CRC-Detached-Installer-Evidence-v2":"CRC-Detached-Installer-Evidence-v1")||optionalSigning)&&ReadString(root,"product")=="CRC.PracticeManager.win-x64");
  var action=InstallerCoordinatorCandidate.Parse([ReadString(root,"operation")]);
  Require(action==requestedOperation&&(!sameSchema54||action==InstallerCoordinatorCandidate.Operation.Upgrade));
  var previous=root.GetProperty("previousInventory");
  Require(previous.ValueKind is JsonValueKind.Null or JsonValueKind.String);
  var plan=new InstallerCoordinatorCandidate.ReviewedPlan(action,ReadString(root,"inventory"),
   previous.ValueKind==JsonValueKind.Null?null:previous.GetString(),ReadString(root,"uninstallerSha256"));
  InstallerCoordinatorCandidate.Validate(plan);
  var commit=ReadString(root,"commit");var package=ReadString(root,"packageSha256");var coordinator=ReadString(root,"coordinatorSha256");
  Require(Hex(commit,40)&&commit==expectedCommit&&Hex(package,64)&&package==observedPackageSha256&&Hex(coordinator,64)&&coordinator==observedCoordinatorSha256);
  var start=ReadLong(root,"notBeforeUnix");var end=ReadLong(root,"expiresUnix");var current=now.ToUnixTimeSeconds();
  // Limit validity to 30 days and avoid arithmetic overflow.
  Require(start>=0&&end<=253402300799L&&end>start&&end-start<=30L*86400&&current>=start&&current<end);
  var release=new Evidence(plan,commit,package,coordinator,start,end,sameSchema54);
  // V1 remains for existing isolated review only; it cannot qualify as V2.
  if(!publicFormat)return new(release,"","","","","");
  var fields=publisherFields.Select(name=>ReadString(root,name)).ToArray();
  Require(Hex(fields[0],64)&&fields.Skip(1).All(value=>optionalSigning?InstallerExecutableAuthenticity.IsApprovedPublisherBinding(value):Hex(value,64)));
  Require(!optionalSigning||fields.Skip(1).Contains(InstallerExecutableAuthenticity.Unsigned));
  return new(release,fields[0],fields[1],fields[2],fields[3],fields[4]);
 }
}
