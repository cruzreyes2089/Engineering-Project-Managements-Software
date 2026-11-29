using System.Text.Json;
using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed record LeaveRequestInput(Guid Key,string Category,DateOnly Start,DateOnly End,int? PartialMinutes);
public sealed record EmployeeLeaveRequest(long Id,long EmployeeId,LeaveRequestInput Input,string State,string DecisionNote,int? EstimatedMinutes)
{
 public decimal? EstimatedHours=>EstimatedMinutes/60m;
}
public sealed partial class LocalPractice
{
 public static IReadOnlyList<string> LeaveRequestCategories{get;}=Array.AsReadOnly(new[]{"Vacation","Sick leave","Personal time","Unpaid leave","Bereavement","Jury duty","Other leave"});
 const string LeaveRequestPrefix="LeaveRequest:",LeaveDecisionPrefix="LeaveDecision:";
 sealed record LeaveRequestEvidence(LeaveRequestInput Input,int? EstimatedMinutes);
 sealed record LeaveDecisionEvidence(long RequestId,string State,string Note);
 static void ValidateLeaveRequest(LeaveRequestInput input)
 {
  ArgumentNullException.ThrowIfNull(input);
  if(input.Key==Guid.Empty||!LeaveRequestCategories.Contains(input.Category)||input.Start.Year<1900||input.End<input.Start||input.End.DayNumber-input.Start.DayNumber>=366||input.PartialMinutes is <1 or >1440||(input.PartialMinutes.HasValue&&input.Start!=input.End))throw new ArgumentException("Choose valid leave dates and category. Partial-day requests use one date and 1–1440 minutes.");
 }
 private IReadOnlyList<EmployeeLeaveRequest> ReadLeaveRequests(SqliteConnection c,SqliteTransaction t,long employee)
 {
  using var q=Command(c,t,"SELECT id,action FROM audit_events WHERE entity='Employee' AND entity_id=$e AND (action LIKE 'LeaveRequest:%' OR action LIKE 'LeaveDecision:%') ORDER BY id LIMIT 4001",("$e",employee));
  using var r=q.ExecuteReader();var requests=new Dictionary<long,EmployeeLeaveRequest>();var keys=new HashSet<Guid>();int events=0;
  while(r.Read())
  {
   if(++events>4000)throw new ArgumentException("Leave request history exceeds review limit.");
   var id=r.GetInt64(0);var action=r.GetString(1);if(action.Length>4096)throw new ArgumentException("Invalid leave history.");
   if(action.StartsWith(LeaveRequestPrefix,StringComparison.Ordinal))
   {
    var e=JsonSerializer.Deserialize<LeaveRequestEvidence>(action[LeaveRequestPrefix.Length..])??throw new ArgumentException("Invalid leave request.");
    ValidateLeaveRequest(e.Input);
    if(!keys.Add(e.Input.Key)||e.EstimatedMinutes is <0 or >527040)throw new ArgumentException("Invalid leave request evidence.");
    requests.Add(id,new(id,employee,e.Input,"Pending","",e.EstimatedMinutes));
   }
   else
   {
    var e=JsonSerializer.Deserialize<LeaveDecisionEvidence>(action[LeaveDecisionPrefix.Length..])??throw new ArgumentException("Invalid leave decision.");
    if(!requests.TryGetValue(e.RequestId,out var prior)||prior.State!="Pending"||e.State is not ("Acknowledged" or "Withdrawn")||string.IsNullOrWhiteSpace(e.Note))throw new ArgumentException("Invalid leave decision history.");
    requests[e.RequestId]=prior with{State=e.State,DecisionNote=e.Note};
   }
  }
  return Array.AsReadOnly(requests.Values.OrderByDescending(x=>x.Id).ToArray());
 }
 public IReadOnlyList<EmployeeLeaveRequest> ReadMyLeaveRequests()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);return ReadLeaveRequests(c,t,OwnEmployee(c,t));
 }
 public IReadOnlyList<EmployeeLeaveRequest> ReadEmployeeLeaveRequests(long employee)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireAdministration(c,t);Require(c,t,"Employees.View");return ReadLeaveRequests(c,t,employee);
 }
 public long RequestMyLeave(LeaveRequestInput input)
 {
  ValidateLeaveRequest(input);
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var employee=OwnEmployee(c,t);var actor=Require(c,t,"Work.Own");
  var prior=ReadLeaveRequests(c,t,employee);var existing=prior.SingleOrDefault(x=>x.Input.Key==input.Key);
  if(existing!=null){if(existing.Input!=input)throw new ArgumentException("Request operation conflict.");return existing.Id;}
  if(prior.Count>=2000)throw new ArgumentException("Leave history requires administrative review.");
  // Unknown schedule, overlap, past notice and off-day requests are not denials.
  // No medical details, entitlement or automatic balance deduction.
  var schedule=new EmployeeScheduleHistory(ReadScheduleAssignments(c,t,employee).Select(x=>new EffectiveWorkSchedule(x.EffectiveOn,x.ToSchedule())));
  var partial=input.PartialMinutes.HasValue?new Dictionary<DateOnly,int>{{input.Start,input.PartialMinutes.Value}}:null;
  var preview=LeavePlanning.Preview(schedule,input.Start,input.End,partial);
  Audit(c,t,actor,LeaveRequestPrefix+JsonSerializer.Serialize(new LeaveRequestEvidence(input,preview.TotalRequestedMinutes)),"Employee",employee);
  var id=Last(c,t);t.Commit();return id;
 }
 public void WithdrawMyLeaveRequest(long request)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var employee=OwnEmployee(c,t);var actor=Require(c,t,"Work.Own");
  if(!ReadLeaveRequests(c,t,employee).Any(x=>x.Id==request&&x.State=="Pending"))throw new ArgumentException("Select your pending request.");
  Audit(c,t,actor,LeaveDecisionPrefix+JsonSerializer.Serialize(new LeaveDecisionEvidence(request,"Withdrawn","Withdrawn by employee")),"Employee",employee);t.Commit();
 }
 public void AcknowledgeEmployeeLeave(long employee,long request,string note)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);Require(c,t,"Employees.View");Require(c,t,"Employees.Edit");
  if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM employees WHERE id=$e AND (user_id IS NULL OR user_id!=$a)",("$e",employee),("$a",actor)))!=1)throw new UnauthorizedAccessException("Independent employee review required.");
  if(!ReadLeaveRequests(c,t,employee).Any(x=>x.Id==request&&x.State=="Pending"))throw new ArgumentException("Select a pending request.");
  var reason=Validation.Text(note,1000,"Acknowledgment comments (no medical details)",true);
  Audit(c,t,actor,LeaveDecisionPrefix+JsonSerializer.Serialize(new LeaveDecisionEvidence(request,"Acknowledged",reason)),"Employee",employee);t.Commit();
 }
}
