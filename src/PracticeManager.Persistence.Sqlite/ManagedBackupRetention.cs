using System.Globalization;
using Microsoft.Data.Sqlite;
using PracticeManager.Core;

namespace PracticeManager.Persistence;

internal static class ManagedBackupRetention
{
 // Keep the newest automatic copy from each of the seven most recent UTC
 // dates and four most recent ISO weeks represented in history. A copy can
 // satisfy both rules. Manual, legacy and uncertain records are never pruned.
 internal static IReadOnlyList<ManagedBackupReceipt> Candidates(IEnumerable<ManagedBackupReceipt> history,int? keepCount=null)
 {
  var rows=history.Where(x=>x.Automatic&&x.WorkflowSha256!=null&&x.RetirementState=="Active")
   .OrderByDescending(x=>x.CreatedUtc).ThenBy(x=>x.FileName,StringComparer.Ordinal).ToArray();
  if(keepCount.HasValue)
  {
   if(keepCount.Value is <1 or >100)throw new ArgumentException("Invalid backup count.");
   return Array.AsReadOnly(rows.Skip(keepCount.Value).Reverse().ToArray());
  }
  var keep=rows.GroupBy(x=>x.CreatedUtc.UtcDateTime.Date).Take(7).Select(g=>g.First().FileName)
   .Concat(rows.GroupBy(x=>(ISOWeek.GetYear(x.CreatedUtc.UtcDateTime),ISOWeek.GetWeekOfYear(x.CreatedUtc.UtcDateTime))).Take(4).Select(g=>g.First().FileName))
   .ToHashSet(StringComparer.Ordinal);
  return Array.AsReadOnly(rows.Where(x=>!keep.Contains(x.FileName)).Reverse().ToArray());
 }
}
public sealed partial class LocalPractice
{
 const string RetirementRequested="ManagedBackupRetirementRequested:";
 const string RetirementCompleted="ManagedBackupRetirementCompleted:";
 static string RetirementKey(ManagedBackupReceipt receipt)=>receipt.FileName+":"+receipt.Sha256+":"+receipt.WorkflowSha256;
 IReadOnlyList<ManagedBackupReceipt> ReadBackupRetirementStates(IReadOnlyList<ManagedBackupReceipt> history)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);Require(c,t,"Administration.RecoveryCopy");
  var known=history.Where(x=>x.Automatic&&x.WorkflowSha256!=null).ToDictionary(RetirementKey,x=>x,StringComparer.Ordinal);
  var states=new Dictionary<string,string>(StringComparer.Ordinal);
  using(var q=Command(c,t,"SELECT action FROM audit_events WHERE entity='Firm' AND entity_id=1 AND (action LIKE 'ManagedBackupRetirementRequested:%' OR action LIKE 'ManagedBackupRetirementCompleted:%') ORDER BY id"))
  using(var rows=q.ExecuteReader())while(rows.Read())
  {
   var action=rows.GetString(0);var requested=action.StartsWith(RetirementRequested,StringComparison.Ordinal);
   if(!requested&&!action.StartsWith(RetirementCompleted,StringComparison.Ordinal))throw new ArgumentException("Backup retention evidence invalid.");
   var key=action[(requested?RetirementRequested.Length:RetirementCompleted.Length)..];
   if(!known.ContainsKey(key))throw new ArgumentException("Backup retention record lacks matching original history.");
   if(requested){if(!states.TryAdd(key,"Retirement pending"))throw new ArgumentException("Duplicate backup retirement request.");}
   else {if(!states.TryGetValue(key,out var state)||state!="Retirement pending")throw new ArgumentException("Backup retirement evidence out of sequence.");states[key]="Retired";}
  }
  return Array.AsReadOnly(history.Select(x=>states.TryGetValue(RetirementKey(x),out var state)?x with{RetirementState=state}:x).ToArray());
 }
 void RecordBackupRetirement(ManagedBackupReceipt receipt,bool completed)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);Require(c,t,"Administration.RecoveryCopy");
  Audit(c,t,actor,(completed?RetirementCompleted:RetirementRequested)+RetirementKey(receipt),"Firm",1);t.Commit();
 }
 internal void RetainManagedAutomaticBackups(ManagedBackupReceipt replacement,int? scheduleRevision=null)
 {
  if(!replacement.Automatic||replacement.WorkflowSha256==null||replacement.RetirementState!="Active")throw new ArgumentException("New verified automatic backup required.");
  if(!Can("Administration.Manage"))return; // Recovery-only users never delete copies.
  var history=ReadManagedBackupHistory();
  if(history.Any(x=>x.RetirementState=="Retirement pending"))throw new ArgumentException("Previous backup cleanup requires administrative review.");
  var policy=ReadManagedBackupSchedule();
  if(scheduleRevision.HasValue&&policy.Revision!=scheduleRevision.Value)throw new ArgumentException("Backup schedule changed; no cleanup performed.");
  var currentRoot=CurrentManagedBackupRoot();
  var localHistory=history.Where(x=>ReceiptBackupRoot(x)==currentRoot).ToArray();
  var candidates=ManagedBackupRetention.Candidates(localHistory,policy.Revision==0?null:policy.Schedule.KeepCount);
  if(candidates.Count==0)return;
  if(candidates.Any(x=>x.FileName==replacement.FileName)||!history.Contains(replacement))throw new ArgumentException("Replacement backup not retained.");
  var root=currentRoot;
  // Fail closed if any of the retained automatic copies is missing or has
  // unexpected permissions. The replacement and each removal candidate also
  // get full original-digest and workflow audit validation.
  foreach(var retained in localHistory.Where(x=>x.Automatic&&x.WorkflowSha256!=null&&x.RetirementState=="Active"&&!candidates.Contains(x)))
  {
   var db=LocalStoragePath.FilePath(Path.Combine(root,retained.FileName),mustExist:true,rejectSidecars:true);
   var companion=LocalStoragePath.FilePath(db+".workflow.json",mustExist:true,rejectSidecars:true);
   if(new FileInfo(db).Length!=retained.Bytes||!WorkspaceConfidentiality.HasRestrictedFileAcl(db)||!WorkspaceConfidentiality.HasRestrictedFileAcl(companion))
    throw new ArgumentException("Retained backup media requires review; cleanup stopped.");
  }
  _=ReadManagedWorkflowBundle(Path.Combine(root,replacement.FileName),replacement);
  foreach(var candidate in candidates.Take(20))
  {
   if(!Can("Administration.Manage")||!Can("Administration.RecoveryCopy"))throw new UnauthorizedAccessException();
   var path=LocalStoragePath.FilePath(Path.Combine(root,candidate.FileName),mustExist:true,rejectSidecars:true);
   var companion=LocalStoragePath.FilePath(path+".workflow.json",mustExist:true,rejectSidecars:true);
   if(!WorkspaceConfidentiality.HasRestrictedFileAcl(path)||new FileInfo(path).Length!=candidate.Bytes)throw new ArgumentException("Old backup requires review; cleanup stopped.");
   _=ReadManagedWorkflowBundle(path,candidate);
   if(ReadManagedBackupSchedule().Revision!=policy.Revision)throw new ArgumentException("Backup schedule changed; cleanup stopped.");
   RecordBackupRetirement(candidate,false);
   // Only our exact, verified automatic filenames are ever removed. Intent
   // precedes deletion so an interruption cannot quietly erase history.
   if(!Can("Administration.Manage")||!Can("Administration.RecoveryCopy")||CurrentManagedBackupRoot()!=root)throw new UnauthorizedAccessException();
   File.Delete(LocalStoragePath.FilePath(path,mustExist:true,rejectSidecars:true));
   File.Delete(LocalStoragePath.FilePath(companion,mustExist:true,rejectSidecars:true));
   if(File.Exists(path)||File.Exists(companion))throw new InvalidOperationException("Backup retirement requires review.");
   RecordBackupRetirement(candidate,true);
  }
 }
}
