using System.IO;
using System.Text;
using System.Security.Cryptography;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;
internal sealed class ProjectReportsWindow:Window
{
 public ProjectReportsWindow(LocalPractice service)
 {
  Title="Reports";Width=830;Height=650;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  Content=new ProjectReportsPage(service,this);
 }
}
internal sealed class ProjectReportsPage:UserControl
{
 readonly Window owner;
 readonly LocalPractice service;readonly ComboBox projects=new(){DisplayMemberPath="Number"};
 readonly DatePicker start=new(){SelectedDate=DateTime.Today.AddDays(-30)},end=new(){SelectedDate=DateTime.Today};
 readonly TextBlock ops=new(){TextWrapping=TextWrapping.Wrap},finance=new(){TextWrapping=TextWrapping.Wrap},closeout=new(){TextWrapping=TextWrapping.Wrap},status=new(){TextWrapping=TextWrapping.Wrap};
 public ProjectReportsPage(LocalPractice service,Window owner)
 {
  this.service=service;this.owner=owner;var access=service.ReadProjectReportAccess();var employeeAccess=service.CanReadEmployeeTimeReport();if(!access.Operations&&!access.Financial&&!employeeAccess)throw new UnauthorizedAccessException();
  var root=new DockPanel{Margin=new Thickness(18)};var head=new StackPanel();head.Children.Add(new TextBlock{Text="Reports",FontSize=24,FontWeight=FontWeights.SemiBold});head.Children.Add(new TextBlock{Text="Review project progress and costs. Use Manager for actual invoices, cash and profit. CSV saves fresh results to protected local storage.",TextWrapping=TextWrapping.Wrap});if(employeeAccess){head.Children.Add(new TextBlock{Text="Employee and administrative reports",FontSize=18,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,12,0,4)});var employeeReports=new WrapPanel();WorkWindowFields.Button(employeeReports,"Pay period hours summary",()=>new EmployeeTimeReportWindow(service,true){Owner=owner}.ShowDialog());WorkWindowFields.Button(employeeReports,"Employee time detail",()=>new EmployeeTimeReportWindow(service){Owner=owner}.ShowDialog());head.Children.Add(employeeReports);}if(!access.Operations&&!access.Financial){Content=new ScrollViewer{Content=head};return;}head.Children.Add(new TextBlock{Text="Project reports",FontSize=18,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,12,0,4)});projects.DisplayMemberPath="ReportLabel";head.Children.Add(ProjectPickerFilters.Build(service,projects,false,message=>status.Text=message));head.Children.Add(new TextBlock{Text="Project"});head.Children.Add(projects);var filters=new WrapPanel();var extra=new WrapPanel();filters.Children.Add(new TextBlock{Text="From",VerticalAlignment=VerticalAlignment.Center});filters.Children.Add(start);filters.Children.Add(new TextBlock{Text="To",VerticalAlignment=VerticalAlignment.Center});filters.Children.Add(end);var generate=new Button{Content="View report",IsEnabled=false};filters.Children.Add(generate);if(service.CanReadFirmTimeMix())WorkWindowFields.Button(extra,"Firm time mix",()=>new FirmTimeMixWindow(service){Owner=owner}.ShowDialog());head.Children.Add(filters);head.Children.Add(new Expander{Header="Other reports and project tools",Content=extra,IsExpanded=false});head.Children.Add(status);DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);var tabs=new TabControl();
  if(access.Operations){
   tabs.Items.Add(new TabItem{Header="Operations",Content=new ScrollViewer{Content=ops}});
   

   WorkWindowFields.Button(extra,"Project effort (all dates)",()=>{if(projects.SelectedItem is not PendingProject p){status.Text="Select project.";return;}new ProjectEffortWindow(service,p.Id){Owner=owner}.ShowDialog();});
   if(service.Can("Projects.Budget.View"))WorkWindowFields.Button(extra,"Budget history",()=>{if(projects.SelectedItem is not PendingProject p){status.Text="Select project.";return;}new ProjectBudgetWindow(service,p.Id){Owner=owner}.ShowDialog();});
   if(service.IsDocumentAcceptance&&service.Can("Documents.View")&&service.Can("Administration.Manage"))WorkWindowFields.Button(extra,"Document register report",()=>{if(projects.SelectedItem is not PendingProject p){status.Text="Select project.";return;}new DocumentManagementReportWindow(service,p.Id){Owner=owner}.ShowDialog();});
   var closeoutTab=new TabItem{Header="Closeout review (all dates)",Content=new ScrollViewer{Content=closeout}};tabs.Items.Add(closeoutTab);
   
   if(service.Can("Projects.Closeout"))WorkWindowFields.Button(extra,"Close / reopen project",()=>{if(projects.SelectedItem is not PendingProject p){status.Text="Select project.";return;}new ProjectLifecycleWindow(service,p.Id){Owner=owner}.ShowDialog();tabs.SelectedItem=closeoutTab;RefreshCloseout();});
  }
  if(access.Financial){
   tabs.Items.Add(new TabItem{Header="Project costs",Content=new ScrollViewer{Content=finance}});
   
   if(access.Operations&&service.Can("Projects.Budget.View"))
    WorkWindowFields.Button(extra,"Direct-cost scenario",()=>{if(projects.SelectedItem is not PendingProject p){status.Text="Select project.";return;}new ProjectCostScenarioWindow(service,p.Id){Owner=owner}.ShowDialog();});
  }
  CancellationTokenSource? overviewPending=null;long reportGeneration=0;
  var export=new Button{Content="Export CSV",IsEnabled=false};filters.Children.Add(export);
  bool IsCloseout()=>((tabs.SelectedItem as TabItem)?.Header as string)=="Closeout review (all dates)";
  bool IsFinancial()=>((tabs.SelectedItem as TabItem)?.Header as string)=="Project costs";
  void Update(){var selected=projects.SelectedItem is PendingProject;var dated=start.SelectedDate is DateTime a&&end.SelectedDate is DateTime b&&b>=a;generate.IsEnabled=overviewPending==null&&selected&&(IsCloseout()||dated);export.IsEnabled=overviewPending==null&&selected&&dated&&!IsCloseout();export.Content=IsFinancial()?"Export cost CSV":"Export CSV";start.IsEnabled=end.IsEnabled=!IsCloseout();}
  generate.Click+=async(_,_)=>{
   if(overviewPending!=null)return;
   if(IsCloseout()){RefreshCloseout();return;}
   Refresh();
   // View report populates both dated tabs. Do not make accounting retrieval
   // depend on which tab happened to be visible when the user clicked.
   if(!service.CanReadProjectAccounting()||finance.Text.Length==0)return;
   var filter=CurrentFilter();var generation=reportGeneration;
   using var cts=new CancellationTokenSource();overviewPending=cts;Update();
   status.Text="Checking Manager invoices for the selected period...";
   var localCosts=finance.Text;
   finance.Text="Checking Manager invoices...\n\n"+localCosts;
   try{
    var overview=await service.ReadProjectFinancialOverviewAsync(filter.Project,filter.Start,filter.End,cts.Token);
    if(!cts.IsCancellationRequested&&reportGeneration==generation){
     finance.Text=FormatOverview(overview);
     status.Text=overview.Accounting.Outcome switch{
      "ObservedForReview"=>"Project financial overview generated.",
      "ManagerNotRunningOrUnverified"=>"Open the supported Manager.io Desktop application and view the report again. Local costs are shown.",
      "ManagerEndpointAmbiguous"=>"Multiple possible Manager.io endpoints. Close other instances and view the report again.",
      "ManagerDiscoveryUnavailable"=>"Manager.io endpoint could not be verified. Local costs are shown.",
      "ManagerBusinessNotFound"=>"No running Manager endpoint accepted the enrolled business identity. Open the correct business and verify the saved token.",
      "ManagerEndpointIdentityUnverified"=>"A Manager endpoint could not be conclusively verified. Accounting amounts withheld.",
      "ManagerIdentityEnrollmentRequired"=>"Verify the original connection and enroll its business identity before automatic reconnection.",
      "ConnectionFailed"=>"Manager.io connection interrupted or unavailable. Local costs are shown.",
      "Unauthorized"=>"Manager.io refused the saved credentials. Review the accounting connection.",
      _=>"Accounting totals unavailable. See accounting status below."
     };
    }
   }catch(OperationCanceledException){}
   catch(UnauthorizedAccessException){if(reportGeneration==generation){finance.Text="";status.Text="Access denied.";}}
   catch(Exception){if(reportGeneration==generation){finance.Text="Manager report unavailable.\n\n"+localCosts;status.Text="Manager report unavailable; showing local project costs only.";}}
   finally{overviewPending=null;Update();}
  };export.Click+=(_,_)=>{if(!IsCloseout())Export(IsFinancial());};
  root.Children.Add(tabs);Content=root;void ClearReports(){reportGeneration++;overviewPending?.Cancel();ops.Text=finance.Text=closeout.Text="";status.Text="Select project and view report.";Update();}
  projects.SelectionChanged+=(_,_)=>ClearReports();start.SelectedDateChanged+=(_,_)=>ClearReports();end.SelectedDateChanged+=(_,_)=>ClearReports();tabs.SelectionChanged+=(_,_)=>Update();Unloaded+=(_,_)=>{reportGeneration++;overviewPending?.Cancel();};Update();
 }
 (long Project,DateOnly Start,DateOnly End) CurrentFilter()
 {
  if(projects.SelectedItem is not PendingProject p)throw new ArgumentException("Select project.");
  return (p.Id,WorkWindowFields.Day(start),WorkWindowFields.Day(end));
 }
 void Export(bool financial)
 {
  try{
   var filter=CurrentFilter();
   var access=service.ReadProjectReportAccess();if(financial?!access.Financial:!access.Operations)throw new UnauthorizedAccessException();
   var picker=new SaveFileDialog{Title=financial?"Export fresh financial CSV — protected local storage":"Export fresh operations CSV — protected local storage",FileName=financial?"CRC-project-financial.csv":"CRC-project-operations.csv",DefaultExt=".csv",Filter="CSV file (*.csv)|*.csv",AddExtension=true,OverwritePrompt=true};
   if(picker.ShowDialog(owner)!=true)return;
   if(CurrentFilter()!=filter)throw new ArgumentException("Report filters changed. Review and retry.");
   if(!string.Equals(Path.GetExtension(picker.FileName),".csv",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Keep the .csv extension.");
   _=LocalStoragePath.FilePath(picker.FileName,mustExist:false,mustBeNew:true,rejectSidecars:true);
   var csv=financial?service.PrepareProjectFinancialCsv(filter.Project,filter.Start,filter.End):service.PrepareProjectOperationsCsv(filter.Project,filter.Start,filter.End);
   var bytes=Encoding.UTF8.GetBytes(csv);
   try{VerifiedDocumentFile.Save(picker.FileName,".csv",bytes,Convert.ToHexString(SHA256.HashData(bytes)));}
   finally{CryptographicOperations.ZeroMemory(bytes);}
   ops.Text=finance.Text=closeout.Text="";status.Text="Fresh confidential CSV saved. Generate to display current report.";
  }catch(UnauthorizedAccessException){ops.Text=finance.Text=closeout.Text="";projects.ItemsSource=null;status.Text="Access denied.";}
  catch(ArgumentException e){status.Text=e.Message;}
  catch(Exception){status.Text="Export unavailable; no successful file publication assumed.";}
 }
 void RefreshCloseout()
 {
  closeout.Text="";status.Text="";
  try{
   if(projects.SelectedItem is not PendingProject p)throw new ArgumentException("Select project.");
   var r=service.ReadProjectCloseoutReview(p.Id);
   closeout.Text=$"{r.ProjectNumber} • All dates (ignores report date filters)\n\nProject state: {r.ProjectState}\nSetup state: {r.SetupState}\nConflict screening: {r.ConflictStatus}\n\nPhases: {r.Phases}\nOutstanding tasks (excluding cancelled/discontinued): {r.OpenTasks}\nOpen QA items: {r.OpenQualityItems}\nScope proposals awaiting decision: {r.PendingScopeDecisions}\nTime submissions awaiting review: {r.PendingTimeSubmissions}\nExpense submissions awaiting review: {r.PendingExpenseSubmissions}\n\nRead-only operational snapshot. Zero outstanding counts do not authorize closure, final delivery or billing. Financial and contractual closeout require separate review.";
   status.Text="Operational closeout snapshot generated.";
  }catch(UnauthorizedAccessException){ops.Text=finance.Text=closeout.Text="";status.Text="Access denied.";}catch(ArgumentException e){status.Text=e.Message;}catch(Exception){status.Text="Closeout review unavailable.";}
 }
 static string FormatOverview(ProjectFinancialOverview o)
 {
  var r=o.Costs;string Money(decimal? amount)=>amount.HasValue?amount.Value.ToString("C2",System.Globalization.CultureInfo.GetCultureInfo("en-US")):"Unavailable";
  var observed=o.Accounting.ObservedUtc?.ToLocalTime().ToString("g")??"Not available";
  return $"{r.ProjectNumber} • {r.Start:yyyy-MM-dd} through {r.End:yyyy-MM-dd}\n\nMANAGER.IO — READ ONLY\nTagged invoices issued in period: {Money(o.TaggedInvoicesIssuedInPeriod)}\nCurrent outstanding on those invoices: {Money(o.CurrentOutstandingOnPeriodInvoices)}\nBalance observation: {observed}\nAccounting status: {o.Accounting.Outcome}\nCustomer invoices without recognized project tag: {(o.Accounting.Outcome=="ObservedForReview"?o.Accounting.UnassignedCustomerInvoices.ToString():"Unavailable")}\n\nCRC PROJECT COSTS — SELECTED PERIOD\nApproved hours: {r.ApprovedMinutes/60m:0.00}\nBillable: {r.BillableMinutes/60m:0.00} h\nNonbillable: {r.NonbillableMinutes/60m:0.00} h\nUnclassified: {r.UnclassifiedMinutes/60m:0.00} h\nEstimated labor cost: {Money(r.EstimatedLaborCost)}\nMissing cost rates: {r.MissingCostRates}\nApproved expense cost (including approved mileage): {Money(r.ApprovedExpenseCost)}\nRecorded direct cost: {Money(r.TotalOperationalCost)}\n\nGross billed less recorded direct cost: {Money(o.BilledLessRecordedDirectCost)}\nThis comparison is not net profit, earned revenue or cash collected. Invoice amounts may include tax; overhead and unrecorded costs are excluded. The outstanding balance is current, not as of the report end date. Internal worksheets are not added to official invoice totals. Export cost CSV contains the local cost report only.";
 }
 void Refresh()
 {
  ops.Text=finance.Text=closeout.Text="";status.Text="";
  try{
   if(projects.SelectedItem is not PendingProject p)throw new ArgumentException("Select project.");
   var a=WorkWindowFields.Day(start);var b=WorkWindowFields.Day(end);var access=service.ReadProjectReportAccess();if(!access.Operations&&!access.Financial)throw new UnauthorizedAccessException();
   if(access.Operations){var r=service.ReadProjectOperations(p.Id,a,b);ops.Text=$"{r.ProjectNumber} • {a:yyyy-MM-dd} through {b:yyyy-MM-dd}\n\nPhases overlapping range: {r.Phases}\nPlanned tasks: {r.PlannedTasks}\nIn progress: {r.StartedTasks}\nCompleted: {r.CompletedTasks}\nCancelled (historical): {r.CancelledTasks}\nDiscontinued (historical): {r.DiscontinuedTasks}\nTotal estimate of noncancelled/nondiscontinued overlapping tasks: {r.EstimatedMinutes/60m:0.00} h (not prorated)\n\nSubmitted: {r.SubmittedMinutes/60m:0.00} h\nApproved: {r.ApprovedMinutes/60m:0.00} h\nPending review: {r.PendingMinutes/60m:0.00} h\nRejected: {r.RejectedMinutes/60m:0.00} h\nInvalidated erroneous submissions: {r.InvalidatedMinutes/60m:0.00} h\nExpense submissions (all): {r.ExpenseSubmissions}\nInvalidated expenses: {r.InvalidatedExpenseSubmissions}\nCurrent open QA items (all dates): {r.OpenQualityItems}";}
   if(access.Financial){var r=service.ReadProjectFinancialReport(p.Id,a,b);finance.Text=$"{r.ProjectNumber} • {a:yyyy-MM-dd} through {b:yyyy-MM-dd}\n\nApproved time: {r.ApprovedMinutes/60m:0.00} h\nBillable: {r.BillableMinutes/60m:0.00} h\nNonbillable: {r.NonbillableMinutes/60m:0.00} h\nUnclassified: {r.UnclassifiedMinutes/60m:0.00} h\nEstimated labor cost: {(r.EstimatedLaborCost.HasValue?r.EstimatedLaborCost.Value.ToString("C2"):"Incomplete")}\nMissing cost rates: {r.MissingCostRates}\nApproved expense cost: {r.ApprovedExpenseCost:C2}\nTotal operational cost: {(r.TotalOperationalCost.HasValue?r.TotalOperationalCost.Value.ToString("C2"):"Incomplete")}\n\nUnapproved internal draft value: {r.DraftValue:C2}\nApproved internal draft value: {r.ApprovedInternalDraftValue:C2}\nOf approved drafts, on reconciliation hold: {r.HeldApprovedDraftCount} / {r.HeldApprovedDraftValue:C2} (included above)\nCancelled draft value: {r.CancelledDraftValue:C2}\n\nNo posted revenue, profit or accounts receivable inferred.";}
  }catch(UnauthorizedAccessException){ops.Text=finance.Text="";status.Text="Access denied.";}catch(ArgumentException e){ops.Text=finance.Text=closeout.Text="";status.Text=e.Message;}catch(Exception){ops.Text=finance.Text=closeout.Text="";status.Text="Report unavailable.";}
 }
}
