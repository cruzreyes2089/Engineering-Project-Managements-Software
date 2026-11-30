using System.Text.Json;
using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed record LeaveUsageInput(long RequestId,DateOnly Date,int PaidMinutes,int UnpaidMinutes);
public sealed record LeaveUsageRow(LeaveUsageInput Input,int Revision,int PayReviewRevision,string Category,bool ReviewChanged)
{
 public int TotalMinutes=>Input.PaidMinutes+Input.UnpaidMinutes;
 public decimal PaidHours=>Input.PaidMinutes/60m;
 public decimal UnpaidHours=>Input.UnpaidMinutes/60m;
}
public sealed partial class LocalPractice
{
 const string LeaveUsagePrefix="LeaveUsage:";
 sealed record LeaveUsageEvidence(LeaveUsageInput Input,int Revision,int PayReviewRevision);
 private static void ValidateLeaveUsage(LeaveUsageInput input)
 {
  ArgumentNullException.ThrowIfNull(input);
  if(input.RequestId<=0||input.Date.Year<1900||input.PaidMinutes is <0 or >1440||input.UnpaidMinutes is <0 or >1440||input.PaidMinutes+input.UnpaidMinutes>1440)
   throw new ArgumentException("Enter a valid date and 0–24 hours of combined leave.");
 }
 private IReadOnlyList<LeaveUsageRow> ReadLeaveUsage(SqliteConnection c,SqliteTransaction t,long employee)
 {
  var requests=ReadLeaveRequests(c,t,employee).ToDictionary(x=>x.Id);
  using var q=Command(c,t,"SELECT action FROM audit_events WHERE entity='Employee' AND entity_id=$e AND action LIKE 'LeaveUsage:%' ORDER BY id LIMIT 20001",("$e",employee));
  using var r=q.ExecuteReader();var rows=new Dictionary<(long,DateOnly),LeaveUsageRow>();int events=0;
  while(r.Read())
  {
   if(++events>20000)throw new ArgumentException("Leave usage history requires review.");
   var action=r.GetString(0);if(action.Length>2048)throw new ArgumentException("Invalid leave usage history.");
   var e=JsonSerializer.Deserialize<LeaveUsageEvidence>(action[LeaveUsagePrefix.Length..])??throw new ArgumentException("Invalid leave usage evidence.");
   ValidateLeaveUsage(e.Input);
   var key=(e.Input.RequestId,e.Input.Date);
   rows.TryGetValue(key,out var prior);
   if(!requests.TryGetValue(e.Input.RequestId,out var request)||request.State!="Acknowledged"||e.Input.Date<request.Input.Start||e.Input.Date>request.Input.End||e.Revision!=(prior?.Revision??0)+1||e.PayReviewRevision<1||e.PayReviewRevision>request.ReviewRevision)
    throw new ArgumentException("Invalid leave usage revision.");
   rows[key]=new(e.Input,e.Revision,e.PayReviewRevision,request.Input.Category,e.PayReviewRevision!=request.ReviewRevision);
  }
  if(rows.Values.GroupBy(x=>x.Input.Date).Any(g=>g.Sum(x=>x.TotalMinutes)>1440))throw new ArgumentException("Overlapping leave usage requires review.");
  return Array.AsReadOnly(rows.Values.OrderBy(x=>x.Input.Date).ThenBy(x=>x.Input.RequestId).ToArray());
 }
 public IReadOnlyList<LeaveUsageRow> ReadMyLeaveUsage(DateOnly start,DateOnly end)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);var employee=OwnEmployee(c,t);DateRange(start,end,366);
  return Array.AsReadOnly(ReadLeaveUsage(c,t,employee).Where(x=>x.Input.Date>=start&&x.Input.Date<=end).ToArray());
 }
 public IReadOnlyList<LeaveUsageRow> ReadEmployeeLeaveUsage(long employee,DateOnly start,DateOnly end)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireAdministration(c,t);Require(c,t,"Employees.View");DateRange(start,end,366);
  return Array.AsReadOnly(ReadLeaveUsage(c,t,employee).Where(x=>x.Input.Date>=start&&x.Input.Date<=end).ToArray());
 }
 public LeaveUsageRow RecordEmployeeLeaveUsage(long employee,int expectedRevision,int expectedPayReview,LeaveUsageInput input)
 {
  ValidateLeaveUsage(input);
  if(input.Date>DateOnly.FromDateTime(DateTime.Today)||expectedRevision<0||expectedRevision>=1000)throw new ArgumentException("Record actual leave on a current or past date.");
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);Require(c,t,"Employees.View");Require(c,t,"Employees.Edit");
  if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM employees WHERE id=$e AND (user_id IS NULL OR user_id!=$a)",("$e",employee),("$a",actor)))!=1)throw new UnauthorizedAccessException("Independent employee review required.");
  var request=ReadLeaveRequests(c,t,employee).SingleOrDefault(x=>x.Id==input.RequestId&&x.State=="Acknowledged")??throw new ArgumentException("Select an acknowledged leave request.");
  if(input.Date<request.Input.Start||input.Date>request.Input.End||request.ReviewRevision!=expectedPayReview||expectedPayReview<1)throw new ArgumentException("Date or leave review changed. Refresh before recording usage.");
  if(request.PayReview=="Needs review"||(request.PayReview=="Paid"&&input.UnpaidMinutes!=0)||(request.PayReview=="Unpaid"&&input.PaidMinutes!=0))
   throw new ArgumentException("Review pay treatment before recording actual leave.");
  var rows=ReadLeaveUsage(c,t,employee);
  var prior=rows.SingleOrDefault(x=>x.Input.RequestId==input.RequestId&&x.Input.Date==input.Date);
  if((prior?.Revision??0)!=expectedRevision)throw new ArgumentException("Leave usage changed. Refresh before saving.");
  // A zero correction may also override an approved allocation even when
  // no prior actual usage exists. Do not require a fabricated positive record.
  if(prior==null&&input.PaidMinutes+input.UnpaidMinutes==0)
  {
   var plan=ReadApprovedLeavePlans(c,t,employee,ReadLeaveRequests(c,t,employee)).GetValueOrDefault(input.RequestId);
   if(plan==null||!plan.Days.Any(d=>d.Date==input.Date&&d.PaidMinutes+d.UnpaidMinutes>0))throw new ArgumentException("Enter actual leave hours or select an existing allocation to correct.");
  }
  if(rows.Where(x=>x.Input.Date==input.Date&&x.Input.RequestId!=input.RequestId).Sum(x=>x.TotalMinutes)+input.PaidMinutes+input.UnpaidMinutes>1440)
   throw new ArgumentException("Combined leave exceeds 24 hours for this date. Review overlapping requests.");
  var evidence=new LeaveUsageEvidence(input,expectedRevision+1,expectedPayReview);
  Audit(c,t,actor,LeaveUsagePrefix+JsonSerializer.Serialize(evidence),"Employee",employee);t.Commit();
  return new(input,evidence.Revision,evidence.PayReviewRevision,request.Input.Category,false);
 }
}
