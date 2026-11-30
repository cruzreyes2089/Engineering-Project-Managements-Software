using PracticeManager.Core;
namespace PracticeManager.Persistence;
public sealed partial class LocalPractice
{
 const string EmployeeTimeReportGrant="Reports.EmployeeTime";
 public bool CanReadEmployeeTimeReport()=>Can("Employees.View")&&Can("Projects.View")&&Can("Clients.View")&&(Can(EmployeeTimeReportGrant)||(Can("Reports.Operations")&&Can("Work.Review")));
 private long RequireEmployeeTimeReport(Microsoft.Data.Sqlite.SqliteConnection c,Microsoft.Data.Sqlite.SqliteTransaction t)
 {
  RequireProjectView(c,t);Require(c,t,"Employees.View");
  try{return Require(c,t,EmployeeTimeReportGrant);}catch(UnauthorizedAccessException){Require(c,t,"Reports.Operations");return Require(c,t,"Work.Review");}
 }
 public EmployeeTimeReport ReadEmployeeTimeReport(EmployeeTimeFilter filter)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);
  RequireEmployeeTimeReport(c,t);
  return ReadEmployeeTimeReportCore(c,t,filter);
 }
 public IReadOnlyList<EmployeeHoursSummary> ReadEmployeeHoursSummary(EmployeeTimeFilter filter)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireEmployeeTimeReport(c,t);return ReadEmployeeHoursSummaryCore(c,t,ReadEmployeeTimeReportCore(c,t,filter));
 }
 private IReadOnlyList<EmployeeHoursSummary> ReadEmployeeHoursSummaryCore(Microsoft.Data.Sqlite.SqliteConnection c,Microsoft.Data.Sqlite.SqliteTransaction t,EmployeeTimeReport report)
 {
  var f=report.Filter;if(f.ProjectId.HasValue||f.Status!="All")throw new ArgumentException("Select all projects plus overhead and all review statuses for the employee hours summary.");
  var byEmployee=EmployeeHoursSummary.From(report).ToDictionary(x=>x.EmployeeId);
  var people=new List<(long Id,string Number,string Name,bool Active)>();using(var q=Command(c,t,"SELECT id,employee_no,trim(first_name||' '||last_name),active FROM employees WHERE ($e IS NULL OR id=$e) ORDER BY last_name,first_name,id LIMIT 501",("$e",f.EmployeeId)))using(var row=q.ExecuteReader()){while(row.Read()){if(people.Count==500)throw new ArgumentException("Narrow employee filters.");people.Add((row.GetInt64(0),row.GetString(1),row.GetString(2),row.GetInt64(3)==1));}}
  var result=new List<EmployeeHoursSummary>();foreach(var e in people){var usage=ReadLeaveUsage(c,t,e.Id).Where(x=>x.Input.Date>=f.Start&&x.Input.Date<=f.End).ToArray();if(!byEmployee.TryGetValue(e.Id,out var value)){if(!e.Active&&usage.Length==0&&!f.EmployeeId.HasValue)continue;value=new(e.Id,e.Number,e.Name,0,0,0,0,0);}result.Add(value with{ConfirmedPaidLeaveHours=usage.Where(x=>!x.ReviewChanged).Sum(x=>x.PaidHours),ConfirmedUnpaidLeaveHours=usage.Where(x=>!x.ReviewChanged).Sum(x=>x.UnpaidHours),LeaveHoursNeedingReview=usage.Where(x=>x.ReviewChanged).Sum(x=>x.TotalMinutes)/60m});}return result.AsReadOnly();
 }
 public string PrepareEmployeeTimeReportCsv(EmployeeTimeFilter filter,bool includeAttendance=false,bool includeSummary=false)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);
  var actor=RequireEmployeeTimeReport(c,t);
  var report=ReadEmployeeTimeReportCore(c,t,filter);
  var rows=new List<IReadOnlyList<string?>>{
   new[]{"EMPLOYEE TIME — OPERATIONAL REPORT ONLY; NOT PAYROLL"},
   new[]{"Start","End","Employee ID (blank = all)","Project ID (blank = all plus overhead)","Review status"},
   new[]{SafeCsv.Date(filter.Start),SafeCsv.Date(filter.End),SafeCsv.Number(filter.EmployeeId),SafeCsv.Number(filter.ProjectId),filter.Status},
   new[]{"Approved minutes","Pending minutes","Rejected minutes","Invalidated minutes"},
   new[]{SafeCsv.Number(report.ApprovedMinutes),SafeCsv.Number(report.PendingMinutes),SafeCsv.Number(report.RejectedMinutes),SafeCsv.Number(report.InvalidatedMinutes)},
   new[]{"Source","Record ID","Employee number","Employee","Project number","Task or category","Work date","Minutes","Status","Decimal hours"}
  };
  rows.AddRange(report.Rows.Select(x=>(IReadOnlyList<string?>)new[]{x.Source,SafeCsv.Number(x.SubmissionId),x.EmployeeNumber,x.Employee,x.ProjectNumber,x.TaskOrCategory,SafeCsv.Date(x.WorkDate),SafeCsv.Number(x.Minutes),x.Status,x.Hours.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture)}));
  if(includeAttendance){RequireWorkCorrection(c,t);Require(c,t,"Reports.Operations");var comparison=ReadEmployeeDayComparisonCore(c,t,report);rows.Add(new[]{"ATTENDANCE COMPARISON — closed clock hours minus approved and pending recorded hours; not payroll"});rows.Add(new[]{"Employee","Date","Approved project hours","Approved office hours","Pending hours","Rejected hours","Invalidated hours","Closed clock hours","Open sessions","Difference hours (blank if open)"});string Hours(decimal value)=>value.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture);rows.AddRange(comparison.Select(x=>(IReadOnlyList<string?>)new[]{x.Employee,SafeCsv.Date(x.Date),Hours(x.ApprovedProjectHours),Hours(x.ApprovedOfficeHours),Hours(x.PendingHours),Hours(x.RejectedHours),Hours(x.InvalidatedHours),Hours(x.ClosedAttendanceHours),SafeCsv.Number(x.OpenAttendanceSessions),x.DifferenceHours.HasValue?Hours(x.DifferenceHours.Value):null}));}
  if(includeSummary){if(filter.ProjectId.HasValue||filter.Status!="All")throw new ArgumentException("Select all projects plus overhead and all review statuses for the employee hours summary.");string H(decimal h)=>h.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture);rows.Add(new[]{"EMPLOYEE HOURS SUMMARY — review approved, pending and rejected hours; not payroll"});rows.Add(new[]{"Employee no.","Employee","Approved project hours","Approved office hours","Approved total hours","Pending hours","Rejected hours","Invalidated hours","Confirmed paid leave hours","Confirmed unpaid leave hours","Leave hours needing review"});rows.AddRange(ReadEmployeeHoursSummaryCore(c,t,report).Select(x=>(IReadOnlyList<string?>)new[]{x.EmployeeNumber,x.Employee,H(x.ProjectHours),H(x.OfficeHours),H(x.ApprovedHours),H(x.PendingHours),H(x.RejectedHours),H(x.InvalidatedHours),H(x.ConfirmedPaidLeaveHours),H(x.ConfirmedUnpaidLeaveHours),H(x.LeaveHoursNeedingReview)}));}
  var csv=SafeCsv.Build(rows);
  Audit(c,t,actor,"PrepareEmployeeTimeExport","Firm",1);t.Commit();return csv;
 }
 private static EmployeeTimeReport ReadEmployeeTimeReportCore(Microsoft.Data.Sqlite.SqliteConnection c,Microsoft.Data.Sqlite.SqliteTransaction t,EmployeeTimeFilter filter)
 {
  DateRange(filter.Start,filter.End,366);
  if(filter.Status is not ("All" or "Approved" or "Submitted" or "Rejected" or "Invalidated"))
   throw new ArgumentException("Select a valid time review status.");
  if(filter.EmployeeId.HasValue&&Scalar(c,t,"SELECT id FROM employees WHERE id=$i",("$i",filter.EmployeeId))==null)
   throw new ArgumentException("Employee unavailable.");
  if(filter.ProjectId.HasValue)ProjectRow(c,t,filter.ProjectId.Value);
  // Project and overhead IDs occupy distinct namespaces. No compensation,
  // billing classification, expense amounts, attendance or free-text notes.
  using var q=Command(c,t,@"WITH time_rows AS (
   SELECT 'Project' AS source,s.id AS submission_id,s.employee_id,e.employee_no,trim(e.first_name||' '||e.last_name) AS employee,
   p.id AS project_id,p.project_no,h.activity AS task_or_category,s.work_date,s.minutes,
   CASE WHEN EXISTS(SELECT 1 FROM work_invalidations z WHERE z.submission_id=s.id) THEN 'Invalidated' ELSE coalesce(r.decision,'Submitted') END AS status
   FROM work_submissions s"+WorkSubmissionTargetJoin(c,t)+@"
   JOIN projects p ON p.id=h.project_id JOIN employees e ON e.id=s.employee_id LEFT JOIN work_reviews r ON r.submission_id=s.id
   WHERE s.kind='Time' AND s.work_date BETWEEN $start AND $end AND ($employee IS NULL OR s.employee_id=$employee) AND ($project IS NULL OR p.id=$project)
   UNION ALL
   SELECT 'Overhead',s.id,s.employee_id,e.employee_no,trim(e.first_name||' '||e.last_name),NULL,'',s.category,s.work_date,s.minutes,
   CASE WHEN EXISTS(SELECT 1 FROM overhead_invalidations z WHERE z.submission_id=s.id) THEN 'Invalidated' ELSE coalesce(r.decision,'Submitted') END
   FROM overhead_time s JOIN employees e ON e.id=s.employee_id LEFT JOIN overhead_reviews r ON r.submission_id=s.id
   WHERE $project IS NULL AND s.work_date BETWEEN $start AND $end AND ($employee IS NULL OR s.employee_id=$employee)
  ) SELECT * FROM time_rows WHERE $status='All' OR status=$status
  ORDER BY employee,employee_id,work_date,source,submission_id LIMIT 5001",
  ("$start",PlanDate(filter.Start)),("$end",PlanDate(filter.End)),("$employee",filter.EmployeeId),("$project",filter.ProjectId),("$status",filter.Status));
  using var r=q.ExecuteReader();var rows=new List<EmployeeTimeDetail>();long approved=0,pending=0,rejected=0,invalidated=0;
  while(r.Read())
  {
   if(rows.Count==5000)throw new ArgumentException("Narrow employee time report filters; results exceed 5000 records.");
   var m=r.GetInt32(9);if(m is <1 or >1440)throw new InvalidOperationException("Invalid time evidence.");
   var state=r.GetString(10);
   switch(state){case "Approved":approved+=m;break;case "Submitted":pending+=m;break;case "Rejected":rejected+=m;break;case "Invalidated":invalidated+=m;break;default:throw new InvalidOperationException("Unknown time review status.");}
   rows.Add(new(r.GetString(0),r.GetInt64(1),r.GetInt64(2),r.GetString(3),r.GetString(4),r.IsDBNull(5)?null:r.GetInt64(5),r.GetString(6),r.GetString(7),ReadPlanDate(r.GetString(8)),m,state));
  }
  return new(filter,rows.AsReadOnly(),approved,pending,rejected,invalidated);
 }

 public bool CanReadEmployeeAttendanceComparison()=>CanReadEmployeeTimeReport()&&Can("Work.Review")&&Can("Reports.Operations")&&Can("Work.Correct");
 public IReadOnlyList<EmployeeDayTimeComparison> ReadEmployeeDayComparison(EmployeeTimeFilter filter)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireWorkCorrection(c,t);Require(c,t,"Reports.Operations");
  return ReadEmployeeDayComparisonCore(c,t,ReadEmployeeTimeReportCore(c,t,filter));
 }
 private static IReadOnlyList<EmployeeDayTimeComparison> ReadEmployeeDayComparisonCore(Microsoft.Data.Sqlite.SqliteConnection c,Microsoft.Data.Sqlite.SqliteTransaction t,EmployeeTimeReport report)
 {
  var filter=report.Filter;if(filter.ProjectId.HasValue||filter.Status!="All")throw new ArgumentException("Attendance comparison requires all projects plus overhead and all review statuses.");
  if(filter.End.Year>9998)throw new ArgumentException("Select a supported report date range.");
  long Midnight(DateOnly date)=>new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue,DateTimeKind.Local)).ToUnixTimeSeconds();
  var end=filter.End.AddDays(1);var lower=Midnight(filter.Start);var upper=Midnight(end);
  var days=new Dictionary<(long,DateOnly),EmployeeDayTimeComparison>();
  EmployeeDayTimeComparison Row(long id,string name,DateOnly date)=>days.TryGetValue((id,date),out var row)?row:new(id,name,date,0,0,0,0,0,0,0);
  foreach(var x in report.Rows){var r=Row(x.EmployeeId,x.Employee,x.WorkDate);days[(x.EmployeeId,x.WorkDate)]=x.Status switch{"Approved" when x.Source=="Project"=>r with{ApprovedProjectMinutes=r.ApprovedProjectMinutes+x.Minutes},"Approved"=>r with{ApprovedOfficeMinutes=r.ApprovedOfficeMinutes+x.Minutes},"Submitted"=>r with{PendingMinutes=r.PendingMinutes+x.Minutes},"Rejected"=>r with{RejectedMinutes=r.RejectedMinutes+x.Minutes},"Invalidated"=>r with{InvalidatedMinutes=r.InvalidatedMinutes+x.Minutes},_=>throw new InvalidOperationException("Unknown review state.")};}
  using var q=Command(c,t,@"SELECT a.employee_id,trim(e.first_name||' '||e.last_name),a.clock_in,a.clock_out FROM effective_attendance a JOIN employees e ON e.id=a.employee_id WHERE a.clock_in<$end AND (a.clock_out IS NULL OR a.clock_out>$start) AND ($employee IS NULL OR a.employee_id=$employee) ORDER BY a.clock_in LIMIT 5001",("$start",lower),("$end",upper),("$employee",filter.EmployeeId));
  using var reader=q.ExecuteReader();int count=0;
  while(reader.Read())
  {
   if(++count>5000)throw new ArgumentException("Narrow attendance report range.");var id=reader.GetInt64(0);var name=reader.GetString(1);var from=reader.GetInt64(2);long? to=reader.IsDBNull(3)?null:reader.GetInt64(3);
   var observedUntil=DateTimeOffset.UtcNow.ToUnixTimeSeconds();var effectiveEnd=to??Math.Max(from+1,observedUntil);
   for(var day=filter.Start;day<end;day=day.AddDays(1))
   {
    var seconds=Math.Min(effectiveEnd,Midnight(day.AddDays(1)))-Math.Max(from,Midnight(day));if(seconds<=0)continue;
    var r=Row(id,name,day);days[(id,day)]=to.HasValue?r with{ClosedAttendanceSeconds=r.ClosedAttendanceSeconds+seconds}:r with{OpenAttendanceSessions=r.OpenAttendanceSessions+1};
   }
  }
  return days.Values.OrderBy(x=>x.Employee,StringComparer.OrdinalIgnoreCase).ThenBy(x=>x.EmployeeId).ThenBy(x=>x.Date).ToArray();
 }
}
