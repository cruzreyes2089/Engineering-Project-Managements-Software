using System.Windows;
using System.Windows.Controls;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;
internal sealed class EmployeeRequestsWindow:Window
{
 readonly LocalPractice service;readonly EmployeeRecord? employee;
 readonly DataGrid schedules=WorkWindowFields.Grid(),leave=WorkWindowFields.Grid();
 readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
 public EmployeeRequestsWindow(LocalPractice service,EmployeeRecord? employee=null)
 {
  this.service=service;this.employee=employee;
  Title=employee==null?"My requests":"Employee requests — "+employee.First+" "+employee.Last;
  Width=970;Height=650;MinWidth=650;MinHeight=460;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  var root=new DockPanel{Margin=new Thickness(16)};
  var heading=new StackPanel();heading.Children.Add(new TextBlock{Text=Title,FontSize=22,FontWeight=FontWeights.SemiBold});
  heading.Children.Add(new TextBlock{Text="Schedule requests change expected availability only. Leave requests record notice and estimated hours; acknowledgment is not an entitlement or payroll decision. Do not enter medical details.",TextWrapping=TextWrapping.Wrap});
  heading.Children.Add(status);DockPanel.SetDock(heading,Dock.Top);root.Children.Add(heading);
  var tabs=new TabControl();
  DockPanel Page(DataGrid grid,params (string,Action)[] actions)
  {
   var p=new DockPanel();var bar=new WrapPanel();foreach(var (label,action) in actions)WorkWindowFields.Button(bar,label,()=>Run(action));
   WorkWindowFields.Button(bar,"Refresh",()=>Run(Refresh));DockPanel.SetDock(bar,Dock.Top);p.Children.Add(bar);p.Children.Add(grid);return p;
  }
  WorkWindowFields.Columns(schedules,("Requested effective date","Effective"),("First cycle Monday","Anchor"),("Schedule hours","Hours"),("Daily hours (Mon–Sun)","Daily"),("Status","State"),("Decision comments","Note"));
  WorkWindowFields.Columns(leave,("Leave type","Category"),("Start","Start"),("End","End"),("Estimated hours","Hours"),("Status","State"),("Comments","Note"));
  if(employee==null)
  {
   tabs.Items.Add(new TabItem{Header="Schedule changes",Content=Page(schedules,("Request schedule change",NewSchedule),("Withdraw",WithdrawSchedule))});
   tabs.Items.Add(new TabItem{Header="Time off",Content=Page(leave,("Request time off",NewLeave),("Withdraw",WithdrawLeave))});
  }
  else
  {
   tabs.Items.Add(new TabItem{Header="Schedule changes",Content=Page(schedules,("Approve schedule",()=>DecideSchedule(true)),("Decline",()=>DecideSchedule(false)))});
   tabs.Items.Add(new TabItem{Header="Time off",Content=Page(leave,("Acknowledge request",AcknowledgeLeave))});
  }
  root.Children.Add(tabs);Content=root;Run(Refresh);
 }
 void Run(Action action)
 {
  try{action();}
  catch(ArgumentException ex){status.Text=ex.Message;}
  catch(UnauthorizedAccessException){schedules.ItemsSource=leave.ItemsSource=null;status.Text="Access denied.";}
  catch(Exception){schedules.ItemsSource=leave.ItemsSource=null;status.Text="Operation not confirmed. Refresh before retrying.";}
 }
 void Refresh()
 {
  schedules.ItemsSource=leave.ItemsSource=null;
  var a=employee==null?service.ReadMyScheduleRequests():service.ReadEmployeeScheduleRequests(employee.Id);
  var b=employee==null?service.ReadMyLeaveRequests():service.ReadEmployeeLeaveRequests(employee.Id);
  schedules.ItemsSource=a.Select(x=>new ScheduleDisplay(x)).ToArray();leave.ItemsSource=b.Select(x=>new LeaveDisplay(x)).ToArray();status.Text="";
 }
 sealed record ScheduleDisplay(ScheduleChangeRequest Request)
 {
  public DateOnly Effective=>Request.Input.EffectiveOn;public DateOnly Anchor=>Request.Input.CycleMonday;
  public string Hours=>string.Join(" / ",Request.Input.DailyMinutes.Chunk(7).Select(x=>(x.Sum()/60m).ToString("0.##")+" h"));
  public string Daily=>string.Join(" / ",Request.Input.DailyMinutes.Chunk(7).Select(w=>string.Join(", ",w.Select(m=>(m/60m).ToString("0.##")))));
  public string State=>Request.State;public string Note=>Request.DecisionNote;
 }
 sealed record LeaveDisplay(EmployeeLeaveRequest Request)
 {
  public string Category=>Request.Input.Category;public DateOnly Start=>Request.Input.Start;public DateOnly End=>Request.Input.End;
  public decimal? Hours=>Request.EstimatedHours;public string State=>Request.State;public string Note=>Request.DecisionNote;
 }
 ScheduleChangeRequest SelectedSchedule()=>schedules.SelectedItem is ScheduleDisplay x?x.Request:throw new ArgumentException("Select a schedule request.");
 EmployeeLeaveRequest SelectedLeave()=>leave.SelectedItem is LeaveDisplay x?x.Request:throw new ArgumentException("Select a leave request.");
 bool Confirm(string text)=>MessageBox.Show(this,text,"Confirm request",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
 void WithdrawSchedule(){var x=SelectedSchedule();if(Confirm("Withdraw this pending schedule request?")){service.WithdrawMyScheduleRequest(x.Id);Refresh();}}
 void WithdrawLeave(){var x=SelectedLeave();if(Confirm("Withdraw this pending leave request?")){service.WithdrawMyLeaveRequest(x.Id);Refresh();}}
 Window Dialog(string title,StackPanel p)=>new(){Title=title,Owner=this,Width=550,Height=570,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=new ScrollViewer{Content=p,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
 static void Field(StackPanel p,string label,Control input){p.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,8,0,2)});p.Children.Add(input);}
 void SaveAction(Window w,StackPanel p,string label,Action action)
 {
  var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};p.Children.Add(feedback);var save=new Button{Content=label};p.Children.Add(save);
  save.Click+=(_,_)=>{try{action();w.DialogResult=true;}catch(ArgumentException ex){feedback.Text=ex.Message;}catch(UnauthorizedAccessException){feedback.Text="Access denied.";save.IsEnabled=false;}catch(Exception){feedback.Text="Operation not confirmed. Close and refresh request history before retrying.";save.IsEnabled=false;}};
 }
 void NewSchedule()
 {
  var p=new StackPanel{Margin=new Thickness(16)};var w=Dialog("Request schedule change",p);
  var effective=new DatePicker{SelectedDate=DateTime.Today,DisplayDateStart=DateTime.Today};
  var preset=new ComboBox{ItemsSource=new[]{"5/8","4/10","9/80"},SelectedIndex=0};
  var off=new ComboBox{ItemsSource=new[]{DayOfWeek.Monday,DayOfWeek.Tuesday,DayOfWeek.Wednesday,DayOfWeek.Thursday,DayOfWeek.Friday},SelectedIndex=4};
  var anchor=new DatePicker{SelectedDate=TimesheetWeekSummary.MondayOf(DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue)};
  Field(p,"Effective date",effective);Field(p,"Requested schedule",preset);Field(p,"4/10 day off",off);Field(p,"9/80 first Monday of working-Friday week",anchor);
  void State(){off.IsEnabled=preset.SelectedIndex==1;anchor.IsEnabled=preset.SelectedIndex==2;}
  preset.SelectionChanged+=(_,_)=>State();State();
  p.Children.Add(new TextBlock{Text="Management review is required. This request does not establish an overtime exemption.",TextWrapping=TextWrapping.Wrap});
  var key=Guid.NewGuid();SaveAction(w,p,"Submit request",()=>{
   var day=WorkWindowFields.Day(effective);var monday=TimesheetWeekSummary.MondayOf(day);
   var schedule=preset.SelectedIndex==0?RecurringWorkSchedule.Standard(monday):preset.SelectedIndex==1?RecurringWorkSchedule.FourTen(monday,(DayOfWeek)off.SelectedItem):RecurringWorkSchedule.NineEighty(WorkWindowFields.Day(anchor));
   service.RequestMyScheduleChange(new(key,day,schedule.CycleMonday,schedule.DailyMinutes.ToArray()));
  });if(w.ShowDialog()==true)Refresh();
 }
 void NewLeave()
 {
  var p=new StackPanel{Margin=new Thickness(16)};var w=Dialog("Request time off",p);
  var category=new ComboBox{ItemsSource=LocalPractice.LeaveRequestCategories,SelectedIndex=0};
  var start=new DatePicker{SelectedDate=DateTime.Today};var end=new DatePicker{SelectedDate=DateTime.Today};
  var partial=new TextBox{MaxLength=12};
  Field(p,"Leave category",category);Field(p,"Start date",start);Field(p,"End date",end);Field(p,"Partial-day hours (optional, one date only)",partial);
  p.Children.Add(new TextBlock{Text="Full-day estimates use assigned availability. Past notices and unknown schedules can be recorded. Do not enter medical information.",TextWrapping=TextWrapping.Wrap});
  var key=Guid.NewGuid();SaveAction(w,p,"Submit request",()=>service.RequestMyLeave(new(key,(string)category.SelectedItem,WorkWindowFields.Day(start),WorkWindowFields.Day(end),string.IsNullOrWhiteSpace(partial.Text)?null:WorkWindowFields.DecimalMinutes(partial.Text))));
  if(w.ShowDialog()==true)Refresh();
 }
 void DecideSchedule(bool approve)
 {
  var x=SelectedSchedule();if(x.State!="Pending")throw new ArgumentException("Select a pending request.");
  var p=new StackPanel{Margin=new Thickness(16)};var w=Dialog(approve?"Approve schedule":"Decline schedule",p);var note=new TextBox{MaxLength=1000,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=90};
  p.Children.Add(new TextBlock{Text=approve?"Approval assigns this requested schedule atomically. Prior assignments are retained; no payroll classification changes.":"Decline this requested availability change.",TextWrapping=TextWrapping.Wrap});
  Field(p,"Decision comments",note);SaveAction(w,p,"Confirm decision",()=>service.DecideEmployeeScheduleRequest(employee!.Id,x.Id,approve,note.Text));if(w.ShowDialog()==true)Refresh();
 }
 void AcknowledgeLeave()
 {
  var x=SelectedLeave();if(x.State!="Pending")throw new ArgumentException("Select a pending request.");
  var p=new StackPanel{Margin=new Thickness(16)};var w=Dialog("Acknowledge time off",p);var note=new TextBox{MaxLength=1000,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=90};
  p.Children.Add(new TextBlock{Text="Record receipt and scheduling review. This is not a denial, entitlement decision, or automatic payroll deduction.",TextWrapping=TextWrapping.Wrap});
  Field(p,"Acknowledgment comments (no medical details)",note);SaveAction(w,p,"Acknowledge",()=>service.AcknowledgeEmployeeLeave(employee!.Id,x.Id,note.Text));if(w.ShowDialog()==true)Refresh();
 }
}
