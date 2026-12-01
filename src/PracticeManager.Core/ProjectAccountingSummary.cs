namespace PracticeManager.Core;

// Exact, explicit project reference convention: YY-NNNN / external invoice number.
// A customer link by itself never attributes an invoice to a project.
public sealed record ProjectAccountingSummary(string Outcome,IReadOnlyList<CollectionInvoice>? Invoices=null,
 DateTimeOffset? ObservedUtc=null,int UnassignedCustomerInvoices=0)
{
 public decimal? Invoiced=>Invoices?.Sum(x=>x.Amount);
 public decimal? Outstanding=>Invoices?.Sum(x=>x.Outstanding);
 // Reductions can include payments, credits or adjustments; never call this cash collected.
 public decimal? BalanceReductions=>Invoiced-Outstanding;
 public bool CompleteProjectCoverage=>Outcome=="ObservedForReview"&&UnassignedCustomerInvoices==0;
}
public static class ProjectAccountingAttribution
{
 public static ProjectAccountingSummary Select(string projectNumber,Guid customer,CollectionPreview observation)
 {
  if(projectNumber==null||!System.Text.RegularExpressions.Regex.IsMatch(projectNumber,@"\A[0-9]{2}-[0-9]{4}\z")||customer==Guid.Empty)return new("ProjectScopeRequired");
  if(observation.Outcome!="ObservedForReview"||observation.Invoices==null||observation.ObservedUtc==null)return new(observation.Outcome=="ObservedForReview"?"IncompleteObservation":observation.Outcome);
  var rows=observation.Invoices;
  if(rows.Count>100||rows.Select(x=>x.Key).Distinct().Count()!=rows.Count||
   rows.Any(x=>x.Key==Guid.Empty||x.CustomerKey==null||x.CustomerKey==Guid.Empty||x.Amount<0||x.Outstanding<0||x.Outstanding>x.Amount||decimal.Round(x.Amount,2)!=x.Amount||decimal.Round(x.Outstanding,2)!=x.Outstanding))return new("InvalidObservation");
  var selected=new List<CollectionInvoice>();int unassigned=0;
  var references=new HashSet<string>(StringComparer.Ordinal);
  foreach(var row in rows.Where(x=>x.CustomerKey==customer))
  {
   var reference=row.Reference??"";
   var match=System.Text.RegularExpressions.Regex.Match(reference,@"\A([0-9]{2}-[0-9]{4}) / (\S[^\r\n]*)\z",System.Text.RegularExpressions.RegexOptions.CultureInvariant);
   if(!match.Success||reference!=reference.Trim()||reference.Length>180||reference.Any(char.IsControl)){unassigned++;continue;}
   if(match.Groups[1].Value!=projectNumber)continue;
   if(!references.Add(reference))return new("DuplicateProjectReference");
   selected.Add(row);
  }
  return new("ObservedForReview",selected.OrderBy(x=>x.Issued).ThenBy(x=>x.Reference,StringComparer.Ordinal).ToArray(),observation.ObservedUtc,unassigned);
 }
}
