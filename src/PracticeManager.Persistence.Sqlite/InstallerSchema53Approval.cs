using System.Security.Cryptography;
using System.Text.Json;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

// Independent recovery authorization for an exact closed source. The
// byte-for-byte rollback copy must match the signed source digest. The
// separately signed release/migration proof authenticates the target code.
internal static class InstallerSchema53Approval
{
 internal sealed record Binding(string Format,string Workspace,string Commit,string PreviousInventory,string Inventory,string PackageSha256,string CoordinatorSha256,string UninstallerSha256,int SourceSchema,int TargetSchema,string SourceSha256,long SourceBytes,long NotBeforeUnix,long ExpiresUnix);
 internal sealed record Evidence(byte[] Document,byte[] Signature,byte[] Spki);
 internal sealed record Activation(Evidence Approval,string TargetSha256,int PreferenceRevisions);
 static bool Hex(string? value,int length)=>value is not null&&value.Length==length&&value.All(ch=>ch is >= '0' and <= '9' or >= 'a' and <= 'f');
 static void Require(bool ok){if(!ok)throw new ArgumentException("Independent schema-53 recovery approval requires review.");}
 internal static Binding Verify(Evidence proof,string pin)
 {
  Require(Hex(pin,64)&&pin!=InstalledReleaseAuthorization.TrustedProjectKeySha256&&proof.Document is {Length:>0 and <=16384}&&proof.Signature is {Length:64}&&proof.Spki is {Length:>0 and <=512}&&Convert.ToHexString(SHA256.HashData(proof.Spki)).ToLowerInvariant()==pin);
  using var key=ECDsa.Create();key.ImportSubjectPublicKeyInfo(proof.Spki,out int consumed);
  Require(consumed==proof.Spki.Length&&key.KeySize==256&&key.ExportParameters(false).Curve.Oid.Value=="1.2.840.10045.3.1.7"&&key.VerifyData(proof.Document,proof.Signature,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
  var b=JsonSerializer.Deserialize<Binding>(proof.Document)??throw new ArgumentException("Recovery approval missing.");
  Require(JsonSerializer.SerializeToUtf8Bytes(b).SequenceEqual(proof.Document)&&b.Format=="CRC-Schema53-ClosedRecovery-v1"&&Guid.TryParseExact(b.Workspace,"N",out var id)&&id!=Guid.Empty&&id.ToString("N")==b.Workspace&&Hex(b.Commit,40)&&Hex(b.PreviousInventory,64)&&Hex(b.Inventory,64)&&b.PreviousInventory!=b.Inventory&&Hex(b.PackageSha256,64)&&Hex(b.CoordinatorSha256,64)&&Hex(b.UninstallerSha256,64)&&b.SourceSchema is 47 or 50&&b.TargetSchema==53&&Hex(b.SourceSha256,64)&&b.SourceBytes is >=512 and <=4L*1024*1024*1024&&b.NotBeforeUnix>=0&&b.ExpiresUnix<=253402300799L&&b.ExpiresUnix>b.NotBeforeUnix&&b.ExpiresUnix-b.NotBeforeUnix<=86400);
  return b;
 }
 internal static Binding VerifyForRelease(Evidence proof,string pin,InstallerReleaseEvidence.Evidence release,string workspace,int sourceSchema,DateTimeOffset now)
 {
  var b=Verify(proof,pin);InstallerCoordinatorCandidate.Validate(release.Plan);
  Require(release.Plan.Action==InstallerCoordinatorCandidate.Operation.Upgrade&&b.Workspace==workspace&&b.SourceSchema==sourceSchema&&b.Commit==release.Commit&&b.PreviousInventory==release.Plan.PreviousVersion&&b.Inventory==release.Plan.Version&&b.PackageSha256==release.PackageSha256&&b.CoordinatorSha256==release.CoordinatorSha256&&b.UninstallerSha256==release.Plan.UninstallerSha256&&b.NotBeforeUnix>=release.NotBeforeUnix&&b.ExpiresUnix<=release.ExpiresUnix&&now.ToUnixTimeSeconds()>=b.NotBeforeUnix&&now.ToUnixTimeSeconds()<b.ExpiresUnix);
  return b;
 }
 static byte[] Read(string path,int max)
 {
  path=LocalStoragePath.FilePath(path,mustExist:true,rejectSidecars:true);Require(WorkspaceConfidentiality.HasWorkspaceFileAcl(path));
  using var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);Require(f.Length>0&&f.Length<=max);var bytes=new byte[(int)f.Length];f.ReadExactly(bytes);return bytes;
 }
 internal static Evidence ReadApproval(string root)=>new(Read(Path.Combine(root,"schema53-recovery.json"),16384),Read(Path.Combine(root,"schema53-recovery.sig"),64),Read(Path.Combine(root,"schema53-recovery.spki"),512));
 internal const string ActivationName="schema53-activation.json";
 internal static void WriteActivation(ProductionStorageBoundary layout,Evidence approval,InstalledWorkspaceUpgradePreparation.Result prepared)
 {
  var bytes=JsonSerializer.SerializeToUtf8Bytes(new Activation(approval,prepared.TargetHash,prepared.PreferenceRevisions));
  var target=LocalStoragePath.FilePath(Path.Combine(layout.DataRoot,ActivationName),mustExist:false,mustBeNew:true,rejectSidecars:true);
  using(var f=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(bytes);f.Flush(true);}
  WorkspaceConfidentiality.ProtectOwnedStagingFile(target);Require(Read(target,32768).SequenceEqual(bytes));
 }
 // A valid installed launch record is required independently. The recovery
 // approval window applies at promotion, not to later offline daily use.
 internal static void VerifyActivation(string data,string workspace,string pin,InstalledReleaseAuthorization.Binding launch)
 {
  var raw=Read(Path.Combine(data,ActivationName),32768);
  var a=JsonSerializer.Deserialize<Activation>(raw)??throw new ArgumentException("Upgrade activation evidence missing.");
  Require(JsonSerializer.SerializeToUtf8Bytes(a).SequenceEqual(raw)&&Hex(a.TargetSha256,64)&&a.PreferenceRevisions is >=0 and <=1000);
  var b=Verify(a.Approval,pin);
  Require(b.Workspace==workspace&&b.Commit==launch.Commit&&b.Inventory==launch.Inventory&&b.UninstallerSha256==launch.UninstallerSha256);
 }
}
