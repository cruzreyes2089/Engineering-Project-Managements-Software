using System.Text.Json;
using System.Text.RegularExpressions;
using PracticeManager.Core;

namespace PracticeManager.Persistence;

public sealed record ManagedBackupReceipt(string Format,string Workspace,string FileName,string Sha256,long Bytes,DateTimeOffset CreatedUtc,string? WorkflowSha256=null,bool Automatic=false,string RetirementState="Active",string? DestinationRoot=null);

public sealed partial class LocalPractice
{
 // Receipts live inside protected practice data, not beside the recovery copy.
 // This is separate from backup media, but not a signature or protection from
 // the same Windows user or an administrator. External copies still require
 // an independently retained original digest.
 const string ManagedBackupFormat="CRC-ManagedBackupReceipt-v1";
 const int ManagedReceiptLimit=10000;
 static readonly Regex ManagedBackupName=new(@"\ACRC-recovery-[0-9]{8}-[0-9]{6}-[0-9a-f]{32}\.db\z",RegexOptions.CultureInvariant);
 static readonly Regex ManagedHash=new(@"\A[0-9a-f]{64}\z",RegexOptions.CultureInvariant);
 string? ManagedReceiptDirectory(bool create)
 {
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException("Configured workspace required.");
  layout.VerifyExistingPrivateDataLayout();
  var directory=Path.Combine(layout.DataRoot,"backup-history");
  try{_=File.GetAttributes(directory);}
  catch(FileNotFoundException){if(!create)return null;}
  catch(DirectoryNotFoundException){if(!create)return null;}
  if(create)WorkspaceConfidentiality.EnsureWorkspaceDirectory(directory);
  if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(directory))
   throw new ArgumentException("Backup history directory permissions require review.");
  return directory;
 }
 long RequireManagedBackupAccess()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);
  return Require(c,t,"Administration.RecoveryCopy");
 }
 void ValidateManagedReceipt(ManagedBackupReceipt receipt)
 {
  if(receipt.Format!=ManagedBackupFormat||receipt.Workspace!=productionFixtureIdentity||
     receipt.FileName==null||!ManagedBackupName.IsMatch(receipt.FileName)||
     receipt.Sha256==null||!ManagedHash.IsMatch(receipt.Sha256)||
     receipt.RetirementState!="Active"||
     (receipt.WorkflowSha256!=null&&!ManagedHash.IsMatch(receipt.WorkflowSha256))||
     receipt.Bytes<512||receipt.Bytes>4L*1024*1024*1024||
     receipt.CreatedUtc.Offset!=TimeSpan.Zero||receipt.CreatedUtc==default||
     receipt.CreatedUtc>DateTimeOffset.UtcNow.AddMinutes(5))
   throw new ArgumentException("Backup history record is invalid or belongs to another workspace.");
 }
 public IReadOnlyList<ManagedBackupReceipt> ReadManagedBackupHistory()
 {
  var actor=RequireManagedBackupAccess();var generation=sessionGeneration;
  var directory=ManagedReceiptDirectory(false);
  if(directory==null)return ReadBackupRetirementStates(Array.Empty<ManagedBackupReceipt>());
  var receipts=new List<ManagedBackupReceipt>();var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(var entry in Directory.EnumerateFileSystemEntries(directory))
  {
   if(receipts.Count>=ManagedReceiptLimit)throw new ArgumentException("Backup history limit reached; administrative review required.");
   var path=LocalStoragePath.FilePath(entry,mustExist:true,rejectSidecars:true);
   if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(path))
    throw new ArgumentException("Backup history file permissions require review.");
   using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
   if(stream.Length<2||stream.Length>4096)throw new ArgumentException("Backup history record size invalid.");
   var receipt=JsonSerializer.Deserialize<ManagedBackupReceipt>(stream)??throw new ArgumentException("Invalid backup history record.");
   ValidateManagedReceipt(receipt);
   _=ReceiptBackupRoot(receipt);
   if(Path.GetFileName(path)!=receipt.FileName+".json"||!seen.Add(receipt.FileName))
    throw new ArgumentException("Backup history identity mismatch.");
   receipts.Add(receipt);
  }
  if(generation!=sessionGeneration||RequireManagedBackupAccess()!=actor)throw new UnauthorizedAccessException();
  return ReadBackupRetirementStates(receipts.OrderByDescending(r=>r.CreatedUtc).ThenBy(r=>r.FileName,StringComparer.Ordinal).ToArray());
 }
 public string ReadManagedBackupDestination()
 {
  var actor=RequireManagedBackupAccess();var generation=sessionGeneration;
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException("Configured workspace required.");
  var root=CurrentManagedBackupRoot();
  if(generation!=sessionGeneration||RequireManagedBackupAccess()!=actor)throw new UnauthorizedAccessException();
  return root;
 }
 public ManagedBackupReceipt CreateManagedBackup()
 {
  using var lease=AcquireManagedBackupOperation();
  return CreateManagedBackupCore(false);
 }
 internal ManagedBackupReceipt CreateManagedBackupCore(bool automatic)
 {
  var actor=RequireManagedBackupAccess();var generation=sessionGeneration;
  var history=ReadManagedBackupHistory();
  if(history.Count>=ManagedReceiptLimit)throw new ArgumentException("Backup history limit reached.");
  var directory=ManagedReceiptDirectory(true)!;
  var result=CreateConfiguredAcceptanceBackup();
  var workflowHash=CreateManagedWorkflowBundle(result);
  var receipt=new ManagedBackupReceipt(ManagedBackupFormat,productionFixtureIdentity!,Path.GetFileName(result.Path),result.Sha256,result.Bytes,DateTimeOffset.UtcNow,workflowHash,automatic,DestinationRoot:Path.GetDirectoryName(result.Path));
  ValidateManagedReceipt(receipt);
  if(generation!=sessionGeneration||RequireManagedBackupAccess()!=actor)
   throw new UnauthorizedAccessException("Backup copy may exist; history publication not confirmed.");
  var destination=LocalStoragePath.FilePath(Path.Combine(directory,receipt.FileName+".json"),mustExist:false,mustBeNew:true,rejectSidecars:true);
  var bytes=JsonSerializer.SerializeToUtf8Bytes(receipt);
  using(var stream=new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.None))
  {stream.Write(bytes);stream.Flush(true);}
  if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(destination))
   throw new ArgumentException("Backup history publication requires review.");
  var saved=ReadManagedBackupHistory().Single(r=>r.FileName==receipt.FileName);
  if(saved!=receipt)throw new InvalidOperationException("Backup history readback failed.");
  return saved;
 }
 // Caller must have an active authorized session. Never impersonate an
 // administrator, unlock an expired session, or run with a substitute identity.
 public ManagedBackupReceipt? CreateManagedBackupIfDue()
 {
  using var lease=AcquireManagedBackupOperation();
  var policy=ReadManagedBackupSchedule();
  var history=ReadManagedBackupHistory();var currentRoot=ReadBackupDestinationSettings().Root;var last=history.FirstOrDefault(x=>x.RetirementState=="Active"&&ReceiptBackupRoot(x)==currentRoot);
  var now=DateTimeOffset.UtcNow;
  if(policy.Revision!=0&&!policy.Schedule.Enabled)return null;
  var slot=policy.Revision==0?null:policy.Schedule.LatestDue(now,policy.EffectiveUtc,TimeZoneInfo.Local);
  var due=policy.Revision==0?(last==null||now-last.CreatedUtc>=TimeSpan.FromHours(24)):(slot.HasValue&&(last==null||last.CreatedUtc<slot.Value));
  if(!due&&last==null)return null;
  if(!due&&last!=null)
  {
   var root=CurrentManagedBackupRoot();
   var path=LocalStoragePath.FilePath(Path.Combine(root,last.FileName),mustExist:true,rejectSidecars:true);
   if(!WorkspaceConfidentiality.HasRestrictedFileAcl(path)||new FileInfo(path).Length!=last.Bytes)
    throw new ArgumentException("Most recent managed backup requires review.");
   if(last.WorkflowSha256!=null){var companion=LocalStoragePath.FilePath(path+".workflow.json",mustExist:true,rejectSidecars:true);if(!WorkspaceConfidentiality.HasRestrictedFileAcl(companion))throw new ArgumentException("Most recent workflow recovery bundle requires review.");}
   if(Can("Administration.Manage")&&(history.Any(x=>x.RetirementState=="Retirement pending")||(policy.Revision==0&&ManagedBackupRetention.Candidates(history.Where(x=>ReceiptBackupRoot(x)==currentRoot)).Count>0)))throw new ArgumentException("Backup retention requires attention; no new cleanup performed.");
   return null;
  }
  if(ReadManagedBackupSchedule().Revision!=policy.Revision)throw new ArgumentException("Backup schedule changed; retry at next check.");
  var replacement=CreateManagedBackupCore(true);
  RetainManagedAutomaticBackups(replacement,policy.Revision);
  return replacement;
 }
 public IsolatedRestoreResult VerifyManagedBackup(string fileName)
 {
  if(!Can("Administration.Manage")||!Can("Administration.RecoveryCopy"))throw new UnauthorizedAccessException();
  if(fileName==null||!ManagedBackupName.IsMatch(fileName))throw new ArgumentException("Select a managed backup.");
  var receipt=ReadManagedBackupHistory().SingleOrDefault(r=>r.FileName==fileName)
   ??throw new ArgumentException("Original backup history record unavailable.");
  if(receipt.RetirementState!="Active")throw new ArgumentException("This managed backup is retired or awaiting cleanup review.");
  using var lease=AcquireManagedBackupOperation();
  var root=VerifyApprovedBackupRoot(ReceiptBackupRoot(receipt));
  var source=Path.Combine(root,receipt.FileName);
  var workflow=receipt.WorkflowSha256==null?null:ReadManagedWorkflowBundle(source,receipt);
  var result=VerifyConfiguredAcceptanceBackup(source,receipt.Sha256);
  if(workflow==null)return result;
  try{
   if(!Can("Administration.Manage")||!Can("Administration.RecoveryCopy"))throw new UnauthorizedAccessException();
   var bundle=JsonSerializer.Deserialize<WorkflowRecoveryBundle>(workflow)!;
   VerifyWorkflowRecoveryDatabase(result.Path,result.Sha256,bundle);
   var target=result.Path+".workflow.json";
   if(WriteWorkflowRecoveryBundle(target,workflow)!=receipt.WorkflowSha256)throw new InvalidOperationException("Workflow recovery publication mismatch.");
   return result with{WorkflowPreferencesPath=target};
  }catch(Exception){throw new InvalidOperationException("Isolated database copy created; workflow preference recovery not confirmed. No active data replaced. Review recovery folder before retrying.");}
 }
}
