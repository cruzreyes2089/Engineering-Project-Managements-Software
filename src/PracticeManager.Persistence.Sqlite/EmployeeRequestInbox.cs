using Microsoft.Data.Sqlite;
namespace PracticeManager.Persistence;

public sealed record EmployeeRequestAlert(long EmployeeId,string Employee,string Type,long RequestId,DateOnly Start,DateOnly End,string ActionNeeded);
public sealed partial class LocalPractice
{
 public IReadOnlyList<EmployeeRequestAlert> ReadPendingEmployeeRequests()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireAdministration(c,t);Require(c,t,"Employees.View");Require(c,t,"Employees.Edit");
  var employees=new List<(long Id,string Name)>();
  using(var q=Command(c,t,"SELECT id,employee_no||' — '||trim(first_name||' '||last_name) FROM employees WHERE EXISTS(SELECT 1 FROM audit_events a WHERE a.entity='Employee' AND a.entity_id=employees.id AND (a.action LIKE 'ScheduleRequest:%' OR a.action LIKE 'LeaveRequest:%')) ORDER BY last_name,first_name,id LIMIT 501"))
  using(var r=q.ExecuteReader())while(r.Read()){if(employees.Count==500)throw new ArgumentException("Employee request register requires review.");employees.Add((r.GetInt64(0),r.GetString(1)));}
  var alerts=new List<EmployeeRequestAlert>();
  foreach(var employee in employees)
  {
   foreach(var s in ReadScheduleRequests(c,t,employee.Id).Where(x=>x.State=="Pending"))
    alerts.Add(new(employee.Id,employee.Name,"Schedule change",s.Id,s.Input.EffectiveOn,s.Input.EffectiveOn,"Review request"));
   var requests=ReadLeaveRequests(c,t,employee.Id);var plans=ReadApprovedLeavePlans(c,t,employee.Id,requests);
   foreach(var request in requests.Where(x=>x.State is "Pending" or "Acknowledged"))
   {
    var plan=plans.GetValueOrDefault(request.Id);
    if(plan?.CancelledFrom!=null)continue; // no reinstatement action for cancelled allocations
    var action=request.State=="Pending"?"Review request":request.PayReview=="Needs review"||request.ProtectionReview=="Needs review"?"Review pay and protection":request.PayReview=="Mixed"?"Mixed pay — individual recording":plan==null||plan.ReviewRevision!=request.ReviewRevision?"Approve timesheet leave":null;
    if(action!=null)alerts.Add(new(employee.Id,employee.Name,"Time off",request.Id,request.Input.Start,request.Input.End,action));
    if(alerts.Count>2000)throw new ArgumentException("Pending request register requires review.");
   }
  }
  return Array.AsReadOnly(alerts.OrderBy(x=>x.Start).ThenBy(x=>x.RequestId).ToArray());
 }
}
