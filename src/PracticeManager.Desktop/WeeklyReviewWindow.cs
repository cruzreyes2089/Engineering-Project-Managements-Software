using System.Windows;
using System.Windows.Controls;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;

internal sealed class WeeklyReviewWindow:Window
{
 readonly LocalPractice service;
 readonly DatePicker date=new(){SelectedDate=DateTime.Today};
 readonly ComboBox employees=new(){DisplayMemberPath="Label",MinWidth=240};
 readonly DataGrid grid=WorkWindowFields.Grid(),leaveGrid=WorkWindowFields.Grid();
 readonly TextBlock period=new(){TextWrapping=TextWrapping.Wrap};
 readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
 readonly TextBox note=new(){MaxLength=1000,TextWrapping=TextWrapping.Wrap,Height=55,AcceptsReturn=true};
 readonly Button approve=new(){Content="Approve pending hours"},reject=new(){Content="Return for correction"};
 WeeklyPendingTime? snapshot;
 public WeeklyReviewWindow(LocalPractice service)
 {
  this.service=service;Title="Weekly time review";Width=960;Height=640;MinWidth=650;MinHeight=450;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  var root=new DockPanel{Margin=new Thickness(16)};var top=new StackPanel();
  top.Children.Add(new TextBlock{Text=Title,FontSize=24,FontWeight=FontWeights.SemiBold});
  top.Children.Add(new TextBlock{Text="Review all currently pending project and office hours for one employee and week. Expenses, previously reviewed records and client billing classifications are separate.",TextWrapping=TextWrapping.Wrap});
  var filter=new WrapPanel();filter.Children.Add(new TextBlock{Text="Week containing ",VerticalAlignment=VerticalAlignment.Center});filter.Children.Add(date);filter.Children.Add(employees);
  WorkWindowFields.Button(filter,"Refresh",LoadEmployees);top.Children.Add(filter);top.Children.Add(period);top.Children.Add(status);DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
  var bottom=new StackPanel();bottom.Children.Add(new TextBlock{Text="Review comments (required)"});bottom.Children.Add(note);
  var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};actions.Children.Add(approve);actions.Children.Add(reject);var close=new Button{Content="Close",IsCancel=true};actions.Children.Add(close);bottom.Children.Add(actions);DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
  WorkWindowFields.Columns(grid,("Date","Date"),("Project","Project"),("Activity","Activity"),("Hours","Hours"),("Description","Description"));
  WorkWindowFields.Columns(leaveGrid,("Date","Date"),("Scheduled","ScheduledHours"),("Worked","WorkedHours"),("Paid leave","PaidHours"),("Unpaid leave","UnpaidHours"),("Status","Status"));
  var tabs=new TabControl();
  tabs.Items.Add(new TabItem{Header="Pending work",Content=grid});
  tabs.Items.Add(new TabItem{Header="Work and leave check",Content=leaveGrid});
  root.Children.Add(tabs);Content=root;
  date.SelectedDateChanged+=(_,_)=>LoadEmployees();employees.SelectionChanged+=(_,_)=>LoadRows();
  approve.Click+=(_,_)=>Decide(true);reject.Click+=(_,_)=>Decide(false);LoadEmployees();
 }
 DateOnly Monday()=>TimesheetWeekSummary.MondayOf(WorkWindowFields.Day(date));
 void Clear(){snapshot=null;grid.ItemsSource=leaveGrid.ItemsSource=null;approve.IsEnabled=reject.IsEnabled=false;}
 void LoadEmployees()
 {
  Clear();var selected=(employees.SelectedItem as WeeklyReviewEmployee)?.Id;
  employees.ItemsSource=null;period.Text="";status.Text="";
  try
  {
   var monday=Monday();period.Text=$"{monday:MMM d, yyyy} – {monday.AddDays(6):MMM d, yyyy}";
   var choices=service.ReadWeeklyReviewEmployees(monday);employees.ItemsSource=choices;
   employees.SelectedItem=choices.FirstOrDefault(x=>x.Id==selected)??choices.FirstOrDefault();
   if(choices.Count==0)status.Text="No pending time for this week.";
  }
  catch(Exception){Clear();status.Text="Weekly review unavailable. Check dates or permissions.";}
 }
 void LoadRows()
 {
  Clear();if(employees.SelectedItem is not WeeklyReviewEmployee employee)return;
  try
  {
   snapshot=service.ReadWeeklyPendingTime(employee.Id,Monday());grid.ItemsSource=snapshot.Rows;
   approve.IsEnabled=reject.IsEnabled=snapshot.Rows.Count>0;
   var checks=service.ReadWeeklyLeaveChecks(employee.Id,Monday());leaveGrid.ItemsSource=checks;
   var count=checks.Count(x=>x.ReviewRequired);
   status.Text=$"{snapshot.Rows.Count} pending entries — {snapshot.Hours:0.00} hours"+(count>0?$" | {count} day(s) require leave reconciliation; see Work and leave check.":"");
  }
  catch(Exception){Clear();status.Text="Unable to load pending entries. Refresh before review.";}
 }
 void Decide(bool accepted)
 {
  if(snapshot==null)return;
  if(string.IsNullOrWhiteSpace(note.Text)){status.Text="Enter review comments.";return;}
  if(accepted&&leaveGrid.Items.OfType<WeeklyLeaveCheck>().Any(x=>x.ReviewRequired)&&MessageBox.Show(this,"Leave requires separate reconciliation. Approve actual work entries only? This does not finalize leave or payroll.","Leave review outstanding",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
  if(MessageBox.Show(this,$"{(accepted?"Approve":"Return")} all {snapshot.Rows.Count} displayed pending entries ({snapshot.Hours:0.00} hours)?","Confirm weekly review",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
  try
  {
   // No implicit owner exception: self-review remains in the individual
   // review workflow where the existing explicit exception is available.
   var count=service.ReviewWeeklyPendingTime(snapshot,accepted,note.Text);
   note.Clear();LoadEmployees();status.Text=$"{count} entries {(accepted?"approved":"returned for correction")}.";
  }
  catch(UnauthorizedAccessException){Clear();status.Text="Access denied, or self-review requires the existing explicit owner-exception workflow.";}
  catch(ArgumentException ex){Clear();status.Text=ex.Message;}
  catch(Exception){Clear();status.Text="Review not confirmed. Refresh before retrying.";}
 }
}
