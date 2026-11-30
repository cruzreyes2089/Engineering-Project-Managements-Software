using System.Text.Json;
using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed record ApprovedLeaveDay(DateOnly Date,int PaidMinutes,int UnpaidMinutes);
public sealed record ApprovedLeavePlan(long RequestId,int Revision,int ReviewRevision,ApprovedLeaveDay[] Days,DateOnly? CancelledFrom=null,string? CancellationNote=null);
public sealed record TimesheetLeaveDay(long RequestId,DateOnly Date,string Category,int PaidMinutes,int UnpaidMinutes,string Status,bool ReviewChanged);
public sealed partial class LocalPractice
{
 const string LeavePlanPrefix="LeaveTimesheetPlan:";
 private IReadOnlyDictionary<long,ApprovedLeavePlan> ReadApprovedLeavePlans(SqliteConnection c,SqliteTransaction t,long employee,IReadOnlyList<EmployeeLeaveRequest> requests)
 {
  var byId=requests.ToDictionary(x=>x.Id);var plans=new Dictionary<long,ApprovedLeavePlan>();
  using var q=Command(c,t,"SELECT action FROM audit_events WHERE entity='Employee' AND entity_id=$e AND action LIKE 'LeaveTimesheetPlan:%' ORDER BY id LIMIT 4001",("$e",employee));
  using var r=q.ExecuteReader();int count=0;
  while(r.Read())
  {
   if(++count>4000)throw new ArgumentException("Leave approval history requires review.");
   var action=r.GetString(0);if(action.Length>50000)throw new ArgumentException("Invalid leave approval history.");
   var plan=JsonSerializer.Deserialize<ApprovedLeavePlan>(action[LeavePlanPrefix.Length..])??throw new ArgumentException("Invalid leave approval.");
   if(!byId.TryGetValue(plan.RequestId,out var request)||request.State!="Acknowledged"||plan.ReviewRevision<1||plan.ReviewRevision>request.ReviewRevision||plan.Revision!=(plans.GetValueOrDefault(plan.RequestId)?.Revision??0)+1||plan.Days==null||plan.Days.Length>366||plan.Days.Length==0||plan.Days.Any(x=>x==null||x.Date<request.Input.Start||x.Date>request.Input.End||x.PaidMinutes is <0 or >1440||x.UnpaidMinutes is <0 or >1440||x.PaidMinutes+x.UnpaidMinutes>1440)||plan.Days.Select(x=>x.Date).Distinct().Count()!=plan.Days.Length)
    throw new ArgumentException("Invalid leave approval revision.");
   if(plan.CancelledFrom is DateOnly cutoff&&(cutoff<request.Input.Start||cutoff>request.Input.End||string.IsNullOrWhiteSpace(plan.CancellationNote)||plan.Days.Any(d=>d.Date>=cutoff&&(d.PaidMinutes!=0||d.UnpaidMinutes!=0))))throw new ArgumentException("Invalid leave cancellation evidence.");
   if(plans.TryGetValue(plan.RequestId,out var earlier)&&earlier.CancelledFrom.HasValue&&!plan.CancelledFrom.HasValue)throw new ArgumentException("Cancelled leave cannot be reinstated implicitly.");
   plans[plan.RequestId]=plan;
  }
  return plans;
 }
 public ApprovedLeavePlan ApproveEmployeeLeaveForTimesheet(long employee,long requestId,int expectedReview,int expectedPlanRevision)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);Require(c,t,"Employees.View");Require(c,t,"Employees.Edit");
  if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM employees WHERE id=$e AND (user_id IS NULL OR user_id!=$a)",("$e",employee),("$a",actor)))!=1)throw new UnauthorizedAccessException("Independent employee review required.");
  var plan=ApproveEmployeeLeaveCore(c,t,actor,employee,requestId,expectedReview,expectedPlanRevision);t.Commit();return plan;
 }
 // The request review can be completed immediately, independent of weekly review.
 public ApprovedLeavePlan ReviewAndApproveEmployeeLeave(long employee,long requestId,string expectedState,int expectedReview,int expectedPlanRevision,string pay,string protection,string note)
 {
  if(pay is not ("Paid" or "Unpaid")||protection is not ("Protected" or "Not protected"))throw new ArgumentException("Confirm pay and protection treatment; mixed or unresolved cases require individual review.");
  var reason=Validation.Text(note,1000,"Review comments (no medical details)",true);
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);Require(c,t,"Employees.View");Require(c,t,"Employees.Edit");
  if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM employees WHERE id=$e AND (user_id IS NULL OR user_id!=$a)",("$e",employee),("$a",actor)))!=1)throw new UnauthorizedAccessException("Independent employee review required.");
  var requests=ReadLeaveRequests(c,t,employee);
  var request=requests.SingleOrDefault(x=>x.Id==requestId)??throw new ArgumentException("Request unavailable.");
  var plans=ReadApprovedLeavePlans(c,t,employee,requests);
  if(request.State!=expectedState||request.State is not ("Pending" or "Acknowledged")||request.ReviewRevision!=expectedReview||expectedReview<0||expectedReview>=1000||(plans.GetValueOrDefault(requestId)?.Revision??0)!=expectedPlanRevision)throw new ArgumentException("Request changed. Refresh before reviewing.");
  if(request.State=="Pending")Audit(c,t,actor,LeaveDecisionPrefix+JsonSerializer.Serialize(new LeaveDecisionEvidence(requestId,"Acknowledged",reason)),"Employee",employee);
  Audit(c,t,actor,LeaveReviewPrefix+JsonSerializer.Serialize(new LeaveReviewEvidence(requestId,expectedReview+1,pay,protection,reason)),"Employee",employee);
  var result=ApproveEmployeeLeaveCore(c,t,actor,employee,requestId,expectedReview+1,expectedPlanRevision);
  t.Commit();return result;
 }
 private ApprovedLeavePlan ApproveEmployeeLeaveCore(SqliteConnection c,SqliteTransaction t,long actor,long employee,long requestId,int expectedReview,int expectedPlanRevision)
 {
  var requests=ReadLeaveRequests(c,t,employee);
  var request=requests.SingleOrDefault(x=>x.Id==requestId&&x.State=="Acknowledged")??throw new ArgumentException("Acknowledge the request first.");
  if(request.ReviewRevision!=expectedReview||expectedReview<1||request.PayReview is not ("Paid" or "Unpaid")||request.ProtectionReview=="Needs review")throw new ArgumentException("Complete pay and protection review first. Mixed pay requires individual actual leave recording.");
  var plans=ReadApprovedLeavePlans(c,t,employee,requests);var prior=plans.GetValueOrDefault(requestId);
  if((prior?.Revision??0)!=expectedPlanRevision||expectedPlanRevision>=1000)throw new ArgumentException("Leave approval changed. Refresh.");
  if(prior?.CancelledFrom!=null)throw new ArgumentException("Cancelled leave cannot be reinstated. Create a new request for future dates.");
  if(prior!=null&&prior.ReviewRevision==expectedReview)return prior;
  var schedule=new EmployeeScheduleHistory(ReadScheduleAssignments(c,t,employee).Select(x=>new EffectiveWorkSchedule(x.EffectiveOn,x.ToSchedule())));
  var partial=request.Input.PartialMinutes.HasValue?new Dictionary<DateOnly,int>{{request.Input.Start,request.Input.PartialMinutes.Value}}:null;
  var preview=LeavePlanning.Preview(schedule,request.Input.Start,request.Input.End,partial);
  if(preview.Days.Any(x=>!x.RequestedMinutes.HasValue))throw new ArgumentException("Schedule unavailable for some dates. Record actual leave individually or resolve the schedule. This does not deny leave.");
  var days=preview.Days.Select(x=>new ApprovedLeaveDay(x.Date,request.PayReview=="Paid"?x.RequestedMinutes!.Value:0,request.PayReview=="Unpaid"?x.RequestedMinutes!.Value:0)).ToArray();
  var actual=ReadLeaveUsage(c,t,employee);
  var corrected=actual.Select(x=>(x.Input.RequestId,x.Input.Date)).ToHashSet();
  var otherDates=plans.Values.Where(x=>x.RequestId!=requestId).SelectMany(x=>x.Days.Where(d=>d.PaidMinutes+d.UnpaidMinutes>0&&!corrected.Contains((x.RequestId,d.Date))).Select(d=>d.Date)).Concat(actual.Where(x=>x.Input.RequestId!=requestId&&x.TotalMinutes>0).Select(x=>x.Input.Date)).ToHashSet();
  if(days.Any(x=>x.PaidMinutes+x.UnpaidMinutes>0&&otherDates.Contains(x.Date)))throw new ArgumentException("Overlapping leave requires individual review. No automatic duplicate leave added.");
  var plan=new ApprovedLeavePlan(requestId,expectedPlanRevision+1,expectedReview,days);
  Audit(c,t,actor,LeavePlanPrefix+JsonSerializer.Serialize(plan),"Employee",employee);return plan;
 }
 public void CancelFutureEmployeeLeave(long employee,long requestId,int expectedPlanRevision,DateOnly from,string note)
 {
  var reason=Validation.Text(note,1000,"Cancellation comments",true);
  if(from<=DateOnly.FromDateTime(DateTime.Today))throw new ArgumentException("Cancel future dates only. Correct actual leave for today or earlier.");
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);Require(c,t,"Employees.View");Require(c,t,"Employees.Edit");
  if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM employees WHERE id=$e AND (user_id IS NULL OR user_id!=$a)",("$e",employee),("$a",actor)))!=1)throw new UnauthorizedAccessException("Independent employee review required.");
  var requests=ReadLeaveRequests(c,t,employee);
  var plan=ReadApprovedLeavePlans(c,t,employee,requests).GetValueOrDefault(requestId)??throw new ArgumentException("Select an approved request.");
  if(plan.Revision!=expectedPlanRevision||plan.Revision>=1000)throw new ArgumentException("Leave approval changed. Refresh before cancelling.");
  if(!plan.Days.Any(d=>d.Date>=from&&d.PaidMinutes+d.UnpaidMinutes>0))throw new ArgumentException("No approved future hours remain on or after this date.");
  var first=plan.Days.Min(d=>d.Date);var cutoff=from<first?first:from;
  var next=plan with{Revision=plan.Revision+1,CancelledFrom=cutoff,CancellationNote=reason,Days=plan.Days.Select(d=>d.Date>=cutoff?d with{PaidMinutes=0,UnpaidMinutes=0}:d).ToArray()};
  Audit(c,t,actor,LeavePlanPrefix+JsonSerializer.Serialize(next),"Employee",employee);t.Commit();
 }
 public int ReadEmployeeLeavePlanRevision(long employee,long request)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireAdministration(c,t);Require(c,t,"Employees.View");
  return ReadApprovedLeavePlans(c,t,employee,ReadLeaveRequests(c,t,employee)).GetValueOrDefault(request)?.Revision??0;
 }
 public IReadOnlyList<TimesheetLeaveDay> ReadMyTimesheetLeave(DateOnly monday)
 {
  ValidateDraftWeek(monday);using var c=Open();using var t=c.BeginTransaction(deferred:true);var employee=OwnEmployee(c,t);
  return ReadTimesheetLeave(c,t,employee,monday);
 }
 private IReadOnlyList<TimesheetLeaveDay> ReadTimesheetLeave(SqliteConnection c,SqliteTransaction t,long employee,DateOnly monday)
 {
  var requests=ReadLeaveRequests(c,t,employee);var byId=requests.ToDictionary(x=>x.Id);
  var plans=ReadApprovedLeavePlans(c,t,employee,requests);
  var actual=ReadLeaveUsage(c,t,employee).ToDictionary(x=>(x.Input.RequestId,x.Input.Date));
  var end=monday.AddDays(6);var today=DateOnly.FromDateTime(DateTime.Today);var rows=new List<TimesheetLeaveDay>();
  foreach(var plan in plans.Values)
  foreach(var day in plan.Days.Where(x=>x.Date>=monday&&x.Date<=end))
  {
   if(actual.ContainsKey((plan.RequestId,day.Date)))continue; // recorded correction takes precedence, including zero
   var request=byId[plan.RequestId];var stale=plan.ReviewRevision!=request.ReviewRevision;
   rows.Add(new(plan.RequestId,day.Date,request.Input.Category,day.PaidMinutes,day.UnpaidMinutes,day.Date>today?"Scheduled":"Approved request",stale));
  }
  foreach(var a in actual.Values.Where(x=>x.Input.Date>=monday&&x.Input.Date<=end))
   rows.Add(new(a.Input.RequestId,a.Input.Date,a.Category,a.Input.PaidMinutes,a.Input.UnpaidMinutes,"Recorded",a.ReviewChanged));
  // Never silently include overlapping records in credited totals.
  var overlap=rows.Where(x=>x.PaidMinutes+x.UnpaidMinutes>0).GroupBy(x=>x.Date).Where(g=>g.Select(x=>x.RequestId).Distinct().Count()>1).Select(g=>g.Key).ToHashSet();
  return Array.AsReadOnly(rows.Select(x=>overlap.Contains(x.Date)?x with{ReviewChanged=true}:x).OrderBy(x=>x.Date).ThenBy(x=>x.RequestId).ToArray());
 }
}
