using System.Text.Json;
using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed record ScheduleRequestInput(Guid Key,DateOnly EffectiveOn,DateOnly CycleMonday,int[] DailyMinutes);
public sealed record ScheduleChangeRequest(long Id,long EmployeeId,int BaseRevision,ScheduleRequestInput Input,string State,string DecisionNote);
public sealed partial class LocalPractice
{
 const string ScheduleRequestPrefix="ScheduleRequest:",ScheduleDecisionPrefix="ScheduleDecision:";
 sealed record ScheduleRequestEvidence(int BaseRevision,ScheduleRequestInput Input);
 sealed record ScheduleDecisionEvidence(long RequestId,string State,string Note);
 private IReadOnlyList<ScheduleChangeRequest> ReadScheduleRequests(SqliteConnection c,SqliteTransaction t,long employee)
 {
  using var q=Command(c,t,"SELECT id,action FROM audit_events WHERE entity='Employee' AND entity_id=$e AND (action LIKE 'ScheduleRequest:%' OR action LIKE 'ScheduleDecision:%') ORDER BY id LIMIT 2001",("$e",employee));
  using var r=q.ExecuteReader();var requests=new Dictionary<long,ScheduleChangeRequest>();var keys=new HashSet<Guid>();int events=0;
  while(r.Read())
  {
   if(++events>2000)throw new ArgumentException("Schedule request history exceeds review limit.");
   var id=r.GetInt64(0);var action=r.GetString(1);if(action.Length>4096)throw new ArgumentException("Schedule request history invalid.");
   if(action.StartsWith(ScheduleRequestPrefix,StringComparison.Ordinal))
   {
    var e=JsonSerializer.Deserialize<ScheduleRequestEvidence>(action[ScheduleRequestPrefix.Length..])??throw new ArgumentException("Invalid schedule request.");
    if(e.Input==null||e.BaseRevision<0||e.Input.Key==Guid.Empty||!keys.Add(e.Input.Key)||e.Input.EffectiveOn.Year<1900||e.Input.CycleMonday>e.Input.EffectiveOn)throw new ArgumentException("Invalid schedule request evidence.");
    _=new RecurringWorkSchedule(e.Input.CycleMonday,e.Input.DailyMinutes);
    requests.Add(id,new(id,employee,e.BaseRevision,e.Input,"Pending",""));
   }
   else
   {
    var e=JsonSerializer.Deserialize<ScheduleDecisionEvidence>(action[ScheduleDecisionPrefix.Length..])??throw new ArgumentException("Invalid schedule decision.");
    if(!requests.TryGetValue(e.RequestId,out var prior)||prior.State!="Pending"||e.State is not ("Approved" or "Declined" or "Withdrawn")||string.IsNullOrWhiteSpace(e.Note))throw new ArgumentException("Invalid schedule decision history.");
    requests[e.RequestId]=prior with{State=e.State,DecisionNote=e.Note};
   }
  }
  return Array.AsReadOnly(requests.Values.OrderByDescending(x=>x.Id).ToArray());
 }
 public IReadOnlyList<ScheduleChangeRequest> ReadMyScheduleRequests()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);return ReadScheduleRequests(c,t,OwnEmployee(c,t));
 }
 public IReadOnlyList<ScheduleChangeRequest> ReadEmployeeScheduleRequests(long employee)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireAdministration(c,t);Require(c,t,"Employees.View");return ReadScheduleRequests(c,t,employee);
 }
 public long RequestMyScheduleChange(ScheduleRequestInput input)
 {
  ArgumentNullException.ThrowIfNull(input);
  var schedule=new RecurringWorkSchedule(input.CycleMonday,input.DailyMinutes);
  input=input with{DailyMinutes=schedule.DailyMinutes.ToArray()};
  if(input.Key==Guid.Empty||input.EffectiveOn<DateOnly.FromDateTime(DateTime.Today)||input.CycleMonday>input.EffectiveOn)throw new ArgumentException("Choose a valid current or future effective date.");
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var employee=OwnEmployee(c,t);var actor=Require(c,t,"Work.Own");
  var history=ReadScheduleRequests(c,t,employee);
  var existing=history.SingleOrDefault(x=>x.Input.Key==input.Key);
  if(existing!=null)
  {
   if(existing.Input.EffectiveOn!=input.EffectiveOn||existing.Input.CycleMonday!=input.CycleMonday||!existing.Input.DailyMinutes.SequenceEqual(input.DailyMinutes))throw new ArgumentException("Request operation conflict.");
   return existing.Id;
  }
  if(history.Count>=1000||history.Any(x=>x.State=="Pending"))throw new ArgumentException("Resolve or withdraw your pending request before submitting another.");
  var prior=ReadScheduleAssignments(c,t,employee);
  if(prior.Count>0&&input.EffectiveOn<=prior[^1].EffectiveOn)throw new ArgumentException("Requested date must follow the latest assigned schedule.");
  Audit(c,t,actor,ScheduleRequestPrefix+JsonSerializer.Serialize(new ScheduleRequestEvidence(prior.Count,input)),"Employee",employee);
  var id=Last(c,t);t.Commit();return id;
 }
 public void WithdrawMyScheduleRequest(long request)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var employee=OwnEmployee(c,t);var actor=Require(c,t,"Work.Own");
  if(!ReadScheduleRequests(c,t,employee).Any(x=>x.Id==request&&x.State=="Pending"))throw new ArgumentException("Select your pending request.");
  Audit(c,t,actor,ScheduleDecisionPrefix+JsonSerializer.Serialize(new ScheduleDecisionEvidence(request,"Withdrawn","Withdrawn by employee")),"Employee",employee);t.Commit();
 }
 public void DecideEmployeeScheduleRequest(long employee,long request,bool approve,string note)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);Require(c,t,"Employees.View");Require(c,t,"Employees.Edit");
  if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM employees WHERE id=$e AND active=1 AND (user_id IS NULL OR user_id!=$a)",("$e",employee),("$a",actor)))!=1)throw new UnauthorizedAccessException("Independent active employee review required.");
  var pending=ReadScheduleRequests(c,t,employee).SingleOrDefault(x=>x.Id==request&&x.State=="Pending")??throw new ArgumentException("Request no longer pending.");
  var reason=Validation.Text(note,1000,"Decision comments",true);
  if(approve)AssignEmployeeScheduleCore(c,t,actor,employee,pending.BaseRevision,pending.Input.EffectiveOn,new RecurringWorkSchedule(pending.Input.CycleMonday,pending.Input.DailyMinutes));
  Audit(c,t,actor,ScheduleDecisionPrefix+JsonSerializer.Serialize(new ScheduleDecisionEvidence(request,approve?"Approved":"Declined",reason)),"Employee",employee);t.Commit();
 }
}
