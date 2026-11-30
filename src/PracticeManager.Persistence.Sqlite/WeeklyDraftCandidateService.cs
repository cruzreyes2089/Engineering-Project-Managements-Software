using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed record WeeklyDraftSnapshot(int Revision,WeeklyTimeBatch Batch);
public sealed partial class LocalPractice
{
 // Capability check is not a release gate. All writes recheck schema and ownership.
 public bool SupportsPersistentWeeklyDrafts
 {
  get
  {
   using var c=Open();using var t=c.BeginTransaction(deferred:true);
   if((productionFixtureLayout!=null&&!qualifiedSchema54)||Convert.ToInt64(Scalar(c,t,"PRAGMA user_version"))!=54)return false;
   RequireWeeklyDraftCandidate(c,t);return true;
  }
 }
 void RequireWeeklyDraftCandidate(SqliteConnection c,SqliteTransaction t)
 {
  if((productionFixtureLayout!=null&&!qualifiedSchema54)||Convert.ToInt64(Scalar(c,t,"PRAGMA application_id"))!=(qualifiedSchema54?ProductionWorkspaceIdentityCandidate.ApplicationId:0)||Convert.ToInt64(Scalar(c,t,"PRAGMA user_version"))!=54)throw new UnauthorizedAccessException("Isolated schema-54 rehearsal required.");
  DirectExpenseMigrationCandidate.Verify(c,t,qualifiedSchema54?ProductionWorkspaceIdentityCandidate.ApplicationId:0);
 }
 static void ValidateDraftWeek(DateOnly monday)
 {
  if(monday.Year<1900||monday.DayOfWeek!=DayOfWeek.Monday||monday.DayNumber>DateOnly.MaxValue.DayNumber-6)throw new ArgumentException("Select a valid Monday-through-Sunday week.");
 }
 static WeeklyTimeBatch FreezeWeeklyDraft(WeeklyTimeBatch batch)
 {
  ArgumentNullException.ThrowIfNull(batch);ValidateDraftWeek(batch.Monday);
  if(batch.Project==null||batch.Office==null)throw new ArgumentException("Draft rows required.");
  var project=batch.Project.Take(501).ToArray();var office=batch.Office.Take(501).ToArray();
  if(project.Length+office.Length>500||project.Any(x=>x==null)||office.Any(x=>x==null))throw new ArgumentException("Draft row limit exceeded.");
  var end=batch.Monday.AddDays(6);
  bool DateValid(DateOnly date)=>date>=batch.Monday&&date<=end;
  bool TextValid(string? value,int max)=>value!=null&&value.Length<=max&&!string.IsNullOrWhiteSpace(value);
  if(project.Any(x=>x.AccessId<=0||!TextValid(x.Activity,200)||!TextValid(x.Description,1000))||office.Any(x=>!OverheadCategories.Contains(x.Category)||!TextValid(x.Description,1000)))throw new ArgumentException("Draft project, activity, office category or description invalid.");
  var rows=project.Select(x=>(x.OperationKey,x.Date,x.Minutes)).Concat(office.Select(x=>(x.OperationKey,x.Date,x.Minutes))).ToArray();
  if(rows.Any(x=>x.OperationKey==Guid.Empty||!DateValid(x.Date)||x.Minutes is <1 or >1440)||rows.Select(x=>x.OperationKey).Distinct().Count()!=rows.Length||rows.GroupBy(x=>x.Date).Any(g=>g.Sum(x=>x.Minutes)>1440))throw new ArgumentException("Invalid draft date, duration or operation key.");
  return new(batch.Monday,Array.AsReadOnly(project),Array.AsReadOnly(office));
 }
 public WeeklyDraftSnapshot ReadMyWeeklyDraftCandidate(DateOnly monday)
 {
  ValidateDraftWeek(monday);
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireWeeklyDraftCandidate(c,t);var employee=OwnEmployee(c,t);
  return ReadWeeklyDraft(c,t,employee,monday);
 }
 private WeeklyDraftSnapshot ReadWeeklyDraft(SqliteConnection c,SqliteTransaction t,long employee,DateOnly monday)
 {
  using var q=Command(c,t,"SELECT revision,payload FROM weekly_time_drafts WHERE employee_id=$e AND week_monday=$m",("$e",employee),("$m",PlanDate(monday)));
  using var row=q.ExecuteReader();
  if(!row.Read())return new(0,new(monday,Array.Empty<DirectTimeInput>(),Array.Empty<OverheadTimeInput>()));
  var batch=FreezeWeeklyDraft(JsonSerializer.Deserialize<WeeklyTimeBatch>(row.GetString(1))??throw new ArgumentException("Invalid saved draft."));
  if(batch.Monday!=monday)throw new ArgumentException("Draft week mismatch.");
  return new(row.GetInt32(0),batch);
 }
 public int SaveMyWeeklyDraftCandidate(int expectedRevision,WeeklyTimeBatch batch)
 {
  batch=FreezeWeeklyDraft(batch);
  if(expectedRevision<0||expectedRevision==int.MaxValue)throw new ArgumentException("Invalid draft revision.");
  var payload=JsonSerializer.Serialize(batch);
  if(Encoding.UTF8.GetByteCount(payload)>2097152)throw new ArgumentException("Draft size exceeded.");
  using var c=Open();using var t=c.BeginTransaction(deferred:false);RequireWeeklyDraftCandidate(c,t);var employee=OwnEmployee(c,t);var actor=Require(c,t,"Work.Own");
  var monday=PlanDate(batch.Monday);
  foreach(var key in batch.Project.Select(x=>x.OperationKey).Concat(batch.Office.Select(x=>x.OperationKey)))
   if(Scalar(c,t,"SELECT id FROM work_submissions WHERE operation_key=$k UNION ALL SELECT id FROM overhead_time WHERE operation_key=$k",("$k",key.ToString("D")))!=null)throw new ArgumentException("A draft entry already exists as submitted time; review the ledger.");
  var current=Convert.ToInt32(Scalar(c,t,"SELECT coalesce((SELECT revision FROM weekly_time_drafts WHERE employee_id=$e AND week_monday=$m),0)",("$e",employee),("$m",monday)));
  if(current!=expectedRevision)throw new ArgumentException("Draft changed. Reload before saving.");
  var revision=current+1;
  if(current==0)Exec(c,t,"INSERT INTO weekly_time_drafts(employee_id,week_monday,revision,payload,actor_id,recorded_utc) VALUES($e,$m,$r,$p,$a,$u)",("$e",employee),("$m",monday),("$r",revision),("$p",payload),("$a",actor),("$u",UtcNow()));
  else if(Exec(c,t,"UPDATE weekly_time_drafts SET revision=$r,payload=$p,actor_id=$a,recorded_utc=$u WHERE employee_id=$e AND week_monday=$m AND revision=$old",("$r",revision),("$p",payload),("$a",actor),("$u",UtcNow()),("$e",employee),("$m",monday),("$old",current))!=1)throw new ArgumentException("Draft changed.");
  Audit(c,t,actor,"SaveWeeklyTimeDraft","Employee",employee);t.Commit();return revision;
 }
 // The selected saved revision, its actual-work rows and clearing the draft
 // commit together. A stale or uncertain caller must reload the saved state.
 public WeeklyTimeBatchResult SubmitMyWeeklyDraftCandidate(DateOnly monday,int expectedRevision)
 {
  ValidateDraftWeek(monday);
  if(expectedRevision<1||expectedRevision==int.MaxValue)throw new ArgumentException("Select a saved draft revision.");
  using var c=Open();using var t=c.BeginTransaction(deferred:false);RequireWeeklyDraftCandidate(c,t);
  var employee=OwnEmployee(c,t);var actor=Require(c,t,"Work.Own");
  var current=ReadWeeklyDraft(c,t,employee,monday);
  if(current.Revision!=expectedRevision)throw new ArgumentException("Draft changed or was already submitted. Reload before retrying.");
  var batch=current.Batch;
  if(batch.Project.Count+batch.Office.Count==0)throw new ArgumentException("No draft hours to submit.");
  // Reject entries that escaped into the ledger separately. Never silently
  // count a previous standalone submission as part of this saved draft.
  foreach(var key in batch.Project.Select(x=>x.OperationKey).Concat(batch.Office.Select(x=>x.OperationKey)))
   if(Scalar(c,t,"SELECT id FROM work_submissions WHERE operation_key=$k UNION ALL SELECT id FROM overhead_time WHERE operation_key=$k",("$k",key.ToString("D")))!=null)
    throw new ArgumentException("A draft entry was already submitted separately. Review saved time.");
  var project=batch.Project.Select(x=>SubmitDirectTimeCandidateCore(c,t,employee,actor,x,null)).ToArray();
  var office=batch.Office.Select(x=>SubmitOverheadCore(c,t,employee,actor,x,null,false)).ToArray();
  var cleared=JsonSerializer.Serialize(new WeeklyTimeBatch(monday,Array.Empty<DirectTimeInput>(),Array.Empty<OverheadTimeInput>()));
  if(Exec(c,t,"UPDATE weekly_time_drafts SET revision=revision+1,payload=$p,actor_id=$a,recorded_utc=$u WHERE employee_id=$e AND week_monday=$m AND revision=$r",("$p",cleared),("$a",actor),("$u",UtcNow()),("$e",employee),("$m",PlanDate(monday)),("$r",expectedRevision))!=1)throw new ArgumentException("Draft changed.");
  Audit(c,t,actor,"SubmitWeeklyTimeDraft","Employee",employee);t.Commit();
  return new(Array.AsReadOnly(project),Array.AsReadOnly(office));
 }

}
