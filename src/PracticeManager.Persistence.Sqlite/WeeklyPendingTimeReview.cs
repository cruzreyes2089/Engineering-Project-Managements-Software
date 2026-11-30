using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed record WeeklyReviewEmployee(long Id,string Label);
public sealed record WeeklyPendingTimeRow(long Id,bool Office,DateOnly Date,string Project,string Activity,int Minutes,string Description)
{
 public decimal Hours=>Minutes/60m;
}
public sealed record WeeklyPendingTime(long EmployeeId,DateOnly Monday,IReadOnlyList<WeeklyPendingTimeRow> Rows)
{
 public int TotalMinutes=>Rows.Sum(x=>x.Minutes);
 public decimal Hours=>TotalMinutes/60m;
}
public sealed partial class LocalPractice
{
 public IReadOnlyList<WeeklyReviewEmployee> ReadWeeklyReviewEmployees(DateOnly monday)
 {
  ValidateDraftWeek(monday);
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireWorkReview(c,t,"Work.Review");
  using var q=Command(c,t,@"SELECT e.id,e.employee_no||' — '||trim(e.first_name||' '||e.last_name) FROM employees e WHERE EXISTS(SELECT 1 FROM work_submissions s WHERE s.employee_id=e.id AND s.kind='Time' AND s.work_date BETWEEN $a AND $b AND NOT EXISTS(SELECT 1 FROM work_reviews r WHERE r.submission_id=s.id)) OR EXISTS(SELECT 1 FROM overhead_time s WHERE s.employee_id=e.id AND s.work_date BETWEEN $a AND $b AND NOT EXISTS(SELECT 1 FROM overhead_reviews r WHERE r.submission_id=s.id)) ORDER BY e.last_name,e.first_name,e.id LIMIT 501",("$a",PlanDate(monday)),("$b",PlanDate(monday.AddDays(6))));
  using var r=q.ExecuteReader();var rows=new List<WeeklyReviewEmployee>();while(r.Read()){if(rows.Count==500)throw new ArgumentException("Weekly employee review limit exceeded.");rows.Add(new(r.GetInt64(0),r.GetString(1)));}
  return rows.AsReadOnly();
 }
 public WeeklyPendingTime ReadWeeklyPendingTime(long employee,DateOnly monday)
 {
  ValidateDraftWeek(monday);
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireWorkReview(c,t,"Work.Review");
  return ReadWeeklyPendingTime(c,t,employee,monday);
 }
 private WeeklyPendingTime ReadWeeklyPendingTime(SqliteConnection c,SqliteTransaction t,long employee,DateOnly monday)
 {
  if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM employees WHERE id=$e",("$e",employee)))!=1)throw new ArgumentException("Employee unavailable.");
  var start=PlanDate(monday);var end=PlanDate(monday.AddDays(6));var rows=new List<WeeklyPendingTimeRow>();
  using(var q=Command(c,t,@"SELECT s.id,s.work_date,p.project_no,h.activity,s.minutes,s.description FROM work_submissions s"+WorkSubmissionTargetJoin(c,t)+@" JOIN projects p ON p.id=h.project_id WHERE s.employee_id=$e AND s.kind='Time' AND s.work_date BETWEEN $a AND $b AND NOT EXISTS(SELECT 1 FROM work_reviews r WHERE r.submission_id=s.id) AND NOT EXISTS(SELECT 1 FROM work_invalidations z WHERE z.submission_id=s.id) ORDER BY s.work_date,s.id LIMIT 501",("$e",employee),("$a",start),("$b",end)))
  using(var r=q.ExecuteReader())while(r.Read()){if(rows.Count==500)throw new ArgumentException("Weekly review limit exceeded.");rows.Add(new(r.GetInt64(0),false,ReadPlanDate(r.GetString(1)),r.GetString(2),r.GetString(3),r.GetInt32(4),r.GetString(5)));}
  using(var q=Command(c,t,@"SELECT s.id,s.work_date,s.category,s.minutes,s.description FROM overhead_time s WHERE s.employee_id=$e AND s.work_date BETWEEN $a AND $b AND NOT EXISTS(SELECT 1 FROM overhead_reviews r WHERE r.submission_id=s.id) AND NOT EXISTS(SELECT 1 FROM overhead_invalidations z WHERE z.submission_id=s.id) ORDER BY s.work_date,s.id LIMIT 501",("$e",employee),("$a",start),("$b",end)))
  using(var r=q.ExecuteReader())while(r.Read()){if(rows.Count==500)throw new ArgumentException("Weekly review limit exceeded.");rows.Add(new(r.GetInt64(0),true,ReadPlanDate(r.GetString(1)),"Office",r.GetString(2),r.GetInt32(3),r.GetString(4)));}
  return new(employee,monday,Array.AsReadOnly(rows.OrderBy(x=>x.Date).ThenBy(x=>x.Office).ThenBy(x=>x.Id).ToArray()));
 }
 // Review the exact visible pending facts, not an unreviewed future addition.
 // This is grouped review, not a payroll lock or a complete-week certification.
 public int ReviewWeeklyPendingTime(WeeklyPendingTime expected,bool approve,string note,bool confirmOwnerException=false)
 {
  ArgumentNullException.ThrowIfNull(expected);ValidateDraftWeek(expected.Monday);
  if(expected.Rows==null)throw new ArgumentException("Load pending time first.");
  var selected=expected.Rows.Take(501).ToArray();
  if(selected.Length is <1 or >500||selected.Any(x=>x==null))throw new ArgumentException("Select pending time to review.");
  var reason=Validation.Text(note,1000,"Weekly review evidence",true);
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireWorkReview(c,t,"Work.Review");
  var current=ReadWeeklyPendingTime(c,t,expected.EmployeeId,expected.Monday);
  if(!current.Rows.SequenceEqual(selected))throw new ArgumentException("Pending hours changed. Refresh and review the updated entries.");
  var decision=approve?"Approved":"Rejected";
  foreach(var row in current.Rows)
  {
   var outcome=row.Office?ReviewOverheadTimeCore(c,t,actor,row.Id,approve,reason,confirmOwnerException):ReviewWorkCore(c,t,actor,row.Id,approve,reason,confirmOwnerException);
   if(outcome!=decision)throw new ArgumentException("A pending entry changed. Refresh the weekly review.");
  }
  Audit(c,t,actor,approve?"ApproveWeeklyPendingTime":"ReturnWeeklyPendingTime","Employee",expected.EmployeeId);
  t.Commit();return current.Rows.Count;
 }
}
