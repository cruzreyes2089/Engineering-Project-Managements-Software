using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

// Work reviewers receive day-level amounts and exceptions, not leave reasons,
// medical information, or financial rates.
public sealed record WeeklyLeaveCheck(DateOnly Date,int? ScheduledMinutes,int WorkMinutes,int PaidLeaveMinutes,int UnpaidLeaveMinutes,bool ReviewRequired,string Status)
{
 public decimal? ScheduledHours=>ScheduledMinutes/60m;
 public decimal WorkedHours=>WorkMinutes/60m;
 public decimal PaidHours=>PaidLeaveMinutes/60m;
 public decimal UnpaidHours=>UnpaidLeaveMinutes/60m;
}
public sealed partial class LocalPractice
{
 public IReadOnlyList<WeeklyLeaveCheck> ReadWeeklyLeaveChecks(long employee,DateOnly monday)
 {
  ValidateDraftWeek(monday);
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireWorkReview(c,t,"Work.Review");
  return ReadWeeklyLeaveChecks(c,t,employee,monday);
 }
 private IReadOnlyList<WeeklyLeaveCheck> ReadWeeklyLeaveChecks(SqliteConnection c,SqliteTransaction t,long employee,DateOnly monday)
 {
  var sunday=monday.AddDays(6);var today=DateOnly.FromDateTime(DateTime.Today);
  var week=TimesheetWeekSummary.Create(monday,ReadMySubmissions(c,t,employee,monday,sunday),ReadMyOverheadTime(c,t,employee,monday,sunday));
  var leave=ReadTimesheetLeave(c,t,employee,monday);
  var schedule=new EmployeeScheduleHistory(ReadScheduleAssignments(c,t,employee).Select(x=>new EffectiveWorkSchedule(x.EffectiveOn,x.ToSchedule())));
  return Array.AsReadOnly(week.Days.Select(d=>{
   var rows=leave.Where(x=>x.Date==d.Date&&x.PaidMinutes+x.UnpaidMinutes>0).ToArray();
   var paid=rows.Sum(x=>x.PaidMinutes);var unpaid=rows.Sum(x=>x.UnpaidMinutes);
   var scheduled=schedule.ScheduledMinutes(d.Date);
   var stale=rows.Any(x=>x.ReviewChanged);
   var exceeds=paid+unpaid>0&&(d.ActualMinutes+paid+unpaid>1440||(scheduled.HasValue&&d.ActualMinutes+paid+unpaid>scheduled.Value));
   var unconfirmed=rows.Any(x=>x.Status=="Approved request");
   var unknown=rows.Length>0&&!scheduled.HasValue;
   var needsReview=d.Date<=today&&(stale||exceeds||unconfirmed||unknown);
   var status=d.Date>today?"Future date":stale?"Leave review changed":exceeds?"Work and leave exceed schedule":unknown?"Schedule unknown":unconfirmed?"Confirm leave taken":rows.Length>0?"Recorded leave":"";
   return new WeeklyLeaveCheck(d.Date,scheduled,d.ActualMinutes,paid,unpaid,needsReview,status);
  }).ToArray());
 }
}
