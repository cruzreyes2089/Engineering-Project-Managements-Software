namespace PracticeManager.Core;

// Effective-dated planning history; not evidence of legal AWS authorization.
// Persistence and decision permissions must be enforced by the service.
public sealed record EffectiveWorkSchedule(DateOnly EffectiveOn,RecurringWorkSchedule Schedule);
public sealed class EmployeeScheduleHistory
{
 readonly EffectiveWorkSchedule[] revisions;
 public EmployeeScheduleHistory(IEnumerable<EffectiveWorkSchedule> history)
 {
  if(history==null)throw new ArgumentNullException(nameof(history));
  revisions=history.Take(1001).OrderBy(x=>x.EffectiveOn).ToArray();
  if(revisions.Length>1000||revisions.Any(x=>x.Schedule==null)||revisions.Select(x=>x.EffectiveOn).Distinct().Count()!=revisions.Length)
   throw new ArgumentException("Schedule history must have unique effective dates and valid schedule definitions.");
 }
 // Unknown is not zero: do not fabricate historical schedules for existing staff.
 public int? ScheduledMinutes(DateOnly date)
  =>revisions.LastOrDefault(x=>x.EffectiveOn<=date)?.Schedule.ScheduledMinutes(date);
}
public sealed record LeavePlanningDay(DateOnly Date,int? ScheduledMinutes,int? RequestedMinutes)
{
 public bool ExceedsScheduled=>ScheduledMinutes.HasValue&&RequestedMinutes.HasValue&&RequestedMinutes.Value>ScheduledMinutes.Value;
}
public sealed record LeavePlanningPreview(IReadOnlyList<LeavePlanningDay> Days)
{
 public bool HasUnknownSchedule=>Days.Any(x=>!x.ScheduledMinutes.HasValue);
 public int? TotalRequestedMinutes=>Days.Any(x=>!x.RequestedMinutes.HasValue)?null:Days.Sum(x=>x.RequestedMinutes!.Value);
}
public static class LeavePlanning
{
 // A planning estimate only, not a leave entitlement, approval or balance deduction.
 // Partial-day requests are explicit per date. A flagged exception above the
 // scheduled hours must be reviewed, not silently truncated or treated as a denial.
 public static LeavePlanningPreview Preview(EmployeeScheduleHistory history,DateOnly start,DateOnly end,IReadOnlyDictionary<DateOnly,int>? partialDays=null)
 {
  if(end<start||end.DayNumber-start.DayNumber>=366)throw new ArgumentException("Select an ordered leave planning range of at most 366 days.");
  if(partialDays!=null&&partialDays.Any(x=>x.Key<start||x.Key>end||x.Value<1||x.Value>1440))
   throw new ArgumentException("Partial-day estimates require an in-range date and 1 to 1440 minutes.");
  var days=Enumerable.Range(0,end.DayNumber-start.DayNumber+1).Select(i=>{
   var day=start.AddDays(i);var scheduled=history.ScheduledMinutes(day);
   int? requested=partialDays!=null&&partialDays.TryGetValue(day,out var partial)?partial:scheduled;
   return new LeavePlanningDay(day,scheduled,requested);
  }).ToArray();
  return new(Array.AsReadOnly(days));
 }
}
