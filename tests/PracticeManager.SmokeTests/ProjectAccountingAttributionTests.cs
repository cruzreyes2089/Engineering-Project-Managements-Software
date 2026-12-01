using PracticeManager.Core;
internal static class ProjectAccountingAttributionTests
{
 public static void Run(Action<bool,string> check)
 {
  var client=Guid.NewGuid();var other=Guid.NewGuid();var utc=DateTimeOffset.UtcNow;var date=new DateOnly(2026,11,30);
  CollectionInvoice Row(string reference,Guid customer,decimal amount,decimal outstanding)=>new(Guid.NewGuid(),reference,date,amount,outstanding,customer);
  var a=Row("26-0001 / INV-001",client,1200m,500m);
  var b=Row("26-0002 / INV-002",client,3000m,2000m);
  var c=Row("26-0001 / INV-003",other,900m,900m);
  var d=Row("INV-004",client,100m,100m);
  CollectionPreview Obs(params CollectionInvoice[] rows)=>new("ObservedForReview",rows,utc);
  var result=ProjectAccountingAttribution.Select("26-0001",client,Obs(a,b,c,d));
  check(result.Invoices?.Single().Key==a.Key&&result.Invoiced==1200m&&result.Outstanding==500m&&result.BalanceReductions==700m,"project invoice attribution requires exact project and linked customer");
  check(result.UnassignedCustomerInvoices==1&&!result.CompleteProjectCoverage,"unassigned invoice prevents complete project coverage");
  check(ProjectAccountingAttribution.Select("26-0001",client,Obs(a,a with{Key=Guid.NewGuid()})).Outcome=="DuplicateProjectReference","duplicate project reference rejected");
  check(ProjectAccountingAttribution.Select("26-0001",client,Obs(a,a)).Outcome=="InvalidObservation","duplicate invoice identity rejected");
  check(ProjectAccountingAttribution.Select("26-0001",client,Obs(a with{Outstanding=1201m})).Invoiced==null,"invalid outstanding amount withheld");
  check(ProjectAccountingAttribution.Select("26-0001",client,new("CollectionRegisterIncompleteOrInvalid")).Invoiced==null,"incomplete acquisition never displays zero as verified");
  check(ProjectAccountingAttribution.Select("26-0001",client,Obs(b,c)).Invoiced==0m,"other project and customer invoices excluded");
  check(ProjectAccountingAttribution.Select("26-0001",client,Obs(a with{Reference="26-00010 / INV-001"})).UnassignedCustomerInvoices==1,"partial project number not matched");
  var fieldOnly=a with{Reference="INV-001",ProjectNumberField="26-0001"};
  check(ProjectAccountingAttribution.Select("26-0001",client,Obs(fieldOnly)).Invoiced==1200m,"dedicated header field attributes invoice independently of reference");
  check(ProjectAccountingAttribution.Select("26-0001",client,Obs(fieldOnly with{CustomerKey=other})).Invoiced==0m,"custom project field never bypasses linked customer");
  check(ProjectAccountingAttribution.Select("26-0001",client,Obs(fieldOnly with{ProjectNumberField="26-0002"})).Invoiced==0m,"custom field for different project excluded");
  check(ProjectAccountingAttribution.Select("26-0001",client,Obs(a with{ProjectNumberField="26-0002"})).Outcome=="ConflictingProjectTags","conflicting custom field and historical reference withhold financial totals");
  check(ProjectAccountingAttribution.Select("26-0001",client,Obs(a with{ProjectNumberField="26-00010"})).UnassignedCustomerInvoices==1,"invalid dedicated field never silently falls back to legacy reference");
  check(ProjectAccountingAttribution.Select("26-0001",client,Obs(a with{ProjectNumberField="26-0001"})).Invoices?.Count==1,"matching old and new tags count invoice once");
  var fieldKey=Guid.NewGuid();var otherKey=Guid.NewGuid();
  using(var doc=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new{CustomFields2=new{Strings=new Dictionary<string,string>{{fieldKey.ToString("D"),"26-0001"},{otherKey.ToString("D"),"26-9999"}}}})))
   check(ProjectAccountingAttribution.TryReadProjectField(doc.RootElement,fieldKey,out var value)&&value=="26-0001","read only exact definition UUID from invoice header");
  using(var doc=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new{Lines=new[]{new{CustomFields2=new{Strings=new Dictionary<string,string>{{fieldKey.ToString("D"),"26-0001"}}}}}})))
   check(ProjectAccountingAttribution.TryReadProjectField(doc.RootElement,fieldKey,out var value)&&value==null,"line-level field does not identify invoice header project");
  using(var doc=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new{CustomFields2=new{Strings=new Dictionary<string,int>{{fieldKey.ToString("D"),260001}}}})))
   check(!ProjectAccountingAttribution.TryReadProjectField(doc.RootElement,fieldKey,out _),"nontext project field rejected");
  var prior=Row("26-0001 / INV-005",client,300m,50m) with{Issued=date.AddDays(-31)};
  var costs=new ProjectFinancialReport("26-0001",date.AddDays(-30),date,600,480,120,0,350m,0,100m,0,600m,0);
  var complete=ProjectAccountingAttribution.Select("26-0001",client,Obs(a,b,c,prior));
  var overview=ProjectFinancialOverview.Combine(costs,complete);
  check(overview.TaggedInvoicesIssuedInPeriod==1200m&&overview.CurrentOutstandingOnPeriodInvoices==500m,"financial overview matches invoice issue dates to cost reporting period");
  check(overview.BilledLessRecordedDirectCost==750m,"financial overview subtracts recorded labor and expense once without adding internal worksheets");
  check(overview.Accounting.Outstanding==550m,"all-date observed balances remain separate from period invoice balances");
  check(ProjectFinancialOverview.Combine(costs,result).BilledLessRecordedDirectCost==null,"unassigned invoices withhold billed less direct cost metric");
  check(ProjectFinancialOverview.Combine(costs with{EstimatedLaborCost=null,MissingCostRates=1},complete).BilledLessRecordedDirectCost==null,"missing labor rates withhold financial comparison");
  var unavailable=ProjectFinancialOverview.Combine(costs,new("NotConfigured"));
  check(unavailable.TaggedInvoicesIssuedInPeriod==null&&unavailable.Costs.TotalOperationalCost==450m&&unavailable.BilledLessRecordedDirectCost==null,"unavailable accounting retains local costs without assuming zero revenue");
 }
}
