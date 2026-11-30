using System.Text.Json;
using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed record LeaveRequestInput(Guid Key,string Category,DateOnly Start,DateOnly End,int? PartialMinutes,string? Reason=null);
public sealed record EmployeeLeaveRequest(long Id,long EmployeeId,LeaveRequestInput Input,string State,string DecisionNote,int? EstimatedMinutes)
{
 public decimal? EstimatedHours=>EstimatedMinutes/60m;
 public string PayReview{get;init;}="Needs review";
 public string ProtectionReview{get;init;}="Needs review";
 public int ReviewRevision{get;init;}
 public string ReviewNote{get;init;}="";
 public string TimesheetStatus{get;init;}="Not approved";
}
public sealed partial class LocalPractice
{
 public static IReadOnlyList<string> LeaveRequestCategories{get;}=Array.AsReadOnly(new[]{"Vacation","Sick leave","Unpaid leave"});
 // Retain historical request categories without permitting new requests in them.
 static readonly string[] LegacyLeaveCategories={"Personal time","Bereavement","Jury duty","Other leave"};
 public const int LeaveReasonMaxLength=300;
 public static IReadOnlyList<string> LeavePayReviewChoices{get;}=Array.AsReadOnly(new[]{"Needs review","Paid","Unpaid","Mixed"});
 public static IReadOnlyList<string> LeaveProtectionReviewChoices{get;}=Array.AsReadOnly(new[]{"Needs review","Protected","Not protected"});
 const string LeaveRequestPrefix="LeaveRequest:",LeaveDecisionPrefix="LeaveDecision:",LeaveReviewPrefix="LeaveReview:";
 sealed record LeaveRequestEvidence(LeaveRequestInput Input,int? EstimatedMinutes);
 sealed record LeaveDecisionEvidence(long RequestId,string State,string Note);
 sealed record LeaveReviewEvidence(long RequestId,int Revision,string Pay,string Protection,string Note);
 static void ValidateLeaveRequest(LeaveRequestInput input,bool historical=false)
 {
  ArgumentNullException.ThrowIfNull(input);
  if(input.Reason!=null&&(input.Reason.Length>LeaveReasonMaxLength||input.Reason.Any(char.IsControl)))throw new ArgumentException("Enter a brief reason (up to 300 characters) without control characters, or leave it blank.");
  if(input.Key==Guid.Empty||(!LeaveRequestCategories.Contains(input.Category)&&!(historical&&LegacyLeaveCategories.Contains(input.Category)))||input.Start.Year<1900||input.End<input.Start||input.End.DayNumber-input.Start.DayNumber>=366||input.PartialMinutes is <1 or >1440||(input.PartialMinutes.HasValue&&input.Start!=input.End))throw new ArgumentException("Choose valid leave dates and category. Partial-day requests use one date and 1–1440 minutes.");
 }
 private IReadOnlyList<EmployeeLeaveRequest> ReadLeaveRequests(SqliteConnection c,SqliteTransaction t,long employee)
 {
  using var q=Command(c,t,"SELECT id,action FROM audit_events WHERE entity='Employee' AND entity_id=$e AND (action LIKE 'LeaveRequest:%' OR action LIKE 'LeaveDecision:%' OR action LIKE 'LeaveReview:%') ORDER BY id LIMIT 4001",("$e",employee));
  using var r=q.ExecuteReader();var requests=new Dictionary<long,EmployeeLeaveRequest>();var keys=new HashSet<Guid>();int events=0;
  while(r.Read())
  {
   if(++events>4000)throw new ArgumentException("Leave request history exceeds review limit.");
   var id=r.GetInt64(0);var action=r.GetString(1);if(action.Length>4096)throw new ArgumentException("Invalid leave history.");
   if(action.StartsWith(LeaveRequestPrefix,StringComparison.Ordinal))
   {
    var e=JsonSerializer.Deserialize<LeaveRequestEvidence>(action[LeaveRequestPrefix.Length..])??throw new ArgumentException("Invalid leave request.");
    ValidateLeaveRequest(e.Input,true);
    if(!keys.Add(e.Input.Key)||e.EstimatedMinutes is <0 or >527040)throw new ArgumentException("Invalid leave request evidence.");
    requests.Add(id,new(id,employee,e.Input,"Pending","",e.EstimatedMinutes));
   }
   else if(action.StartsWith(LeaveReviewPrefix,StringComparison.Ordinal))
   {
    var e=JsonSerializer.Deserialize<LeaveReviewEvidence>(action[LeaveReviewPrefix.Length..])??throw new ArgumentException("Invalid leave review.");
    if(!requests.TryGetValue(e.RequestId,out var prior)||prior.State!="Acknowledged"||e.Revision!=prior.ReviewRevision+1||!LeavePayReviewChoices.Contains(e.Pay)||!LeaveProtectionReviewChoices.Contains(e.Protection)||string.IsNullOrWhiteSpace(e.Note))throw new ArgumentException("Invalid leave review history.");
    requests[e.RequestId]=prior with{PayReview=e.Pay,ProtectionReview=e.Protection,ReviewRevision=e.Revision,ReviewNote=e.Note};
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
  using var c=Open();using var t=c.BeginTransaction(deferred:true);return ReadLeaveRequestsWithPlanStatus(c,t,OwnEmployee(c,t));
 }
 public IReadOnlyList<EmployeeLeaveRequest> ReadEmployeeLeaveRequests(long employee)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireAdministration(c,t);Require(c,t,"Employees.View");return ReadLeaveRequestsWithPlanStatus(c,t,employee);
 }
 public long RequestMyLeave(LeaveRequestInput input)
 {
  ArgumentNullException.ThrowIfNull(input);
  input=input with{Reason=string.IsNullOrWhiteSpace(input.Reason)?null:input.Reason.Trim()};
  ValidateLeaveRequest(input,true);
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var employee=OwnEmployee(c,t);var actor=Require(c,t,"Work.Own");
  var prior=ReadLeaveRequests(c,t,employee);var existing=prior.SingleOrDefault(x=>x.Input.Key==input.Key);
  if(existing!=null){if(existing.Input!=input)throw new ArgumentException("Request operation conflict.");return existing.Id;}
  ValidateLeaveRequest(input);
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
 // Human administrative review only. This is not a legal rules engine, leave
 // authorization, denial, balance adjustment, or payroll transaction.
 public void RecordEmployeeLeaveReview(long employee,long request,int expectedRevision,string pay,string protection,string note)
 {
  if(!LeavePayReviewChoices.Contains(pay)||!LeaveProtectionReviewChoices.Contains(protection))throw new ArgumentException("Select valid review classifications.");
  var reason=Validation.Text(note,1000,"Review basis (no medical details)",true);
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);Require(c,t,"Employees.View");Require(c,t,"Employees.Edit");
  if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM employees WHERE id=$e AND (user_id IS NULL OR user_id!=$a)",("$e",employee),("$a",actor)))!=1)throw new UnauthorizedAccessException("Independent employee review required.");
  var prior=ReadLeaveRequests(c,t,employee).SingleOrDefault(x=>x.Id==request&&x.State=="Acknowledged")??throw new ArgumentException("Acknowledge the request first.");
  if(prior.ReviewRevision!=expectedRevision||expectedRevision>=1000)throw new ArgumentException("Leave review changed. Refresh before recording a decision.");
  Audit(c,t,actor,LeaveReviewPrefix+JsonSerializer.Serialize(new LeaveReviewEvidence(request,expectedRevision+1,pay,protection,reason)),"Employee",employee);
  t.Commit();
 }

 private IReadOnlyList<EmployeeLeaveRequest> ReadLeaveRequestsWithPlanStatus(SqliteConnection c,SqliteTransaction t,long employee)
 {
  var requests=ReadLeaveRequests(c,t,employee);var plans=ReadApprovedLeavePlans(c,t,employee,requests);
  return Array.AsReadOnly(requests.Select(x=>x with{TimesheetStatus=plans.TryGetValue(x.Id,out var plan)?plan.CancelledFrom.HasValue?$"Cancelled from {plan.CancelledFrom:yyyy-MM-dd}":plan.ReviewRevision==x.ReviewRevision?"Approved":"Review changed":x.State=="Withdrawn"?"Withdrawn":"Not approved"}).ToArray());
 }

}
