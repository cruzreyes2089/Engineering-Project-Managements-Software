using System.Text.Json;
using System.Text.RegularExpressions;

namespace PracticeManager.Core;

// Dedicated invoice Project Number field preferred; historical YY-NNNN / invoice
// references remain supported. Customer identity is always required.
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
 public const string FieldName="Project Number";
 static bool ValidProject(string? number)=>number!=null&&Regex.IsMatch(number,@"\A[0-9]{2}-[0-9]{4}\z",RegexOptions.CultureInvariant);
 // Manager API2 invoice-header text custom fields are keyed by definition UUID.
 // Never infer the field from another value, a label in the invoice, or a line item.
 internal static bool TryReadProjectField(JsonElement detail,Guid key,out string? value)
 {
  value=null;
  if(key==Guid.Empty||detail.ValueKind!=JsonValueKind.Object)return false;
  if(!detail.TryGetProperty("CustomFields2",out var fields)||fields.ValueKind==JsonValueKind.Null)return true;
  if(fields.ValueKind!=JsonValueKind.Object)return false;
  if(!fields.TryGetProperty("Strings",out var strings)||strings.ValueKind==JsonValueKind.Null)return true;
  if(strings.ValueKind!=JsonValueKind.Object)return false;
  var found=false;
  foreach(var entry in strings.EnumerateObject())
  {
   if(!Guid.TryParseExact(entry.Name,"D",out var id))return false;
   if(id!=key)continue;
   if(found||entry.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))return false;
   found=true;
   if(entry.Value.ValueKind==JsonValueKind.String){var text=entry.Value.GetString();if(text?.Length>180)return false;value=string.IsNullOrEmpty(text)?null:text;}
  }
  return true;
 }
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
   if(string.IsNullOrWhiteSpace(reference)||reference!=reference.Trim()||reference.Length>180||reference.Any(char.IsControl)){unassigned++;continue;}
   string? assigned;
   if(row.ProjectNumberField!=null)
   {
    if(!ValidProject(row.ProjectNumberField)){unassigned++;continue;}
    if(match.Success&&match.Groups[1].Value!=row.ProjectNumberField)return new("ConflictingProjectTags");
    assigned=row.ProjectNumberField;
   }
   else assigned=match.Success?match.Groups[1].Value:null;
   if(assigned==null){unassigned++;continue;}
   if(assigned!=projectNumber)continue;
   if(!references.Add(reference))return new("DuplicateProjectReference");
   selected.Add(row);
  }
  return new("ObservedForReview",selected.OrderBy(x=>x.Issued).ThenBy(x=>x.Reference,StringComparer.Ordinal).ToArray(),observation.ObservedUtc,unassigned);
 }
}
