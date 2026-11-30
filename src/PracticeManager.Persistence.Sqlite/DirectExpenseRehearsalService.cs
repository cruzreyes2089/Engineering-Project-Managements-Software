using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed record DirectExpenseInput(Guid OperationKey,long AccessId,string Activity,DateOnly Date,decimal Amount,string Category,string Description);
public sealed partial class LocalPractice
{
 // Desktop candidate entry point; still refuses all installed workspaces.
 public bool SupportsDirectExpenses=>SupportsPersistentWeeklyDrafts;
 public long SubmitDirectExpenseRehearsal(DirectExpenseInput input,long? original=null)
 {
  ArgumentNullException.ThrowIfNull(input);
  using var c=Open();using var t=c.BeginTransaction(deferred:false);
  RequireWeeklyDraftCandidate(c,t);var employee=OwnEmployee(c,t);var actor=Require(c,t,"Work.Own");
  if(string.Equals(input.Activity?.Trim(),"Mileage",StringComparison.OrdinalIgnoreCase)||original.HasValue&&ReadMileageEvidence(c,t,original.Value)!=null)throw new ArgumentException("Use the dedicated mileage entry or correction.");
  var id=SubmitDirectExpenseCore(c,t,employee,actor,input,original);t.Commit();return id;
 }
 private long SubmitDirectExpenseCore(SqliteConnection c,SqliteTransaction t,long employee,long actor,DirectExpenseInput input,long? original)
 {
  if(input.OperationKey==Guid.Empty||input.AccessId<=0||input.Date.Year<1900||input.Date>DateOnly.FromDateTime(DateTime.Today)||input.Amount<=0||input.Amount>9999999999.99m||decimal.Round(input.Amount,2)!=input.Amount||!ExpenseCategories.Contains(input.Category)||original is <=0)
   throw new ArgumentException("Enter an authorized project, actual date, positive USD cents and expense category.");
  var activity=Validation.Text(input.Activity,200,"Activity",true);
  var note=Validation.Text(input.Description,1000,"Expense evidence",true);
  var key=input.OperationKey.ToString("D");var date=PlanDate(input.Date);var cents=decimal.ToInt64(input.Amount*100);
  using(var q=Command(c,t,@"SELECT s.id,s.employee_id,s.submitted_by,s.kind,s.work_date,s.amount_cents,s.category,s.description,d.access_id,d.activity,s.replaces_submission_id FROM work_submissions s LEFT JOIN direct_work_activities d ON d.id=s.direct_activity_id WHERE s.operation_key=$k",("$k",key)))
  using(var row=q.ExecuteReader())
  {
   if(row.Read())
   {
    if(row.GetInt64(1)!=employee||row.GetInt64(2)!=actor||row.GetString(3)!="Expense"||row.GetString(4)!=date||row.IsDBNull(5)||row.GetInt64(5)!=cents||ReadCategory(row,6)!=input.Category||row.GetString(7)!=note||row.IsDBNull(8)||row.GetInt64(8)!=input.AccessId||!string.Equals(row.GetString(9),activity,StringComparison.OrdinalIgnoreCase)||ReadOptionalId(row,10)!=original)
     throw new ArgumentException("Operation conflict.");
    return row.GetInt64(0);
   }
  }
  if(Scalar(c,t,"SELECT id FROM overhead_time WHERE operation_key=$k",("$k",key))!=null)throw new ArgumentException("Operation conflict.");
  if(Convert.ToInt64(Scalar(c,t,@"SELECT count(*) FROM direct_work_access_current g WHERE g.id=$i AND g.employee_id=$e AND $d BETWEEN g.valid_from AND coalesce(g.valid_until,'9999-12-31') AND date('now','localtime') BETWEEN g.valid_from AND coalesce(g.valid_until,'9999-12-31')",("$i",input.AccessId),("$e",employee),("$d",date)))!=1)
   throw new ArgumentException("Select a currently authorized project and scope.");
  if(original.HasValue&&Convert.ToInt64(Scalar(c,t,@"SELECT count(*) FROM work_submissions s JOIN direct_work_activities d ON d.id=s.direct_activity_id JOIN work_reviews r ON r.submission_id=s.id WHERE s.id=$o AND s.employee_id=$e AND s.submitted_by=$a AND s.kind='Expense' AND s.work_date=$d AND d.access_id=$i AND d.activity=$n COLLATE NOCASE AND (r.decision='Rejected' OR EXISTS(SELECT 1 FROM work_invalidations z WHERE z.submission_id=s.id)) AND (r.decision='Approved' OR NOT EXISTS(SELECT 1 FROM work_billing_classifications b WHERE b.submission_id=s.id)) AND NOT EXISTS(SELECT 1 FROM work_submissions x WHERE x.replaces_submission_id=s.id) AND (NOT EXISTS(SELECT 1 FROM invoice_draft_lines l WHERE l.source_id=s.id) OR EXISTS(SELECT 1 FROM work_invalidations z WHERE z.submission_id=s.id AND z.allocation_review_hash IS NOT NULL))",("$o",original),("$e",employee),("$a",actor),("$d",date),("$i",input.AccessId),("$n",activity)))!=1)
   throw new ArgumentException("Select own rejected or invalidated expense, original date and activity, without an existing replacement.");
  var target=Scalar(c,t,"SELECT id FROM direct_work_activities WHERE access_id=$i AND activity=$n COLLATE NOCASE",("$i",input.AccessId),("$n",activity));
  if(target==null){Exec(c,t,"INSERT INTO direct_work_activities(access_id,activity,actor_id) VALUES($i,$n,$a)",("$i",input.AccessId),("$n",activity),("$a",actor));target=Last(c,t);}
  try
  {
   Exec(c,t,@"INSERT INTO work_submissions(operation_key,employee_id,direct_activity_id,kind,work_date,amount_cents,category,description,submitted_by,submitted_utc,replaces_submission_id) VALUES($k,$e,$i,'Expense',$d,$c,$cat,$n,$a,$u,$o)",("$k",key),("$e",employee),("$i",target),("$d",date),("$c",cents),("$cat",input.Category),("$n",note),("$a",actor),("$u",UtcNow()),("$o",original));
  }
  catch(SqliteException ex) when(ex.SqliteErrorCode==19){throw new ArgumentException("Expense submission unavailable. Check access, date and previous records.",ex);}
  var id=Last(c,t);Audit(c,t,actor,original.HasValue?"ReplaceDirectExpense":"SubmitDirectExpense","WorkSubmission",id);return id;
 }
}
