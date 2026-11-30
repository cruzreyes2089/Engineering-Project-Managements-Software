using PracticeManager.Core;
namespace PracticeManager.Persistence;
public sealed record WeeklyTimeBatch(DateOnly Monday,IReadOnlyList<DirectTimeInput> Project,IReadOnlyList<OverheadTimeInput> Office);
public sealed record WeeklyTimeBatchResult(IReadOnlyList<long> ProjectIds,IReadOnlyList<long> OfficeIds);
public sealed partial class LocalPractice
{
 // A batch is new actual time, not replacement of existing saved records.
 // Reuse immutable operation keys for safe retry after a lost response.
 public WeeklyTimeBatchResult SubmitMyWeeklyTime(WeeklyTimeBatch batch)
 {
  ArgumentNullException.ThrowIfNull(batch);
  if(batch.Project==null||batch.Office==null||batch.Monday.DayOfWeek!=DayOfWeek.Monday||batch.Monday.DayNumber>DateOnly.MaxValue.DayNumber-6)throw new ArgumentException("Select a complete display week.");
  var project=batch.Project.Take(501).ToArray();var office=batch.Office.Take(501).ToArray();
  if(project.Length+office.Length is <1 or >500||project.Any(x=>x==null)||office.Any(x=>x==null))throw new ArgumentException("Enter 1–500 actual time rows.");
  var sunday=batch.Monday.AddDays(6);
  var keys=project.Select(x=>x.OperationKey).Concat(office.Select(x=>x.OperationKey)).ToArray();
  if(keys.Any(x=>x==Guid.Empty)||keys.Distinct().Count()!=keys.Length||project.Select(x=>x.Date).Concat(office.Select(x=>x.Date)).Any(d=>d<batch.Monday||d>sunday))
   throw new ArgumentException("Use distinct operation keys and dates within the selected week.");
  using var c=Open();using var t=c.BeginTransaction(deferred:false);
  var employee=OwnEmployee(c,t);var actor=Require(c,t,"Work.Own");
  if(project.Length>0)RequireDirectLedgerCandidate(c,t);
  var projectIds=project.Select(x=>SubmitDirectTimeCandidateCore(c,t,employee,actor,x,null)).ToArray();
  var officeIds=office.Select(x=>SubmitOverheadCore(c,t,employee,actor,x,null,false)).ToArray();
  t.Commit();
  return new(Array.AsReadOnly(projectIds),Array.AsReadOnly(officeIds));
 }
}
