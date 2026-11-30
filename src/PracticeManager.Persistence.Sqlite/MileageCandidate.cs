using System.Text.Json;
using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed record MileageRate(int Revision,DateOnly EffectiveOn,decimal DollarsPerMile);
public sealed record MileageInput(Guid OperationKey,long AccessId,DateOnly Date,decimal Miles,string Description);
public sealed record MileageTrip(decimal Miles);
public sealed record MileageDetails(decimal Miles,decimal DollarsPerMile,decimal Reimbursement,DateOnly EffectiveOn);
public sealed partial class LocalPractice
{
 const string MileageRatePrefix="MileageRate:",MileageEvidencePrefix="MileageEvidence:";
 sealed record MileageEvidence(Guid OperationKey,decimal Miles,MileageRate Rate,decimal Amount);
 private IReadOnlyList<MileageRate> ReadMileageRates(SqliteConnection c,SqliteTransaction t)
 {
  using var q=Command(c,t,"SELECT action FROM audit_events WHERE entity='Firm' AND entity_id=1 AND action LIKE 'MileageRate:%' ORDER BY id LIMIT 1001");
  using var r=q.ExecuteReader();var rows=new List<MileageRate>();
  while(r.Read())
  {
   var action=r.GetString(0);if(action.Length>1024||rows.Count>=1000)throw new ArgumentException("Mileage rate history requires review.");
   var next=JsonSerializer.Deserialize<MileageRate>(action[MileageRatePrefix.Length..])??throw new ArgumentException("Invalid mileage rate history.");
   if(next.Revision!=rows.Count+1||next.EffectiveOn.Year<1900||next.DollarsPerMile<=0||next.DollarsPerMile>100||decimal.Round(next.DollarsPerMile,4)!=next.DollarsPerMile||(rows.Count>0&&next.EffectiveOn<=rows[^1].EffectiveOn))throw new ArgumentException("Invalid mileage rate revision.");
   rows.Add(next);
  }
  return rows.AsReadOnly();
 }
 public IReadOnlyList<MileageRate> ReadMileageRateHistory()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireWeeklyDraftCandidate(c,t);RequireAdministration(c,t);
  return ReadMileageRates(c,t);
 }
 public MileageRate AddMileageRate(int expectedRevision,DateOnly effective,decimal rate)
 {
  if(effective.Year<1900||rate<=0||rate>100||decimal.Round(rate,4)!=rate)throw new ArgumentException("Enter a positive USD per-mile rate, up to four decimal places.");
  using var c=Open();using var t=c.BeginTransaction(deferred:false);RequireWeeklyDraftCandidate(c,t);var actor=RequireAdministration(c,t);
  var rates=ReadMileageRates(c,t);
  if(rates.Count!=expectedRevision||rates.Count>=1000)throw new ArgumentException("Rate history changed. Reload.");
  if(rates.Count>0&&(effective<=rates[^1].EffectiveOn||effective<=DateOnly.FromDateTime(DateTime.Today)))throw new ArgumentException("New rates must take effect after today and after the last rate. Existing rates are retained.");
  var next=new MileageRate(rates.Count+1,effective,rate);
  Audit(c,t,actor,MileageRatePrefix+JsonSerializer.Serialize(next),"Firm",1);t.Commit();return next;
 }
 private MileageEvidence? ReadMileageEvidence(SqliteConnection c,SqliteTransaction t,long id)
 {
  using var q=Command(c,t,"SELECT action FROM audit_events WHERE entity='WorkSubmission' AND entity_id=$i AND action LIKE 'MileageEvidence:%' ORDER BY id LIMIT 2",("$i",id));
  using var r=q.ExecuteReader();if(!r.Read())return null;
  var action=r.GetString(0);if(action.Length>2048)throw new ArgumentException("Mileage evidence requires review.");
  var e=JsonSerializer.Deserialize<MileageEvidence>(action[MileageEvidencePrefix.Length..])??throw new ArgumentException("Invalid mileage evidence.");
  if(r.Read()||e.Rate==null||e.OperationKey==Guid.Empty||e.Miles<=0||e.Miles>10000||decimal.Round(e.Miles,2)!=e.Miles||e.Rate.DollarsPerMile<=0||e.Amount<=0||e.Amount!=decimal.Round(e.Miles*e.Rate.DollarsPerMile,2,MidpointRounding.AwayFromZero))throw new ArgumentException("Invalid mileage evidence.");
  return e;
 }
 public MileageTrip? ReadMyMileageDetails(long id)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireWeeklyDraftCandidate(c,t);var employee=OwnEmployee(c,t);
  if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM work_submissions WHERE id=$i AND employee_id=$e AND kind='Expense'",("$i",id),("$e",employee)))!=1)throw new UnauthorizedAccessException("Own expense required.");
  var e=ReadMileageEvidence(c,t,id);return e==null?null:new(e.Miles);
 }
 // Financial review is separate from the employee's trip record. No payment is implied.
 public MileageDetails? ReadMileageFinancialDetails(long id)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireWeeklyDraftCandidate(c,t);RequireWorkReview(c,t,"Work.Review");Require(c,t,"Billing.Rates");
  var e=ReadMileageEvidence(c,t,id);return e==null?null:new(e.Miles,e.Rate.DollarsPerMile,e.Amount,e.Rate.EffectiveOn);
 }
 public long SubmitMileageCandidate(MileageInput input,long? original=null)
 {
  ArgumentNullException.ThrowIfNull(input);
  if(input.OperationKey==Guid.Empty||input.Miles<=0||input.Miles>10000||decimal.Round(input.Miles,2)!=input.Miles)throw new ArgumentException("Enter positive business miles, up to two decimal places.");
  using var c=Open();using var t=c.BeginTransaction(deferred:false);RequireWeeklyDraftCandidate(c,t);var employee=OwnEmployee(c,t);var actor=Require(c,t,"Work.Own");
  var existing=Scalar(c,t,"SELECT id FROM work_submissions WHERE operation_key=$k AND employee_id=$e AND submitted_by=$a",("$k",input.OperationKey.ToString("D")),("$e",employee),("$a",actor));
  var previous=original.HasValue?ReadMileageEvidence(c,t,original.Value):null;
  if(original.HasValue&&previous==null)throw new ArgumentException("Select an original mileage record.");
  MileageEvidence? retry=null;
  if(existing is long existingId)
  {
   retry=ReadMileageEvidence(c,t,existingId)??throw new ArgumentException("Operation conflict.");
   if(retry.OperationKey!=input.OperationKey||retry.Miles!=input.Miles)throw new ArgumentException("Operation conflict.");
  }
  var rate=retry?.Rate??previous?.Rate??ReadMileageRates(c,t).LastOrDefault(x=>x.EffectiveOn<=input.Date)??throw new ArgumentException("No company mileage rate for this date. Contact your administrator.");
  var amount=decimal.Round(input.Miles*rate.DollarsPerMile,2,MidpointRounding.AwayFromZero);
  var id=SubmitDirectExpenseCore(c,t,employee,actor,new(input.OperationKey,input.AccessId,"Mileage",input.Date,amount,"Travel",input.Description),original);
  if(retry==null)Audit(c,t,actor,MileageEvidencePrefix+JsonSerializer.Serialize(new MileageEvidence(input.OperationKey,input.Miles,rate,amount)),"WorkSubmission",id);
  t.Commit();return id;
 }
}
