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
