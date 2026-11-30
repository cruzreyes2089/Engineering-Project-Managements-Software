using System.Windows;
using System.Windows.Controls;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;
internal sealed class EmployeeRequestsWindow:Window
{
 readonly LocalPractice service;readonly EmployeeRecord? employee;
 readonly DataGrid schedules=WorkWindowFields.Grid(),leave=WorkWindowFields.Grid(),balances=WorkWindowFields.Grid();
 readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
 public EmployeeRequestsWindow(LocalPractice service,EmployeeRecord? employee=null,EmployeeRequestAlert? selectedRequest=null,bool openTimeOff=false)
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
  WorkWindowFields.Columns(leave,("Requested type","Category"),("Reason","Reason"),("Start","Start"),("End","End"),("Estimated hours","Hours"),("Status","State"),("Timesheet","Timesheet"),("Pay review","Pay"),("Protection review","Protection"),("Comments","Note"),("Review basis","Basis"));
  if(employee==null)
  {
   tabs.Items.Add(new TabItem{Header="Schedule changes",Content=Page(schedules,("Request schedule change",NewSchedule),("Withdraw",WithdrawSchedule))});
   tabs.Items.Add(new TabItem{Header="Time off",Content=Page(leave,("Request time off",NewLeave),("Withdraw",WithdrawLeave))});
  }
  else
  {
   tabs.Items.Add(new TabItem{Header="Schedule changes",Content=Page(schedules,("Approve schedule",()=>DecideSchedule(true)),("Decline",()=>DecideSchedule(false)))});
   tabs.Items.Add(new TabItem{Header="Time off",Content=Page(leave,("Review and approve",ApproveLeaveTimesheet),("Acknowledge only",AcknowledgeLeave),("Review pay and protection",ReviewLeave),("Correct leave taken",RecordLeaveUsage),("Cancel future leave",CancelFutureLeave))});
  }
  WorkWindowFields.Columns(balances,("Type","Category"),("Opening date","OpeningDate"),("Credits (h)","CreditedHours"),("Used (h)","UsedHours"),("Balance (h)","BalanceHours"),("Reserved (h)","ReservedHours"),("After reservations (h)","AfterReservationsHours"),("Status","Status"));
  var balancePage=employee==null?Page(balances):Page(balances,("Record balance / adjustment",AdjustBalance));
  var explanation=new TextBlock{Text="Recorded credits less confirmed paid leave. Approved but unconfirmed leave is reserved separately. Not configured means unknown, not zero. No automatic accrual, payroll calculation or leave denial.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4)};
  DockPanel.SetDock(explanation,Dock.Bottom);balancePage.Children.Insert(balancePage.Children.Count-1,explanation);
  tabs.Items.Add(new TabItem{Header="Leave balances",Content=balancePage});
  root.Children.Add(tabs);Content=root;Run(Refresh);
  if(openTimeOff&&employee==null)tabs.SelectedIndex=1;
  if(selectedRequest!=null&&employee?.Id==selectedRequest.EmployeeId)
  {
   if(selectedRequest.Type=="Time off"){tabs.SelectedIndex=1;leave.SelectedItem=leave.Items.OfType<LeaveDisplay>().SingleOrDefault(x=>x.Request.Id==selectedRequest.RequestId);}
   else{tabs.SelectedIndex=0;schedules.SelectedItem=schedules.Items.OfType<ScheduleDisplay>().SingleOrDefault(x=>x.Request.Id==selectedRequest.RequestId);}
  }
 }
 void Run(Action action)
 {
  try{action();}
  catch(ArgumentException ex){status.Text=ex.Message;}
  catch(UnauthorizedAccessException){schedules.ItemsSource=leave.ItemsSource=balances.ItemsSource=null;status.Text="Access denied.";}
  catch(Exception){schedules.ItemsSource=leave.ItemsSource=balances.ItemsSource=null;status.Text="Operation not confirmed. Refresh before retrying.";}
 }
 void Refresh()
 {
  schedules.ItemsSource=leave.ItemsSource=balances.ItemsSource=null;
  var a=employee==null?service.ReadMyScheduleRequests():service.ReadEmployeeScheduleRequests(employee.Id);
  var b=employee==null?service.ReadMyLeaveRequests():service.ReadEmployeeLeaveRequests(employee.Id);
  schedules.ItemsSource=a.Select(x=>new ScheduleDisplay(x)).ToArray();leave.ItemsSource=b.Select(x=>new LeaveDisplay(x)).ToArray();balances.ItemsSource=employee==null?service.ReadMyLeaveBalances():service.ReadEmployeeLeaveBalances(employee.Id);status.Text="";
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
  public string Timesheet=>Request.TimesheetStatus;public string Reason=>Request.Input.Reason??"";public string Pay=>Request.PayReview;public string Protection=>Request.ProtectionReview;public string Basis=>Request.ReviewNote;
 }
 ScheduleChangeRequest SelectedSchedule()=>schedules.SelectedItem is ScheduleDisplay x?x.Request:throw new ArgumentException("Select a schedule request.");
 EmployeeLeaveRequest SelectedLeave()=>leave.SelectedItem is LeaveDisplay x?x.Request:throw new ArgumentException("Select a leave request.");
 bool Confirm(string text)=>MessageBox.Show(this,text,"Confirm request",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
 void WithdrawSchedule(){var x=SelectedSchedule();if(Confirm("Withdraw this pending schedule request?")){service.WithdrawMyScheduleRequest(x.Id);Refresh();}}
 void WithdrawLeave(){var x=SelectedLeave();if(Confirm("Withdraw this pending leave request?")){service.WithdrawMyLeaveRequest(x.Id);Refresh();}}
 Window Dialog(string title,StackPanel p)=>new(){Title=title,Owner=this,Width=550,Height=570,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=new ScrollViewer{Content=p,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
 static void Field(StackPanel p,string label,Control input){var heading=RequiredFields.Add(p,label,input);heading.Margin=new Thickness(0,8,0,2);}
 void SaveAction(Window w,StackPanel p,string label,Action action)
 {
  var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};p.Children.Add(feedback);var save=new Button{Content=label};p.Children.Add(save);
  save.Click+=(_,_)=>{try{if(!RequiredFields.CheckRegistered(feedback,p))return;action();w.DialogResult=true;}catch(ArgumentException ex){feedback.Text=ex.Message;}catch(UnauthorizedAccessException){feedback.Text="Access denied.";save.IsEnabled=false;}catch(Exception){feedback.Text="Operation not confirmed. Close and refresh request history before retrying.";save.IsEnabled=false;}};
 }
 void AdjustBalance()
 {
  if(employee==null||balances.SelectedItem is not EmployeeLeaveBalance selected)throw new ArgumentException("Select an employee vacation or sick leave balance.");
  var p=new StackPanel{Margin=new Thickness(16)};var w=Dialog("Record "+selected.Category+" balance",p);
  var opening=selected.Revision==0;
  var effective=new DatePicker{SelectedDate=DateTime.Today,DisplayDateEnd=DateTime.Today,DisplayDateStart=selected.OpeningDate?.ToDateTime(TimeOnly.MinValue)};
  var hours=new TextBox{MaxLength=15};var note=new TextBox{MaxLength=300};
  p.Children.Add(new TextBlock{Text=opening?"Enter the verified opening balance at the start of the selected date. Earlier leave must already be reflected in that balance.":"Enter a positive earned credit or a negative reviewed correction. Do not enter an additional deduction for leave already recorded by this application.",TextWrapping=TextWrapping.Wrap});
  Field(p,"Effective date",effective);Field(p,opening?"Opening hours":"Signed adjustment hours",hours);Field(p,"Reference / reason (no medical details)",note);
  var key=Guid.NewGuid();SaveAction(w,p,"Save balance record",()=>{
   if(!decimal.TryParse(hours.Text,System.Globalization.NumberStyles.AllowLeadingSign|System.Globalization.NumberStyles.AllowDecimalPoint,System.Globalization.CultureInfo.InvariantCulture,out var value)||value is < -100000m or >100000m)throw new ArgumentException("Enter a valid number of hours.");
   var minutes=decimal.ToInt32(decimal.Round(value*60m,0,MidpointRounding.AwayFromZero));
   service.RecordEmployeeLeaveBalance(employee.Id,selected.Revision,new(key,selected.Category,WorkWindowFields.Day(effective),minutes,note.Text));
  });if(w.ShowDialog()==true)Refresh();
 }
 void NewSchedule()
 {
  var p=new StackPanel{Margin=new Thickness(16)};var w=Dialog("Request schedule change",p);
  var effective=new DatePicker{SelectedDate=DateTime.Today,DisplayDateStart=DateTime.Today};
  var preset=new ComboBox{ItemsSource=new[]{"5/8","4/10","9/80"},SelectedIndex=0};
  var off=new ComboBox{ItemsSource=new[]{DayOfWeek.Monday,DayOfWeek.Tuesday,DayOfWeek.Wednesday,DayOfWeek.Thursday,DayOfWeek.Friday},SelectedIndex=4};
  var anchor=new DatePicker{SelectedDate=TimesheetWeekSummary.MondayOf(DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue)};
  Field(p,"Effective date",effective);Field(p,"Requested schedule",preset);var offLabel=RequiredFields.Add(p,"4/10 day off",off,false,()=>!off.IsEnabled||off.SelectedItem!=null);var anchorLabel=RequiredFields.Add(p,"9/80 first Monday of working-Friday week",anchor,false,()=>!anchor.IsEnabled||anchor.SelectedDate.HasValue&&anchor.SelectedDate.Value.DayOfWeek==DayOfWeek.Monday);
  void State(){off.IsEnabled=preset.SelectedIndex==1;anchor.IsEnabled=preset.SelectedIndex==2;RequiredFields.MarkRequired(offLabel,"4/10 day off",off.IsEnabled);RequiredFields.MarkRequired(anchorLabel,"9/80 first Monday of working-Friday week",anchor.IsEnabled);RequiredFields.Recheck(off);RequiredFields.Recheck(anchor);}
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
  var reason=new TextBox{MaxLength=LocalPractice.LeaveReasonMaxLength,TextWrapping=TextWrapping.Wrap,MinHeight=55};
  RequiredFields.Add(p,"Leave type",category);RequiredFields.Add(p,"Start date",start);RequiredFields.Add(p,"End date",end,true,()=>start.SelectedDate.HasValue&&end.SelectedDate.HasValue&&end.SelectedDate.Value>=start.SelectedDate.Value);RequiredFields.Add(p,"Partial-day hours (optional, one date only)",partial,false,()=>string.IsNullOrWhiteSpace(partial.Text)||start.SelectedDate==end.SelectedDate&&decimal.TryParse(partial.Text,System.Globalization.NumberStyles.AllowDecimalPoint,System.Globalization.CultureInfo.InvariantCulture,out var h)&&h>0&&h<=24);RequiredFields.Add(p,"Reason (optional)",reason,false);
  p.Children.Add(new TextBlock{Text="Full-day estimates use your assigned schedule. Enter a brief reason if desired; do not include confidential medical details.",TextWrapping=TextWrapping.Wrap});
  var key=Guid.NewGuid();SaveAction(w,p,"Submit request",()=>service.RequestMyLeave(new(key,(string)category.SelectedItem,WorkWindowFields.Day(start),WorkWindowFields.Day(end),string.IsNullOrWhiteSpace(partial.Text)?null:WorkWindowFields.DecimalMinutes(partial.Text),reason.Text)));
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
 void ReviewLeave()
 {
  var x=SelectedLeave();if(x.State!="Acknowledged")throw new ArgumentException("Acknowledge the request first.");
  var p=new StackPanel{Margin=new Thickness(16)};var w=Dialog("Review leave pay and protection",p);
  p.Children.Add(new TextBlock{Text="Review applicable law and company policy independently of the requested type. Record Needs review if uncertain. This does not deny time off, deduct balances, or calculate payroll.",TextWrapping=TextWrapping.Wrap});
  var pay=new ComboBox{ItemsSource=LocalPractice.LeavePayReviewChoices,SelectedItem=x.PayReview};
  var protection=new ComboBox{ItemsSource=LocalPractice.LeaveProtectionReviewChoices,SelectedItem=x.ProtectionReview};
  var note=new TextBox{MaxLength=1000,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=90};
  Field(p,"Pay treatment",pay);Field(p,"Legal protection",protection);Field(p,"Review basis (no medical details)",note);
  SaveAction(w,p,"Record review",()=>service.RecordEmployeeLeaveReview(employee!.Id,x.Id,x.ReviewRevision,(string)pay.SelectedItem,(string)protection.SelectedItem,note.Text));
  if(w.ShowDialog()==true)Refresh();
 }

 void RecordLeaveUsage()
 {
  var request=SelectedLeave();
  if(request.State!="Acknowledged"||request.ReviewRevision==0||request.PayReview=="Needs review")throw new ArgumentException("Complete pay review first.");
  var today=DateOnly.FromDateTime(DateTime.Today);
  if(request.Input.Start>today)throw new ArgumentException("Actual leave cannot be recorded before it occurs.");
  var p=new StackPanel{Margin=new Thickness(16)};var w=Dialog("Record leave taken",p);
  var end=request.Input.End<today?request.Input.End:today;
  var existing=service.ReadEmployeeLeaveUsage(employee!.Id,request.Input.Start,end).Where(x=>x.Input.RequestId==request.Id).ToArray();
  var day=new DatePicker{SelectedDate=request.Input.Start.ToDateTime(TimeOnly.MinValue),DisplayDateStart=request.Input.Start.ToDateTime(TimeOnly.MinValue),DisplayDateEnd=end.ToDateTime(TimeOnly.MinValue)};
  var paid=new TextBox{MaxLength=12};var unpaid=new TextBox{MaxLength=12};
  var state=new TextBlock{TextWrapping=TextWrapping.Wrap};
  Field(p,"Actual leave date",day);Field(p,"Paid hours",paid);Field(p,"Unpaid hours",unpaid);p.Children.Add(state);
  LeaveUsageRow? prior=null;
  void Load()
  {
   if(day.SelectedDate==null){prior=null;paid.Text=unpaid.Text="";return;}
   prior=existing.SingleOrDefault(x=>x.Input.Date==WorkWindowFields.Day(day));
   paid.Text=prior==null?"":(prior.Input.PaidMinutes/60m).ToString("0.####",System.Globalization.CultureInfo.InvariantCulture);
   unpaid.Text=prior==null?"":(prior.Input.UnpaidMinutes/60m).ToString("0.####",System.Globalization.CultureInfo.InvariantCulture);
   state.Text=prior==null?"Record actual leave, not the original estimate.":"Existing record revision "+prior.Revision+(prior.ReviewChanged?" — pay review changed; confirm current treatment.":"");
  }
  day.SelectedDateChanged+=(_,_)=>Load();Load();
  p.Children.Add(new TextBlock{Text="Leave blank or enter 0 for no hours in either field. Set both to zero to correct an approved allocation or existing entry to no leave. Work hours and payroll remain separate.",TextWrapping=TextWrapping.Wrap});
  int Minutes(TextBox box)=>string.IsNullOrWhiteSpace(box.Text)||box.Text.Trim()=="0"?0:WorkWindowFields.DecimalMinutes(box.Text);
  SaveAction(w,p,"Save actual leave",()=>service.RecordEmployeeLeaveUsage(employee.Id,prior?.Revision??0,request.ReviewRevision,new(request.Id,WorkWindowFields.Day(day),Minutes(paid),Minutes(unpaid))));
  if(w.ShowDialog()==true)Refresh();
 }

 void ApproveLeaveTimesheet()
 {
  var request=SelectedLeave();
  if(request.State is not ("Pending" or "Acknowledged"))throw new ArgumentException("Select an active request.");
  if(request.TimesheetStatus=="Approved")throw new ArgumentException("Already approved. Use the correction options if needed.");
  var revision=service.ReadEmployeeLeavePlanRevision(employee!.Id,request.Id);
  var p=new StackPanel{Margin=new Thickness(16)};var w=Dialog("Review and approve time off",p);
  p.Children.Add(new TextBlock{Text=$"{request.Input.Category} — {request.Input.Start:MMM d, yyyy} to {request.Input.End:MMM d, yyyy}",FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
  p.Children.Add(new TextBlock{Text=request.EstimatedHours.HasValue?$"Requested estimate: {request.EstimatedHours:0.00} hours":"Requested hours require schedule review.",TextWrapping=TextWrapping.Wrap});
  if(!string.IsNullOrWhiteSpace(request.Input.Reason))p.Children.Add(new TextBlock{Text="Reason: "+request.Input.Reason,TextWrapping=TextWrapping.Wrap});
  p.Children.Add(new TextBlock{Text="Approve the request now, independently of weekly time review. The selected pay treatment determines credited leave hours. Unpaid leave remains record only.",TextWrapping=TextWrapping.Wrap});
  var pay=new ComboBox{ItemsSource=new[]{"Paid","Unpaid"},SelectedItem=request.PayReview is "Paid" or "Unpaid"?request.PayReview:request.Input.Category=="Unpaid leave"?"Unpaid":"Paid"};
  var protection=new ComboBox{ItemsSource=new[]{"Protected","Not protected"},SelectedItem=request.ProtectionReview};
  var note=new TextBox{MaxLength=1000,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=75};
  Field(p,"Confirm pay treatment",pay);Field(p,"Legal protection",protection);Field(p,"Review comments (no medical details)",note);
  SaveAction(w,p,"Approve request",()=>service.ReviewAndApproveEmployeeLeave(employee.Id,request.Id,request.State,request.ReviewRevision,revision,(string)pay.SelectedItem,(string)protection.SelectedItem,note.Text));
  if(w.ShowDialog()==true){Refresh();status.Text="Time off approved; employee timesheet updated automatically.";}

 }

 void CancelFutureLeave()
 {
  var request=SelectedLeave();
  var revision=service.ReadEmployeeLeavePlanRevision(employee!.Id,request.Id);
  if(revision==0)throw new ArgumentException("Select approved leave.");
  var tomorrow=DateOnly.FromDateTime(DateTime.Today).AddDays(1);
  var first=request.Input.Start>tomorrow?request.Input.Start:tomorrow;
  if(first>request.Input.End)throw new ArgumentException("No future dates remain. Correct actual leave instead.");
  var p=new StackPanel{Margin=new Thickness(16)};var w=Dialog("Cancel future leave",p);
  p.Children.Add(new TextBlock{Text="Cancel the selected date and all later dates in this request. Earlier records stay unchanged. A new request is needed to restore cancelled future leave.",TextWrapping=TextWrapping.Wrap});
  var from=new DatePicker{SelectedDate=first.ToDateTime(TimeOnly.MinValue),DisplayDateStart=first.ToDateTime(TimeOnly.MinValue),DisplayDateEnd=request.Input.End.ToDateTime(TimeOnly.MinValue)};
  var note=new TextBox{MaxLength=1000,TextWrapping=TextWrapping.Wrap,Height=70};
  Field(p,"Cancel from",from);Field(p,"Comments",note);
  SaveAction(w,p,"Confirm cancellation",()=>service.CancelFutureEmployeeLeave(employee.Id,request.Id,revision,WorkWindowFields.Day(from),note.Text));
  if(w.ShowDialog()==true)Refresh();
 }

}
