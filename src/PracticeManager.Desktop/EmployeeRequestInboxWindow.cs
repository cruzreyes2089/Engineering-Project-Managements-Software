using System.Windows;
using System.Windows.Controls;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;
internal sealed class EmployeeRequestInboxWindow:Window
{
 readonly LocalPractice service;
 readonly DataGrid grid=WorkWindowFields.Grid();
 readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
 public EmployeeRequestInboxWindow(LocalPractice service)
 {
  this.service=service;Title="Pending employee requests";Width=940;Height=560;MinWidth=640;MinHeight=400;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  var root=new DockPanel{Margin=new Thickness(16)};var head=new StackPanel();
  head.Children.Add(new TextBlock{Text=Title,FontSize=22,FontWeight=FontWeights.SemiBold});
  head.Children.Add(new TextBlock{Text="Requests remain here until the outstanding review steps are completed. Private reasons are not shown in this list.",TextWrapping=TextWrapping.Wrap});
  var bar=new WrapPanel();WorkWindowFields.Button(bar,"Open employee requests",Open);WorkWindowFields.Button(bar,"Refresh",Refresh);head.Children.Add(bar);head.Children.Add(status);
  DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
  WorkWindowFields.Columns(grid,("Employee","Employee"),("Request","Type"),("Start","Start"),("End","End"),("Action needed","ActionNeeded"));
  root.Children.Add(grid);Content=root;grid.MouseDoubleClick+=(_,_)=>Open();Refresh();
 }
 void Refresh()
 {
  grid.ItemsSource=null;try{var rows=service.ReadPendingEmployeeRequests();grid.ItemsSource=rows;status.Text=rows.Count+" outstanding requests.";}
  catch(Exception){status.Text="Request inbox unavailable. Refresh or contact your administrator.";}
 }
 void Open()
 {
  try
  {
   if(grid.SelectedItem is not EmployeeRequestAlert alert){status.Text="Select a request.";return;}
   var employee=service.ReadEmployees().SingleOrDefault(x=>x.Id==alert.EmployeeId)??throw new ArgumentException("Employee unavailable.");
   new EmployeeRequestsWindow(service,employee,alert){Owner=this}.ShowDialog();Refresh();
  }
  catch(UnauthorizedAccessException){grid.ItemsSource=null;status.Text="Access denied.";}
  catch(ArgumentException ex){status.Text=ex.Message;}
  catch(Exception){grid.ItemsSource=null;status.Text="Request review unavailable. Refresh before retrying.";}
 }
}
