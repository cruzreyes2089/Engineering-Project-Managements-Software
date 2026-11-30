namespace PracticeManager.Core;

// Scheduling describes expected availability only. It never establishes an
// overtime exemption, an alternative workweek election, or a payroll rule.
public sealed class RecurringWorkSchedule
{
 public DateOnly CycleMonday {get;}
 public int CycleWeeks=>minutes.Length/7;
 readonly int[] minutes;
 public IReadOnlyList<int> DailyMinutes=>Array.AsReadOnly(minutes);
 public RecurringWorkSchedule(DateOnly cycleMonday,IEnumerable<int> dailyMinutes)
 {
  if(cycleMonday.DayOfWeek!=DayOfWeek.Monday)throw new ArgumentException("Cycle anchor must be a Monday.");
  if(dailyMinutes==null)throw new ArgumentNullException(nameof(dailyMinutes));
  minutes=dailyMinutes.Take(15).ToArray();
  if(minutes.Length is not (7 or 14)||minutes.Any(x=>x<0||x>1440))
   throw new ArgumentException("Enter seven or fourteen daily minute values from zero to 1440.");
  CycleMonday=cycleMonday;
 }
 public static RecurringWorkSchedule Standard(DateOnly monday)=>new(monday,new[]{480,480,480,480,480,0,0});
 public static RecurringWorkSchedule FourTen(DateOnly monday,DayOfWeek off=DayOfWeek.Friday)
 {
  if(off is DayOfWeek.Saturday or DayOfWeek.Sunday||!Enum.IsDefined(off))throw new ArgumentException("Select a weekday off.");
  return new(monday,Enumerable.Range(0,7).Select(i=>i<5&&(DayOfWeek)(i+1)!=off?600:0));
 }
 // Anchor identifies the first Monday of the working-Friday cycle.
 public static RecurringWorkSchedule NineEighty(DateOnly workingFridayWeekMonday)
  =>new(workingFridayWeekMonday,new[]{540,540,540,540,480,0,0,540,540,540,540,0,0,0});
 public int ScheduledMinutes(DateOnly date)
 {
  var offset=(date.DayNumber-CycleMonday.DayNumber)%minutes.Length;
  return minutes[offset<0?offset+minutes.Length:offset];
 }
 public int ScheduledWeekMinutes(DateOnly monday)
 {
  if(monday.DayOfWeek!=DayOfWeek.Monday||monday.DayNumber>DateOnly.MaxValue.DayNumber-6)
   throw new ArgumentException("A complete Monday-through-Sunday display week is required.");
  return Enumerable.Range(0,7).Sum(i=>ScheduledMinutes(monday.AddDays(i)));
 }
}

public sealed record TimesheetWeekDay(DateOnly Date,int ProjectMinutes,int OfficeMinutes,int PendingMinutes,int ApprovedMinutes)
{
 public int ActualMinutes=>checked(ProjectMinutes+OfficeMinutes);
}
public sealed record TimesheetWeekRow(string Project,string Activity,string ReviewState,IReadOnlyList<int> DailyMinutes)
{
 public int TotalMinutes=>DailyMinutes.Sum();
}
public sealed record TimesheetWeek(DateOnly Monday,IReadOnlyList<TimesheetWeekDay> Days,IReadOnlyList<TimesheetWeekRow> Rows)
{
 public int ActualMinutes=>Days.Sum(x=>x.ActualMinutes);
 public int PendingMinutes=>Days.Sum(x=>x.PendingMinutes);
 public int ApprovedMinutes=>Days.Sum(x=>x.ApprovedMinutes);
}
public static class TimesheetWeekSummary
{
 public static DateOnly MondayOf(DateOnly day)
 {
  var offset=((int)day.DayOfWeek+6)%7;
  return day.AddDays(-offset);
 }
 // Read-only projection of existing facts. Rejected, invalidated and replaced
 // entries stay in their original history registers, not current totals.
 // Expenses, attendance, future schedule and leave are not worked time.
 public static TimesheetWeek Create(DateOnly monday,IEnumerable<OwnWorkSubmission> project,IEnumerable<OwnOverheadTime> office)
 {
  if(monday.DayOfWeek!=DayOfWeek.Monday||monday.DayNumber>DateOnly.MaxValue.DayNumber-6)
   throw new ArgumentException("A complete Monday-through-Sunday display week is required.");
  var end=monday.AddDays(6);
  bool Current(DateOnly date,string state,long? replacement)=>date>=monday&&date<=end&&replacement==null&&(state is "Submitted" or "Approved");
  var facts=project.Where(x=>x.Kind=="Time"&&Current(x.Date,x.ReviewState,x.ReplacementId))
   .Select(x=>(Id:x.Id,Project:x.ProjectNumber,Activity:x.Task,State:x.ReviewState,Date:x.Date,Minutes:x.Minutes??throw new ArgumentException("Missing work minutes."),Office:false))
   .Concat(office.Where(x=>Current(x.Date,x.ReviewState,x.ReplacementId))
    .Select(x=>(Id:x.Id,Project:"Office",Activity:x.Category,State:x.ReviewState,Date:x.Date,Minutes:x.Minutes,Office:true))).ToArray();
  if(facts.Any(x=>x.Minutes is <1 or >1440)||facts.GroupBy(x=>(x.Office,x.Id)).Any(g=>g.Count()!=1))
   throw new ArgumentException("Invalid or duplicate current timesheet facts.");
  var days=Enumerable.Range(0,7).Select(i=>{
   var date=monday.AddDays(i);var list=facts.Where(x=>x.Date==date).ToArray();
   return new TimesheetWeekDay(date,list.Where(x=>!x.Office).Sum(x=>x.Minutes),list.Where(x=>x.Office).Sum(x=>x.Minutes),
    list.Where(x=>x.State=="Submitted").Sum(x=>x.Minutes),list.Where(x=>x.State=="Approved").Sum(x=>x.Minutes));
  }).ToArray();
  var rows=facts.GroupBy(x=>(x.Office,x.Project,x.Activity,x.State)).OrderBy(g=>g.Key.Office).ThenBy(g=>g.Key.Project).ThenBy(g=>g.Key.Activity).ThenBy(g=>g.Key.State)
   .Select(g=>new TimesheetWeekRow(g.Key.Project,g.Key.Activity,g.Key.State,Array.AsReadOnly(days.Select(d=>g.Where(x=>x.Date==d.Date).Sum(x=>x.Minutes)).ToArray()))).ToArray();
  return new(monday,Array.AsReadOnly(days),Array.AsReadOnly(rows));
 }
}
