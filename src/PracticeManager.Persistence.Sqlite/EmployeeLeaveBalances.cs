using System.Text.Json;
using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

// Reviewed balances, not a statutory accrual or payroll engine. All values
// are integer minutes; a starting balance is effective at the start of its date.
public sealed record LeaveBalanceAdjustment(Guid Key,string Category,DateOnly EffectiveOn,int Minutes,string Note);
public sealed record LeaveBalanceEvent(int Revision,LeaveBalanceAdjustment Input);
public sealed record EmployeeLeaveBalance(string Category,int Revision,DateOnly? OpeningDate,int? CreditedMinutes,int UsedMinutes,int ReservedMinutes,int ReviewCount)
{
 public decimal? CreditedHours=>CreditedMinutes/60m;
 public decimal UsedHours=>UsedMinutes/60m;
 public decimal ReservedHours=>ReservedMinutes/60m;
 public decimal? BalanceHours=>(CreditedMinutes-UsedMinutes)/60m;
 public decimal? AfterReservationsHours=>(CreditedMinutes-UsedMinutes-ReservedMinutes)/60m;
 public string Status=>!OpeningDate.HasValue?"Not configured":ReviewCount>0?"Review required":AfterReservationsHours<0?"Review negative balance":"Recorded balance";
}
public sealed partial class LocalPractice
{
 const string LeaveBalancePrefix="LeaveBalance:";
 static readonly string[] BalanceCategories={"Vacation","Sick leave"};
 static void ValidateBalanceAdjustment(LeaveBalanceAdjustment input)
 {
  ArgumentNullException.ThrowIfNull(input);
  if(input.Key==Guid.Empty||!BalanceCategories.Contains(input.Category)||input.EffectiveOn.Year<1900||
     input.Minutes is < -6000000 or > 6000000||string.IsNullOrWhiteSpace(input.Note)||input.Note.Length>300||input.Note.Any(char.IsControl))
   throw new ArgumentException("Enter a valid vacation or sick leave balance adjustment and brief reference.");
 }
 private IReadOnlyList<LeaveBalanceEvent> ReadLeaveBalanceEvents(SqliteConnection c,SqliteTransaction t,long employee)
 {
  using var q=Command(c,t,"SELECT action FROM audit_events WHERE entity='Employee' AND entity_id=$e AND action LIKE 'LeaveBalance:%' ORDER BY id LIMIT 10001",("$e",employee));
  using var r=q.ExecuteReader();var rows=new List<LeaveBalanceEvent>();var last=new Dictionary<string,LeaveBalanceEvent>();var keys=new HashSet<Guid>();
  while(r.Read())
  {
   var action=r.GetString(0);if(rows.Count>=10000||action.Length>2048)throw new ArgumentException("Leave balance history requires review.");
   var e=JsonSerializer.Deserialize<LeaveBalanceEvent>(action[LeaveBalancePrefix.Length..])??throw new ArgumentException("Invalid leave balance evidence.");
   ValidateBalanceAdjustment(e.Input);
   var prior=last.GetValueOrDefault(e.Input.Category);
   if(!keys.Add(e.Input.Key)||e.Revision!=(prior?.Revision??0)+1||(prior==null?e.Input.Minutes<0:e.Input.Minutes==0||e.Input.EffectiveOn<prior.Input.EffectiveOn))throw new ArgumentException("Invalid leave balance revision.");
   last[e.Input.Category]=e;rows.Add(e);
  }
  return rows.AsReadOnly();
 }
 public IReadOnlyList<LeaveBalanceEvent> ReadEmployeeLeaveBalanceHistory(long employee)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireAdministration(c,t);Require(c,t,"Employees.View");
  return ReadLeaveBalanceEvents(c,t,employee);
 }
 public LeaveBalanceEvent RecordEmployeeLeaveBalance(long employee,int expectedRevision,LeaveBalanceAdjustment input)
 {
  ArgumentNullException.ThrowIfNull(input);input=input with{Note=input.Note?.Trim()??""};ValidateBalanceAdjustment(input);
  if(input.EffectiveOn>DateOnly.FromDateTime(DateTime.Today))throw new ArgumentException("Record balances and credits effective today or earlier.");
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);Require(c,t,"Employees.View");Require(c,t,"Employees.Edit");
  if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM employees WHERE id=$e AND (user_id IS NULL OR user_id!=$a)",("$e",employee),("$a",actor)))!=1)throw new UnauthorizedAccessException("Independent balance review required.");
  var rows=ReadLeaveBalanceEvents(c,t,employee);var existing=rows.SingleOrDefault(x=>x.Input.Key==input.Key);
  if(existing!=null){if(existing.Input!=input||expectedRevision!=existing.Revision-1)throw new ArgumentException("Balance operation conflict.");return existing;}
  var prior=rows.LastOrDefault(x=>x.Input.Category==input.Category);
  if(expectedRevision!=(prior?.Revision??0)||rows.Count>=10000)throw new ArgumentException("Balance changed. Refresh before saving.");
  if(prior==null?input.Minutes<0:input.Minutes==0||input.EffectiveOn<prior.Input.EffectiveOn)throw new ArgumentException("Opening balance must be nonnegative. Later adjustments must be nonzero and effective no earlier than the previous adjustment.");
  var total=rows.Where(x=>x.Input.Category==input.Category).Sum(x=>(long)x.Input.Minutes)+input.Minutes;
  if(total is < -6000000 or > 6000000)throw new ArgumentException("Balance credit total requires review.");
  var next=new LeaveBalanceEvent(expectedRevision+1,input);Audit(c,t,actor,LeaveBalancePrefix+JsonSerializer.Serialize(next),"Employee",employee);t.Commit();return next;
 }
 public IReadOnlyList<EmployeeLeaveBalance> ReadMyLeaveBalances()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);return ReadLeaveBalances(c,t,OwnEmployee(c,t));
 }
 public IReadOnlyList<EmployeeLeaveBalance> ReadEmployeeLeaveBalances(long employee)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireAdministration(c,t);Require(c,t,"Employees.View");
  return ReadLeaveBalances(c,t,employee);
 }
 private IReadOnlyList<EmployeeLeaveBalance> ReadLeaveBalances(SqliteConnection c,SqliteTransaction t,long employee)
 {
  var events=ReadLeaveBalanceEvents(c,t,employee);var requests=ReadLeaveRequests(c,t,employee);
  var plans=ReadApprovedLeavePlans(c,t,employee,requests);var actual=ReadLeaveUsage(c,t,employee);
  var actualKeys=actual.Select(x=>(x.Input.RequestId,x.Input.Date)).ToHashSet();var today=DateOnly.FromDateTime(DateTime.Today);
  return Array.AsReadOnly(BalanceCategories.Select(category=>{
   var credits=events.Where(x=>x.Input.Category==category).ToArray();
   var start=credits.FirstOrDefault()?.Input.EffectiveOn;
   bool InPeriod(DateOnly date)=>!start.HasValue||date>=start.Value;
   var used=actual.Where(x=>x.Category==category&&InPeriod(x.Input.Date)&&x.Input.PaidMinutes>0).ToArray();
   var pending=(from request in requests where request.Input.Category==category
    let plan=plans.GetValueOrDefault(request.Id) where plan!=null
    from date in plan.Days where InPeriod(date.Date)&&date.PaidMinutes>0&&!actualKeys.Contains((request.Id,date.Date))
    select new{date.PaidMinutes,date.Date,Stale=plan.ReviewRevision!=request.ReviewRevision}).ToArray();
   var review=used.Count(x=>x.ReviewChanged)+pending.Count(x=>x.Stale||x.Date<=today);
   return new EmployeeLeaveBalance(category,credits.LastOrDefault()?.Revision??0,start,start.HasValue?checked((int)credits.Sum(x=>(long)x.Input.Minutes)):null,used.Sum(x=>x.Input.PaidMinutes),pending.Sum(x=>x.PaidMinutes),review);
  }).ToArray());
 }
}
