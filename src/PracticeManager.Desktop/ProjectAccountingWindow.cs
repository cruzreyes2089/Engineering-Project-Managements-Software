using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;
internal sealed class ProjectAccountingWindow:Window
{
 readonly LocalPractice service;readonly long project;
 readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};
 readonly TextBlock summary=new(){TextWrapping=TextWrapping.Wrap,FontSize=17,Margin=new Thickness(0,8,0,8)};
 readonly DataGrid grid=WorkWindowFields.Grid();
 readonly Button refresh=new(){Content="Refresh Manager invoices",Margin=new Thickness(0,8,0,8)};
 CancellationTokenSource? pending;bool closed;
 public ProjectAccountingWindow(LocalPractice service,long project)
 {
  this.service=service;this.project=project;
  Title="Project accounting — read-only";Width=850;Height=520;WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;
  var root=new DockPanel{Margin=new Thickness(20)};var top=new StackPanel();
  top.Children.Add(new TextBlock{Text="Manager.io invoices",FontSize=24,FontWeight=FontWeights.SemiBold});
  top.Children.Add(new TextBlock{Text="Create official invoices in Manager.io. Use the exact CRC project number, followed by a space, slash, space and the invoice number in the Manager reference (example: 26-0001 / INV-001). Only invoices matching the linked customer and exact project reference are included.",TextWrapping=TextWrapping.Wrap});
  top.Children.Add(refresh);top.Children.Add(status);top.Children.Add(summary);DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
  WorkWindowFields.Columns(grid,("Invoice reference","Reference"),("Issue date","Issued"),("Invoice USD","Amount"),("Outstanding USD","Outstanding"));root.Children.Add(grid);Content=root;
  refresh.Click+=async(_,_)=>await LoadAsync();Loaded+=async(_,_)=>await LoadAsync();
  Closed+=(_,_)=>{closed=true;pending?.Cancel();grid.ItemsSource=null;summary.Text="";};
 }
 async Task LoadAsync()
 {
  if(closed||pending!=null)return;
  using var cts=new CancellationTokenSource();pending=cts;refresh.IsEnabled=false;grid.ItemsSource=null;summary.Text="";status.Text="Checking linked business and invoice records...";
  try{
   var r=await service.ReadProjectAccountingAsync(project,cts.Token);if(closed)return;
   if(r.Outcome!="ObservedForReview"||r.Invoices==null){status.Text="Invoice information unavailable: "+r.Outcome+". No totals assumed.";return;}
   string Money(decimal? v)=>v.HasValue?v.Value.ToString("C2",CultureInfo.GetCultureInfo("en-US")):"Unavailable";
   status.Text="Observed "+r.ObservedUtc?.ToLocalTime().ToString("g",CultureInfo.CurrentCulture)+". Only explicitly tagged invoices are included. "+r.UnassignedCustomerInvoices+" customer invoice(s) lack a recognized project reference.";
   summary.Text=$"Tagged invoice total: {Money(r.Invoiced)}\nOutstanding: {Money(r.Outstanding)}\nBalance reductions: {Money(r.BalanceReductions)} (may include credits or adjustments, not verified cash receipts)";
   grid.ItemsSource=r.Invoices;
  }catch(UnauthorizedAccessException){if(!closed)status.Text="Access denied.";}
   catch(Exception){if(!closed)status.Text="Unable to verify invoices. No totals assumed.";}
  finally{pending=null;if(!closed)refresh.IsEnabled=true;}
 }
}
