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
 }
}
