using PracticeManager.Core;
internal static class TimesheetWeekTests
{
 public static void Run(Action<bool,string> check)
 {
  var period=new PayPeriodPolicy("Biweekly",new DateOnly(2026,11,2));
  check(period.PeriodContaining(new DateOnly(2026,11,1))==(new DateOnly(2026,10,19),new DateOnly(2026,11,1)),"biweekly dates before reference anchor align correctly");
  check(period.PeriodContaining(new DateOnly(2026,11,16))==(new DateOnly(2026,11,16),new DateOnly(2026,11,29)),"biweekly next period");
  check(new PayPeriodPolicy("Semimonthly",new DateOnly(2000,1,1)).PeriodContaining(new DateOnly(2028,2,29))==(new DateOnly(2028,2,16),new DateOnly(2028,2,29)),"semimonthly leap month end");

  var monday=new DateOnly(2026,11,23);
  void Invalid(Action action,string name){try{action();}catch(ArgumentException){check(true,name);return;}throw new Exception("FAIL: "+name);}
  var pacific=TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");
  var winter=AttendanceLocalTime.Parse("2026-11-23 08:00:00",pacific);
  check(winter==new DateTimeOffset(2026,11,23,16,0,0,TimeSpan.Zero)&&AttendanceLocalTime.Format(winter,pacific)=="2026-11-23 08:00:00 -08:00","attendance local timestamp roundtrip preserves instant");
  Invalid(()=>AttendanceLocalTime.Parse("2026-03-08 02:30:00",pacific),"nonexistent spring DST clock time rejected");
  Invalid(()=>AttendanceLocalTime.Parse("2026-11-01 01:30:00",pacific),"ambiguous fall DST clock time requires explicit offset");
  var first=AttendanceLocalTime.Parse("2026-11-01 01:30:00 -07:00",pacific);
  var second=AttendanceLocalTime.Parse("2026-11-01 01:30:00 -08:00",pacific);
  check(second-first==TimeSpan.FromHours(1),"repeated wall clock hour distinguishes two actual instants");
  Invalid(()=>AttendanceLocalTime.Parse("2026-11-23 08:00:00 -07:00",pacific),"incorrect local offset rejected");
  check(LocalTimestamp.Display("2026-11-23T16:00:00.000Z",pacific)=="2026-11-23 08:00:00 -08:00","ISO UTC audit instant displays local time");
  check(LocalTimestamp.Display("2026-07-01 15:00:00",pacific)=="2026-07-01 08:00:00 -07:00","SQLite UTC timestamp displays local daylight time");
  check(LocalTimestamp.Display("2026-11-23T08:00:00-08:00",pacific)==LocalTimestamp.Display(winter,pacific),"offset timestamp and typed timestamp display same instant");
  check(LocalTimestamp.Display("2026-11-01T08:30:00Z",pacific)!=LocalTimestamp.Display("2026-11-01T09:30:00Z",pacific),"audit display preserves repeated local hour offsets");
  check(LocalTimestamp.Display(null,pacific)==""&&LocalTimestamp.Display("",pacific)=="","missing timestamps remain blank");
  check(LocalTimestamp.Display("2026-11-23",pacific)=="Timestamp unavailable"&&LocalTimestamp.Display("invalid",pacific)=="Timestamp unavailable","date-only and invalid timestamp values are not misrepresented");
  var backup=BackupSchedule.Suggested;
  var mondaySlot=new DateTimeOffset(2026,11,24,7,59,0,TimeSpan.Zero);
  var activation=mondaySlot.AddDays(-2);
  check(backup.NextSlot(mondaySlot.AddMinutes(-1),pacific)==mondaySlot,"Monday 11:59 PM local backup resolves across UTC midnight");
  check(backup.LatestDue(mondaySlot.AddMinutes(1),activation,pacific)==mondaySlot,"midnight backup catch-up recognizes previous local day");
  check(backup.NextSlot(mondaySlot,pacific)==mondaySlot.AddDays(2),"next selected backup day is Wednesday");
  check(backup.LatestDue(mondaySlot.AddDays(1),activation,pacific)==mondaySlot,"missed backup coalesces to latest selected slot");
  check((backup with{CatchUp=false}).LatestDue(mondaySlot.AddMinutes(29),activation,pacific)==mondaySlot&&(backup with{CatchUp=false}).LatestDue(mondaySlot.AddMinutes(30),activation,pacific)==null,"no catch-up observes bounded thirty minute execution window");
  check(backup.LatestDue(mondaySlot.AddMinutes(2),mondaySlot.AddMinutes(1),pacific)==null,"new schedule does not retroactively run pre-activation slot");
  check((backup with{Enabled=false}).NextSlot(mondaySlot,pacific)==null,"disabled automatic schedule has no next slot");
  Invalid(()=>(backup with{DaysMask=0}).Validate(),"enabled automatic schedule requires at least one day");
  Invalid(()=>(backup with{KeepCount=0}).Validate(),"backup count cannot be zero");
  var sunday=new BackupSchedule(true,1,150,7,true);
  check(sunday.NextSlot(new DateTimeOffset(2026,3,8,8,0,0,TimeSpan.Zero),pacific)==new DateTimeOffset(2026,3,8,10,0,0,TimeSpan.Zero),"spring-forward backup runs at first valid local minute");
  check((sunday with{MinuteOfDay=90}).NextSlot(new DateTimeOffset(2026,11,1,7,0,0,TimeSpan.Zero),pacific)==new DateTimeOffset(2026,11,1,8,30,0,TimeSpan.Zero),"fall-back backup uses first occurrence of repeated local time");
  var standard=RecurringWorkSchedule.Standard(monday);
  check(standard.ScheduledWeekMinutes(monday)==2400&&standard.ScheduledMinutes(monday.AddDays(5))==0,"5/8 schedule 40 hours and weekend off");
  var four=RecurringWorkSchedule.FourTen(monday);
  check(four.ScheduledWeekMinutes(monday)==2400&&four.ScheduledMinutes(monday)==600&&four.ScheduledMinutes(monday.AddDays(4))==0,"4/10 schedule 40 hours and Friday off");
  var other=RecurringWorkSchedule.FourTen(monday,DayOfWeek.Monday);
  check(other.ScheduledMinutes(monday)==0&&other.ScheduledMinutes(monday.AddDays(4))==600,"4/10 supports alternate weekday off");
  var nine=RecurringWorkSchedule.NineEighty(monday);
  check(nine.ScheduledWeekMinutes(monday)==2640&&nine.ScheduledWeekMinutes(monday.AddDays(7))==2160&&nine.ScheduledWeekMinutes(monday.AddDays(14))==2640,"9/80 calendar weeks alternate 44 and 36 hours without asserting payroll overtime");
  check(nine.ScheduledMinutes(monday.AddDays(-3))==0&&nine.ScheduledMinutes(monday.AddDays(-10))==480,"9/80 anchor repeats correctly before and after cycle");
  check(nine.ScheduledMinutes(monday.AddDays(4))==480&&nine.ScheduledMinutes(monday.AddDays(11))==0,"9/80 leave planning uses working and nonworking Fridays");
  Invalid(()=>RecurringWorkSchedule.FourTen(monday,DayOfWeek.Sunday),"4/10 rejects weekend as weekday off");
  Invalid(()=>new RecurringWorkSchedule(monday.AddDays(1),new int[7]),"schedule requires Monday cycle anchor");
  Invalid(()=>new RecurringWorkSchedule(monday,new[]{0,0,0,0,0,0,1441}),"schedule rejects more than 24 hours per day");
  var custom=new[]{300,0,300,0,300,0,0};var part=new RecurringWorkSchedule(monday,custom);custom[0]=999;
  check(part.ScheduledWeekMinutes(monday)==900,"custom part-time schedule is copied and retains 15 hours");
  var history=new EmployeeScheduleHistory(new[]{new EffectiveWorkSchedule(monday,standard),new EffectiveWorkSchedule(monday.AddDays(7),four)});
  check(history.ScheduledMinutes(monday.AddDays(-1))==null&&history.ScheduledMinutes(monday.AddDays(4))==480&&history.ScheduledMinutes(monday.AddDays(11))==0,"schedule revisions preserve prior week and never invent historical hours");
  var leave=LeavePlanning.Preview(history,monday.AddDays(4),monday.AddDays(7));
  check(leave.TotalRequestedMinutes==1080&&!leave.HasUnknownSchedule,"leave estimate spans old and new schedule with weekend excluded");
  var alternating=new EmployeeScheduleHistory(new[]{new EffectiveWorkSchedule(monday,nine)});
  check(LeavePlanning.Preview(alternating,monday.AddDays(4),monday.AddDays(11)).TotalRequestedMinutes==2640,"9/80 absence estimate respects alternating Friday");
  var partial=LeavePlanning.Preview(history,monday.AddDays(7),monday.AddDays(7),new Dictionary<DateOnly,int>{{monday.AddDays(7),180}});
  check(partial.TotalRequestedMinutes==180&&!partial.Days.Single().ExceedsScheduled,"partial-day leave estimate remains explicit");
  var exception=LeavePlanning.Preview(history,monday.AddDays(11),monday.AddDays(11),new Dictionary<DateOnly,int>{{monday.AddDays(11),60}});
  check(exception.TotalRequestedMinutes==60&&exception.Days.Single().ExceedsScheduled,"off-day leave request flagged rather than silently changed or denied");
  check(LeavePlanning.Preview(history,monday.AddDays(-1),monday).TotalRequestedMinutes==null,"unknown schedule prevents invented leave total");
  Invalid(()=>new EmployeeScheduleHistory(new[]{new EffectiveWorkSchedule(monday,four),new EffectiveWorkSchedule(monday,nine)}),"duplicate schedule effective dates rejected");
  check(TimesheetWeekSummary.MondayOf(monday.AddDays(6))==monday,"Sunday belongs to correct display week");
  OwnWorkSubmission Time(long id,int minutes,string state,DateOnly date,long? replacement=null)=>new(id,"26-0001","Design","Time",date,minutes,null,null,"Synthetic",state,ReplacementId:replacement);
  var actual=new[]{Time(1,150,"Approved",monday),Time(2,90,"Submitted",monday.AddDays(1)),Time(3,60,"Rejected",monday,4),Time(4,45,"Approved",monday),Time(5,15,"Invalidated",monday),Time(6,60,"Approved",monday.AddDays(7)),new OwnWorkSubmission(7,"26-0001","Design","Expense",monday,null,150m,"Travel","Synthetic","Approved")};
  var office=new[]{new OwnOverheadTime(1,monday,30,"Administration","Synthetic","Approved"),new OwnOverheadTime(2,monday.AddDays(1),60,"Training","Synthetic","Submitted"),new OwnOverheadTime(3,monday,120,"Administration","Synthetic","Rejected")};
  var week=TimesheetWeekSummary.Create(monday,actual,office);
  check(week.ActualMinutes==375&&week.ApprovedMinutes==225&&week.PendingMinutes==150,"weekly actual totals exclude expenses, rejected, invalidated and out-of-week facts");
  check(week.Days[0].ProjectMinutes==195&&week.Days[0].OfficeMinutes==30&&week.Days[1].ActualMinutes==150&&week.Rows.Sum(r=>r.TotalMinutes)==375,"weekly project and office totals reconcile at minute precision");
  Invalid(()=>TimesheetWeekSummary.Create(monday,new[]{actual[0],actual[0]},office),"duplicate project facts cannot inflate weekly totals");
  check(TimesheetWeekSummary.Create(monday,Array.Empty<OwnWorkSubmission>(),Array.Empty<OwnOverheadTime>()).ActualMinutes==0,"empty timesheet week has zero actual minutes");
 }
}
