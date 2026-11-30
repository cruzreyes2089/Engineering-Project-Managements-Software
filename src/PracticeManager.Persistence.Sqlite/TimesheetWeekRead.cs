using PracticeManager.Core;
namespace PracticeManager.Persistence;
public sealed partial class LocalPractice
{
 public TimesheetWeek ReadMyTimesheetWeek(DateOnly monday)
 {
  if(monday.DayOfWeek!=DayOfWeek.Monday||monday.DayNumber>DateOnly.MaxValue.DayNumber-6)throw new ArgumentException("Select a complete Monday-through-Sunday week.");
  var sunday=monday.AddDays(6);
  using var c=Open();using var t=c.BeginTransaction(deferred:true);
  var employee=OwnEmployee(c,t);
  return TimesheetWeekSummary.Create(monday,ReadMySubmissions(c,t,employee,monday,sunday),ReadMyOverheadTime(c,t,employee,monday,sunday));
 }
}
