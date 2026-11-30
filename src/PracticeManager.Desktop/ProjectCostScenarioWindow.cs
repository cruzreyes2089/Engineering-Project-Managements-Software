using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;
internal sealed class ProjectCostScenarioWindow:Window
{
 readonly LocalPractice service;readonly long project;
 readonly TextBox revenue=new(){MaxLength=24},rate=new(){MaxLength=24},future=new(){MaxLength=24};
 readonly TextBlock result=new(){TextWrapping=TextWrapping.Wrap};
 readonly CheckBox includeOverhead=new(){Content="Include additional labor burden and allocated overhead"};
 readonly TextBox burden=new(){MaxLength=24,IsEnabled=false},overhead=new(){MaxLength=24,IsEnabled=false};
 public ProjectCostScenarioWindow(LocalPractice service,long project)
 {
  this.service=service;this.project=project;Title="Restricted project direct-cost scenario";Width=820;Height=660;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  var body=new StackPanel{Margin=new Thickness(18)};
  void Text(string value)=>body.Children.Add(new TextBlock{Text=value,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,4)});
  Text("Read-only USD planning scenario, not accounting profit. Requires current saved effort forecast. Pending time and expenses assumed accepted. Effective-dated recorded cost rates estimate submitted labor; future unsubmitted labor uses your explicit blended cost rate.");
  RequiredFields.Add(body,"Expected total project revenue excluding tax (not invoice draft value)",revenue,true,()=>ValidAmount(revenue)).TextWrapping=TextWrapping.Wrap;
  RequiredFields.Add(body,"Remaining unsubmitted labor cost per hour (include burden if intended)",rate,true,()=>ValidAmount(rate)).TextWrapping=TextWrapping.Wrap;
  RequiredFields.Add(body,"Additional future direct costs not already submitted (consultants, expenses, etc.)",future,true,()=>ValidAmount(future)).TextWrapping=TextWrapping.Wrap;
  Text("Enter all three assumptions explicitly; zero is permitted if assessed. No taxes or posted revenue is inferred.");
  body.Children.Add(includeOverhead);
  var burdenLabel=RequiredFields.Add(body,"Additional labor burden percent — only costs not already in recorded or remaining labor rates",burden,false,()=>includeOverhead.IsChecked!=true||ValidAmount(burden));burdenLabel.TextWrapping=TextWrapping.Wrap;
  var overheadLabel=RequiredFields.Add(body,"Indirect cost per project labor hour — exclude amounts already in direct expenses or labor rates",overhead,false,()=>includeOverhead.IsChecked!=true||ValidAmount(overhead));overheadLabel.TextWrapping=TextWrapping.Wrap;
  Text("Use the same burden convention as the firm overhead review. A historical allocation rate is not automatically a forecast rate.");
  void Toggle(){burden.IsEnabled=overhead.IsEnabled=includeOverhead.IsChecked==true;RequiredFields.MarkRequired(burdenLabel,"Additional labor burden percent — only costs not already in recorded or remaining labor rates",burden.IsEnabled);RequiredFields.MarkRequired(overheadLabel,"Indirect cost per project labor hour — exclude amounts already in direct expenses or labor rates",overhead.IsEnabled);result.Text="";if(!burden.IsEnabled){burden.Clear();overhead.Clear();}RequiredFields.Recheck(burden);RequiredFields.Recheck(overhead);}
  includeOverhead.Checked+=(_,_)=>Toggle();includeOverhead.Unchecked+=(_,_)=>Toggle();
  burden.TextChanged+=(_,_)=>result.Text="";overhead.TextChanged+=(_,_)=>result.Text="";
  var button=new Button{Content="Calculate current scenario"};button.Click+=(_,_)=>Calculate();body.Children.Add(button);body.Children.Add(result);
  Content=new ScrollViewer{Content=body};revenue.TextChanged+=(_,_)=>result.Text="";rate.TextChanged+=(_,_)=>result.Text="";future.TextChanged+=(_,_)=>result.Text="";
  Closed+=(_,_)=>{revenue.Clear();rate.Clear();future.Clear();burden.Clear();overhead.Clear();result.Text="";};
 }
 static bool ValidAmount(TextBox field)=>decimal.TryParse(field.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value)&&value>=0;
 static decimal Amount(TextBox field)
 {
  if(!decimal.TryParse(field.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value))throw new ArgumentException("Enter explicit nonnegative USD amounts with a decimal point.");
  return value;
 }
 static string Money(decimal? value)=>value.HasValue?value.Value.ToString("C2",CultureInfo.GetCultureInfo("en-US")):"Incomplete";
 void Calculate()
 {
  result.Text="";
  try
  {
   if(!RequiredFields.Check(result,(revenue,ValidAmount(revenue),"Enter expected revenue."),(rate,ValidAmount(rate),"Enter remaining labor cost rate."),(future,ValidAmount(future),"Enter future direct costs."),(burden,!burden.IsEnabled||ValidAmount(burden),"Enter additional burden."),(overhead,!overhead.IsEnabled||ValidAmount(overhead),"Enter indirect cost rate.")))return;
   var r=service.ReadProjectCostScenario(project,new(Amount(revenue),Amount(rate),Amount(future)));var e=r.Evidence;
   var loaded=includeOverhead.IsChecked==true?OverheadPlanning.Project(r,new(Amount(burden),Amount(overhead))):null;
   result.Text=$"{r.ProjectNumber} • Forecast {r.ForecastMinutes/60m:0.00} h\nApproved time {e.ApprovedMinutes/60m:0.00} h; known labor cost {Money(e.ApprovedKnownLabor)}; missing rates {e.ApprovedMissingRates}\nPending time {e.PendingMinutes/60m:0.00} h; known labor cost {Money(e.PendingKnownLabor)}; missing rates {e.PendingMissingRates}\nRemaining labor {r.RemainingMinutes/60m:0.00} h; estimated cost {Money(r.RemainingLabor)}\nApproved direct expenses {Money(e.ApprovedExpenses)}\nPending direct expenses {Money(e.PendingExpenses)}\nFuture unsubmitted direct cost {Money(r.Assumptions.FutureUnsubmittedDirectCost)}\n\nEstimated direct cost at completion: {Money(r.EstimatedDirectCost)}\nProjected direct contribution: {Money(r.ProjectedDirectContribution)}\nDirect contribution margin: {(r.ProjectedDirectContributionPercent is decimal pct?$"{pct:0.00}%":"Unavailable")}\n\nScenario only — not net profit, cash flow, posted revenue or actual accounting. Recalculate after any change.";
   if(loaded!=null)result.Text+=$"\n\nAdditional labor burden: {Money(loaded.AdditionalLaborBurden)}\nBurdened direct cost: {Money(loaded.BurdenedDirectCost)}\nAllocated indirect cost: {Money(loaded.AllocatedIndirectCost)}\nTotal modeled cost: {Money(loaded.TotalModeledCost)}\nContribution after allocation: {Money(loaded.ContributionAfterAllocation)}\nMargin after allocation: {(loaded.ContributionMarginAfterAllocation is decimal margin?$"{margin:0.00}%":"Unavailable")}\nNot net income or actual overhead recovery.";
  }
  catch(UnauthorizedAccessException){result.Text="Access denied.";}
  catch(ArgumentException ex){result.Text=ex.Message;}
  catch(Exception){result.Text="Cost scenario unavailable.";}
 }
}
