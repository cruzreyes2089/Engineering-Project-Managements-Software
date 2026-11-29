using System.Security.Cryptography;
using System.Text.Json;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

// Executed only while the installed program lease excludes ordinary app
// operation. The current release uses schema 47; no live migration or restore.
// An independent recovery signer and a signed attestation of the actual closed
// source database are mandatory when a company workspace exists.
internal static class InstallerUpgradeWorkspaceReview
{
 internal static readonly string RecoveryKeyPin=""; // separately provisioned, not supplied by the release folder
 static bool Exists(string path)
 {
  try{_=File.GetAttributes(path);return true;}
  catch(FileNotFoundException){return false;}catch(DirectoryNotFoundException){return false;}
 }
 static byte[] Read(string path,int limit)
 {
  path=LocalStoragePath.FilePath(path,mustExist:true,rejectSidecars:true);
  if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(path))throw new ArgumentException("Recovery evidence permissions require review.");
  using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
  if(stream.Length<=0||stream.Length>limit)throw new ArgumentException("Recovery evidence size requires review.");
  var bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);return bytes;
 }
 static string Hash(FileStream stream)
 {
  stream.Position=0;
  var length=stream.Length;
  if(length<512||length>4L*1024*1024*1024)throw new ArgumentException("Workspace size requires review.");
  var hash=Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
  if(stream.Length!=length)throw new ArgumentException("Workspace changed.");
  return hash;
 }
 internal static IDisposable? AcquireSchema53(InstallerReleaseEvidence.Evidence release,string profile,int sourceSchema)
 {
  if(RecoveryKeyPin.Length!=64||RecoveryKeyPin==InstalledReleaseAuthorization.TrustedProjectKeySha256)throw new ArgumentException("Independent workspace recovery approval required.");
  return ProductionWorkspaceStartupCandidate.AcquireSchema53Upgrade(profile,release,sourceSchema,RecoveryKeyPin);
 }
 internal static IDisposable? Acquire(InstallerReleaseEvidence.Evidence release,string profile)
 {
  var data=Path.Combine(profile,"CRC Practice Manager DATA");var control=Path.Combine(profile,"CRC Practice Manager WORKSPACE");
  if(!Exists(data)&&!Exists(control))return null; // no business records yet
  if(!Exists(data)||!Exists(control)||RecoveryKeyPin.Length!=64||
     RecoveryKeyPin==InstalledReleaseAuthorization.TrustedProjectKeySha256)
   throw new ArgumentException("Independent workspace recovery approval required.");
  var controlPath=LocalStoragePath.DirectoryPath(control);
  if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(controlPath))throw new ArgumentException("Workspace control permissions require review.");
  var identityBytes=Read(Path.Combine(controlPath,"workspace-identity.txt"),128);
  var identity=System.Text.Encoding.ASCII.GetString(identityBytes);
  const string prefix="CRC-WORKSPACE-STARTUP-V1:";
  if(!identity.StartsWith(prefix,StringComparison.Ordinal)||identity.Length!=prefix.Length+32)
   throw new ArgumentException("Workspace identity requires review.");
  var id=identity[prefix.Length..];
  var layout=ProductionWorkspaceIdentityCandidate.ReadStoredLayout(profile,id);
  var root=layout.VerifyBackupDestination();
  var path=LocalStoragePath.FilePath(layout.DatabasePath,mustExist:true,rejectSidecars:true);
  var live=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
  try
  {
   var liveHash=Hash(live);
   var evidence=Read(Path.Combine(root,"upgrade-recovery.json"),16384);
   var binding=JsonSerializer.Deserialize<InstallerWorkspaceRecoveryReview.Binding>(evidence)
    ??throw new ArgumentException("Missing recovery binding.");
   if(!JsonSerializer.SerializeToUtf8Bytes(binding).SequenceEqual(evidence)||binding.SourceSchema!=47||binding.TargetSchema!=47)
    throw new ArgumentException("Exact same-schema recovery approval required.");
   var signature=Read(Path.Combine(root,"upgrade-recovery.sig"),64);var keySpki=Read(Path.Combine(root,"upgrade-recovery.spki"),512);
   var now=DateTimeOffset.UtcNow;
   var backup=Path.Combine(root,"upgrade-backup.db");var restore=Path.Combine(root,"upgrade-restored.db");
   _=InstallerWorkspaceRecoveryReview.ReviewForRelease(binding,signature,keySpki,RecoveryKeyPin,release,id,47,layout,backup,restore,now);
   // The existing recovery attestation authenticates backup bytes, not the
   // current database. Bind the current closed source explicitly to it.
   var sourceSignature=Read(Path.Combine(root,"upgrade-live.sig"),64);
   var sourceDocument=JsonSerializer.SerializeToUtf8Bytes(new object[]{"CRC-Upgrade-Closed-Source-v1",
     Convert.ToHexString(SHA256.HashData(InstallerWorkspaceRecoveryReview.CanonicalBytes(binding))).ToLowerInvariant(),liveHash});
   using var key=ECDsa.Create();
   key.ImportSubjectPublicKeyInfo(keySpki,out int consumed);
   if(consumed!=keySpki.Length||sourceSignature.Length!=64||
    !key.VerifyData(sourceDocument,sourceSignature,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation)||
    Hash(live)!=liveHash||!Read(Path.Combine(controlPath,"workspace-identity.txt"),128).SequenceEqual(identityBytes))
    throw new ArgumentException("Current workspace is not bound to the reviewed recovery.");
   _=LocalStoragePath.FilePath(path,mustExist:true,rejectSidecars:true);
   return live; // retained until the installation transaction exits
  }
  catch{live.Dispose();throw;}
 }
}
