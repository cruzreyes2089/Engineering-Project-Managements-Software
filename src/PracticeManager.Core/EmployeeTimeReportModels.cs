namespace PracticeManager.Core;

public sealed record EmployeeTimeFilter(long? EmployeeId,long? ProjectId,DateOnly Start,DateOnly End,string Status);
public sealed record EmployeeTimeDetail(string Source,long SubmissionId,long EmployeeId,string EmployeeNumber,string Employee,
 long? ProjectId,string ProjectNumber,string TaskOrCategory,DateOnly WorkDate,int Minutes,string Status)
{
 public decimal Hours=>Minutes/60m;
}
public sealed record EmployeeTimeReport(EmployeeTimeFilter Filter,IReadOnlyList<EmployeeTimeDetail> Rows,
 long ApprovedMinutes,long PendingMinutes,long RejectedMinutes,long InvalidatedMinutes)
{
 public long RecordedMinutes=>ApprovedMinutes+PendingMinutes+RejectedMinutes+InvalidatedMinutes;
 public long ApprovedProjectMinutes=>Rows.Where(x=>x.Status=="Approved"&&x.Source=="Project").Sum(x=>(long)x.Minutes);
 public long ApprovedOverheadMinutes=>Rows.Where(x=>x.Status=="Approved"&&x.Source=="Overhead").Sum(x=>(long)x.Minutes);
}

public sealed record EmployeeDayTimeComparison(long EmployeeId,string Employee,DateOnly Date,int ApprovedProjectMinutes,int ApprovedOfficeMinutes,int PendingMinutes,int RejectedMinutes,int InvalidatedMinutes,long ClosedAttendanceSeconds,int OpenAttendanceSessions)
{
 public decimal ApprovedProjectHours=>ApprovedProjectMinutes/60m;
 public decimal ApprovedOfficeHours=>ApprovedOfficeMinutes/60m;
 public decimal PendingHours=>PendingMinutes/60m;
 public decimal RejectedHours=>RejectedMinutes/60m;
 public decimal InvalidatedHours=>InvalidatedMinutes/60m;
 public decimal RecordedHours=>(ApprovedProjectMinutes+ApprovedOfficeMinutes+PendingMinutes)/60m;
 public decimal ClosedAttendanceHours=>ClosedAttendanceSeconds/3600m;
 public decimal? DifferenceHours=>OpenAttendanceSessions==0?ClosedAttendanceHours-RecordedHours:null;
}

public sealed record EmployeeHoursSummary(long EmployeeId,string EmployeeNumber,string Employee,decimal ProjectHours,decimal OfficeHours,decimal PendingHours,decimal RejectedHours,decimal InvalidatedHours)
{
 public decimal ApprovedHours=>ProjectHours+OfficeHours;
 public decimal ConfirmedPaidLeaveHours{get;init;}
 public decimal ConfirmedUnpaidLeaveHours{get;init;}
 public decimal LeaveHoursNeedingReview{get;init;}
 public static IReadOnlyList<EmployeeHoursSummary> From(EmployeeTimeReport report)=>report.Rows.GroupBy(x=>new{x.EmployeeId,x.EmployeeNumber,x.Employee}).Select(g=>new EmployeeHoursSummary(g.Key.EmployeeId,g.Key.EmployeeNumber,g.Key.Employee,g.Where(x=>x.Status=="Approved"&&x.Source=="Project").Sum(x=>(decimal)x.Minutes)/60m,g.Where(x=>x.Status=="Approved"&&x.Source=="Overhead").Sum(x=>(decimal)x.Minutes)/60m,g.Where(x=>x.Status=="Submitted").Sum(x=>(decimal)x.Minutes)/60m,g.Where(x=>x.Status=="Rejected").Sum(x=>(decimal)x.Minutes)/60m,g.Where(x=>x.Status=="Invalidated").Sum(x=>(decimal)x.Minutes)/60m)).OrderBy(x=>x.Employee).ThenBy(x=>x.EmployeeId).ToArray();
}
