using System.Text.Json;
using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed record EmployeeScheduleAssignment(int Revision,DateOnly EffectiveOn,DateOnly CycleMonday,int[] DailyMinutes)
{
 public RecurringWorkSchedule ToSchedule()=>new(CycleMonday,DailyMinutes);
}
public sealed partial class LocalPractice
{
 const string EmployeeSchedulePrefix="EmployeeSchedule:";
 private IReadOnlyList<EmployeeScheduleAssignment> ReadScheduleAssignments(SqliteConnection c,SqliteTransaction t,long employee)
 {
  if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM employees WHERE id=$e",("$e",employee)))!=1)throw new ArgumentException("Employee unavailable.");
  using var q=Command(c,t,"SELECT action FROM audit_events WHERE entity='Employee' AND entity_id=$e AND action LIKE 'EmployeeSchedule:%' ORDER BY id",("$e",employee));
  using var r=q.ExecuteReader();var rows=new List<EmployeeScheduleAssignment>();
  while(r.Read())
  {
   var action=r.GetString(0);if(action.Length>2048||rows.Count>=1000)throw new ArgumentException("Schedule history requires review.");
   var item=JsonSerializer.Deserialize<EmployeeScheduleAssignment>(action[EmployeeSchedulePrefix.Length..])??throw new ArgumentException("Schedule history invalid.");
   if(item.Revision!=rows.Count+1||item.EffectiveOn.Year<1900||item.CycleMonday>item.EffectiveOn||item.DailyMinutes==null||(rows.Count>0&&item.EffectiveOn<=rows[^1].EffectiveOn))throw new ArgumentException("Schedule history invalid.");
   _=item.ToSchedule();rows.Add(item);
  }
  return rows.AsReadOnly();
 }
 public IReadOnlyList<EmployeeScheduleAssignment> ReadEmployeeScheduleAssignments(long employee)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireAdministration(c,t);Require(c,t,"Employees.View");
  return ReadScheduleAssignments(c,t,employee);
 }
 public IReadOnlyList<EmployeeScheduleAssignment> ReadMyScheduleAssignments()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);var employee=OwnEmployee(c,t);
  return ReadScheduleAssignments(c,t,employee);
 }
 public EmployeeScheduleAssignment AssignEmployeeSchedule(long employee,int expectedRevision,DateOnly effective,RecurringWorkSchedule schedule)
 {
  ArgumentNullException.ThrowIfNull(schedule);
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);Require(c,t,"Employees.View");Require(c,t,"Employees.Edit");
  var result=AssignEmployeeScheduleCore(c,t,actor,employee,expectedRevision,effective,schedule);t.Commit();return result;
 }
 private EmployeeScheduleAssignment AssignEmployeeScheduleCore(SqliteConnection c,SqliteTransaction t,long actor,long employee,int expectedRevision,DateOnly effective,RecurringWorkSchedule schedule)
 {
  if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM employees WHERE id=$e AND active=1",("$e",employee)))!=1)throw new ArgumentException("Select an active employee.");
  var prior=ReadScheduleAssignments(c,t,employee);
  if(prior.Count!=expectedRevision||prior.Count>=1000)throw new ArgumentException("Schedule history changed. Reopen employee settings.");
  if(effective<DateOnly.FromDateTime(DateTime.Today)||schedule.CycleMonday>effective||(prior.Count>0&&effective<=prior[^1].EffectiveOn))
   throw new ArgumentException("Choose a current or future effective date later than the previous assignment; historical assignments are preserved.");
  var next=new EmployeeScheduleAssignment(prior.Count+1,effective,schedule.CycleMonday,schedule.DailyMinutes.ToArray());
  Audit(c,t,actor,EmployeeSchedulePrefix+JsonSerializer.Serialize(next),"Employee",employee);return next;
 }
 public LeavePlanningPreview PreviewMyLeaveDates(DateOnly start,DateOnly end,IReadOnlyDictionary<DateOnly,int>? partial=null)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);var employee=OwnEmployee(c,t);
  var history=new EmployeeScheduleHistory(ReadScheduleAssignments(c,t,employee).Select(x=>new EffectiveWorkSchedule(x.EffectiveOn,x.ToSchedule())));
  return LeavePlanning.Preview(history,start,end,partial);
 }
}
