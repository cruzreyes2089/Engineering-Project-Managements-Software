using System.Text.Json;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

// Fresh schema-54 creation is not a migration authorization. Only the
// exclusively reserved blank workspace can receive this separate provenance.
internal static class FreshSchema54Workspace
{
 internal const string FileName="schema54-fresh.json";
 sealed record Origin(string Format,string Workspace,string Commit,string Inventory,string DesktopSha256,string UninstallerSha256);
 static Origin Expected(string identity,InstalledReleaseAuthorization.Binding launch)
  =>new("CRC-FreshSchema54-v1",identity,launch.Commit,launch.Inventory,launch.DesktopSha256,launch.UninstallerSha256);
 internal static void Write(ProductionStorageBoundary layout,string identity,InstalledReleaseAuthorization.Binding launch)
 {
  if(ProductionWorkspaceIdentityCandidate.VerifyExisting(layout,allow54:true)!=identity)throw new ArgumentException("Fresh workspace identity mismatch.");
  var bytes=JsonSerializer.SerializeToUtf8Bytes(Expected(identity,launch));
  var path=LocalStoragePath.FilePath(Path.Combine(layout.DataRoot,FileName),mustExist:false,mustBeNew:true,rejectSidecars:true);
  using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(bytes);f.Flush(true);}
  WorkspaceConfidentiality.ProtectOwnedStagingFile(path);
  Verify(layout.DataRoot,identity,launch);
 }
 internal static void Verify(string data,string identity,InstalledReleaseAuthorization.Binding launch)
 {
  var path=LocalStoragePath.FilePath(Path.Combine(data,FileName),mustExist:true,rejectSidecars:true);
  if(!WorkspaceConfidentiality.HasRestrictedFileAcl(path))throw new ArgumentException("Fresh workspace origin permissions require review.");
  using var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
  var expected=JsonSerializer.SerializeToUtf8Bytes(Expected(identity,launch));
  if(f.Length!=expected.Length)throw new ArgumentException("Fresh workspace origin requires review.");
  var bytes=new byte[expected.Length];f.ReadExactly(bytes);
  if(!bytes.SequenceEqual(expected))throw new ArgumentException("Fresh workspace origin does not match the authorized installed release.");
 }
 // Only the authorized same-schema update transaction calls this while
 // both program and workspace leases are held and registration is pending.
 // The original verified origin is retained in the protected backup.
 internal static void RebindForSameSchemaUpdate(ProductionStorageBoundary layout,string identity,
  InstalledReleaseAuthorization.Binding previous,InstalledReleaseAuthorization.Binding next,string retainedOrigin)
 {
  if(previous.Inventory==next.Inventory)throw new ArgumentException("Distinct update required.");
  Verify(layout.DataRoot,identity,previous);
  var old=JsonSerializer.SerializeToUtf8Bytes(Expected(identity,previous));
  retainedOrigin=LocalStoragePath.FilePath(retainedOrigin,mustExist:true,rejectSidecars:true);
  if(!WorkspaceConfidentiality.HasRestrictedFileAcl(retainedOrigin)||new FileInfo(retainedOrigin).Length!=old.Length||
   !File.ReadAllBytes(retainedOrigin).SequenceEqual(old))throw new ArgumentException("Retained workspace origin requires review.");
  var path=LocalStoragePath.FilePath(Path.Combine(layout.DataRoot,FileName),mustExist:true,rejectSidecars:true);
  var stage=LocalStoragePath.FilePath(Path.Combine(layout.DataRoot,"schema54-origin-"+Guid.NewGuid().ToString("N")+".json"),mustExist:false,mustBeNew:true,rejectSidecars:true);
  var bytes=JsonSerializer.SerializeToUtf8Bytes(Expected(identity,next));
  using(var f=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(bytes);f.Flush(true);}
  WorkspaceConfidentiality.ProtectOwnedStagingFile(stage);
  if(!WorkspaceConfidentiality.HasRestrictedFileAcl(stage)||!File.ReadAllBytes(stage).SequenceEqual(bytes))
   throw new ArgumentException("Staged workspace origin requires review.");
  Verify(layout.DataRoot,identity,previous);
  File.Move(stage,path,true);
  Verify(layout.DataRoot,identity,next);
 }

}
