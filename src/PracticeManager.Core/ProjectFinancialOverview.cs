namespace PracticeManager.Core;

// Management overview, not an accounting statement. The selected reporting
// period applies to invoice issue dates and approved operational work dates.
// Outstanding balances are current observations, never historical balances.
public sealed record ProjectFinancialOverview(ProjectFinancialReport Costs,
 ProjectAccountingSummary Accounting,decimal? TaggedInvoicesIssuedInPeriod,
 decimal? CurrentOutstandingOnPeriodInvoices,decimal? BilledLessRecordedDirectCost)
{
 public bool CompleteTaggedCoverage=>Accounting.CompleteProjectCoverage;
 public static ProjectFinancialOverview Combine(ProjectFinancialReport costs,ProjectAccountingSummary accounting)
 {
  if(costs.Start>costs.End||costs.ApprovedExpenseCost<0||costs.EstimatedLaborCost<0||
     costs.MissingCostRates<0)throw new ArgumentException("Invalid project cost report.");
  if(accounting.Outcome!="ObservedForReview"||accounting.Invoices==null||accounting.ObservedUtc==null)
   return new(costs,accounting,null,null,null);
  var rows=accounting.Invoices.Where(x=>x.Issued>=costs.Start&&x.Issued<=costs.End).ToArray();
  var issued=rows.Sum(x=>x.Amount);
  var outstanding=rows.Sum(x=>x.Outstanding);
  // The difference includes gross invoice amounts and estimated direct costs,
  // not earned revenue, cash flow or net profit; no tax or overhead assumption.
  decimal? difference=accounting.CompleteProjectCoverage&&costs.MissingCostRates==0&&costs.TotalOperationalCost.HasValue
   ?issued-costs.TotalOperationalCost.Value:null;
  return new(costs,accounting,issued,outstanding,difference);
 }
}
