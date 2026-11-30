using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;
internal static class WorkWindowFields
{
 public static DataGrid Grid()=>new(){AutoGenerateColumns=false,IsReadOnly=true,CanUserAddRows=false,SelectionMode=DataGridSelectionMode.Single};
 public static void Columns(DataGrid g,params (string Label,string Property)[] cols){foreach(var (label,prop) in cols)g.Columns.Add(new DataGridTextColumn{Header=LocalTimestampConverter.Header(label),Binding=LocalTimestampConverter.IsTimestamp(prop)?LocalTimestampConverter.Bind(prop):new Binding(prop){StringFormat=prop=="Hours"?"0.00":null},Width=DataGridLength.Auto});}
 public static int DecimalMinutes(string value)
 {
  if(!decimal.TryParse(value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var hours)||hours<=0||hours>24)throw new ArgumentException("Enter decimal hours greater than zero and at most 24.");
  var minutes=checked((int)decimal.Round(hours*60m,0,MidpointRounding.AwayFromZero));
  if(minutes<1)throw new ArgumentException("Enter at least one minute of actual work.");
  return minutes;
 }
 public static DateOnly Day(DatePicker d)=>d.SelectedDate is DateTime day?DateOnly.FromDateTime(day):throw new ArgumentException("Select a date.");
 public static void Button(WrapPanel p,string label,Action action){var b=new Button{Content=label,Margin=new Thickness(2)};b.Click+=(_,_)=>action();p.Children.Add(b);}
 public static string? Note(Window owner,string title,bool ownerException=false)
 {
  var w=new Window{Owner=owner,Title=title,Width=500,Height=270,WindowStartupLocation=WindowStartupLocation.CenterOwner};var p=new StackPanel{Margin=new Thickness(16)};if(ownerException){w.Height=420;p.Children.Add(new TextBlock{Text="Single-owner exception — explicit confirmation required",FontSize=18,FontWeight=FontWeights.Bold,TextWrapping=TextWrapping.Wrap});}var n=new TextBox{MaxLength=1000,AcceptsReturn=true,Height=90,TextWrapping=TextWrapping.Wrap};RequiredFields.Add(p,"Reason / evidence",n);var confirm=new CheckBox{Content=new TextBlock{Text="I explicitly confirm this self-review / billing decision under the enabled owner exception.",TextWrapping=TextWrapping.Wrap},Margin=new Thickness(0,8,0,8)};if(ownerException)RequiredFields.Add(p,"Owner exception confirmation",confirm);var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};p.Children.Add(feedback);var ok=new Button{Content="Confirm"};p.Children.Add(ok);ok.Click+=(_,_)=>{if(!RequiredFields.CheckRegistered(feedback,p))return;w.DialogResult=true;};w.Content=p;return w.ShowDialog()==true?n.Text:null;
 }
}
internal sealed class WorkEntriesWindow:Window
{
 public WorkEntriesWindow(LocalPractice service,string? initialEntry=null)
 {
  Title="My Timesheet";Width=1050;Height=650;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  var page=new WorkEntriesPage(service,this);Content=page;
  if(initialEntry is "project" or "office"){bool invoked=false;Loaded+=(_,_)=>{if(invoked)return;invoked=true;page.OpenEntry(initialEntry);};}
 }
}
internal sealed class WorkEntriesPage:UserControl
{
 readonly Window owner;
 readonly TabControl tabs=new();
 readonly TimesheetWeekPage week;
 public void OpenEntry(string kind){tabs.SelectedIndex=kind=="office"?2:1;Run(()=>{if(kind=="office")SubmitOverhead();else if(kind=="expense"){if(service.SupportsDirectExpenses)SubmitDirectExpense();else Submit(true);}else if(service.SupportsDirectWork)SubmitDirect();else Submit(false);});}
 public void RefreshPage()=>Run(Refresh);
 readonly LocalPractice service;readonly DataGrid entries=WorkWindowFields.Grid(),attendance=WorkWindowFields.Grid(),overhead=WorkWindowFields.Grid();
 readonly DatePicker start=new(){SelectedDate=DateTime.Today.AddDays(-30)},end=new(){SelectedDate=DateTime.Today};
 readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
 readonly Button clockIn=new(){Content="Clock in"},clockOut=new(){Content="Clock out"};
 readonly Action<Window>? exerciseExpenseForm;
 public WorkEntriesPage(LocalPractice service,Window owner,Action<Window>? exerciseExpenseForm=null)
 {
  this.service=service;this.owner=owner;this.exerciseExpenseForm=exerciseExpenseForm;
  week=new TimesheetWeekPage(service,day=>Run(()=>{if(service.SupportsDirectWork)SubmitDirect(entryDay:day);else Submit(false,entryDay:day);}),day=>Run(()=>SubmitOverhead(entryDay:day)));
  var root=new DockPanel{Margin=new Thickness(16)};var head=new StackPanel();head.Children.Add(new TextBlock{Text="My Timesheet",FontSize=24,FontWeight=FontWeights.SemiBold});head.Children.Add(new TextBlock{Text="Review your weekly project and office hours. Use the record tabs for expenses, corrections and attendance.",TextWrapping=TextWrapping.Wrap});var bar=new WrapPanel();bar.Children.Add(start);bar.Children.Add(end);WorkWindowFields.Button(bar,"Refresh",()=>Run(Refresh));head.Children.Add(bar);var clocks=new WrapPanel();clocks.Children.Add(clockIn);clocks.Children.Add(clockOut);clockIn.Click+=(_,_)=>Run(()=>{if(!service.ReadAttendancePreference().Enabled)throw new ArgumentException("Optional attendance tracking is disabled.");RefreshAfterSave(service.ClockIn());});clockOut.Click+=(_,_)=>Run(()=>{var open=service.ReadMyOpenAttendance();if(open==null)throw new ArgumentException("No open attendance session.");RefreshAfterSave(service.ClockOut(open.Id));});head.Children.Add(status);DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
  WorkWindowFields.Columns(entries,("Record ID","Id"),("Replaces","ReplacesId"),("Replacement","ReplacementId"),("Current closure","CurrentClosureId"),("Entry closure","ClosureId"),("Historical evidence","HistoricalReason"),("Project","ProjectNumber"),("Activity / task","Task"),("Kind","Kind"),("Date","Date"),("Hours","Hours"),("Expense USD","ExpenseDisplayAmount"),("Business miles","MileageMiles"),("Category","ExpenseDisplayCategory"),("Description","Description"),("Review","ReviewState"));
  WorkWindowFields.Columns(overhead,("Record ID","Id"),("Replaces","ReplacesId"),("Replacement","ReplacementId"),("Date","Date"),("Hours","Hours"),("Category","Category"),("Description","Description"),("Review","ReviewState"));
  WorkWindowFields.Columns(attendance,("Session ID","Id"),("Source","EntrySource"),("State","State"),("Clock in (local)","ClockIn"),("Clock out (local)","ClockOut"),("Correction ID","CorrectionId"));
  DockPanel Page(DataGrid data,Action<WrapPanel> controls){var p=new DockPanel();var top=new WrapPanel();controls(top);DockPanel.SetDock(top,Dock.Top);p.Children.Add(top);p.Children.Add(data);return p;}
  tabs.Items.Add(new TabItem{Header="Weekly timesheet",Content=week});
  tabs.Items.Add(new TabItem{Header="Project records & expenses",Content=Page(entries,top=>{
   WorkWindowFields.Button(top,"Add time",()=>Run(()=>{if(service.SupportsDirectWork)SubmitDirect();else Submit(false);}));if(service.SupportsDirectWork)WorkWindowFields.Button(top,"Scheduled task time",()=>Run(()=>Submit(false)));WorkWindowFields.Button(top,"Add expense",()=>Run(()=>{if(service.SupportsDirectExpenses)SubmitDirectExpense();else Submit(true);}));if(service.SupportsDirectExpenses)WorkWindowFields.Button(top,"Scheduled task expense",()=>Run(()=>Submit(true)));
   WorkWindowFields.Button(top,"Correct selected",()=>Run(ReplaceRejected));

   var extra=new WrapPanel();WorkWindowFields.Button(extra,"Late time",()=>Run(()=>Submit(false,null,true)));WorkWindowFields.Button(extra,"Late expense",()=>Run(()=>Submit(true,null,true)));
   top.Children.Add(new Expander{Header="Closed projects",Content=extra,IsExpanded=false});
  })});
  tabs.Items.Add(new TabItem{Header="Office time",Content=Page(overhead,top=>{WorkWindowFields.Button(top,"Add office time",()=>Run(()=>SubmitOverhead()));WorkWindowFields.Button(top,"Correct selected",()=>Run(ReplaceOverhead));})});
  tabs.Items.Add(new TabItem{Header="Attendance",Content=Page(attendance,top=>{top.Children.Add(clocks);WorkWindowFields.Button(top,"View my correction history",()=>Run(ViewOwnAttendanceHistory));})});
  var details=new CheckBox{Content="Show record details",Margin=new Thickness(4)};bar.Children.Add(details);
  var technical=entries.Columns.Take(6).Concat(overhead.Columns.Take(3)).Concat(new[]{attendance.Columns[0],attendance.Columns[5]}).ToArray();
  void ShowDetails(bool show){foreach(var column in technical)column.Visibility=show?Visibility.Visible:Visibility.Collapsed;}
  ShowDetails(false);details.Checked+=(_,_)=>ShowDetails(true);details.Unchecked+=(_,_)=>ShowDetails(false);
  root.Children.Add(tabs);Content=root;tabs.SelectionChanged+=(_,e)=>{if(ReferenceEquals(e.Source,tabs)&&tabs.SelectedIndex==0)week.Refresh();};start.SelectedDateChanged+=(_,_)=>ClearForFilters();end.SelectedDateChanged+=(_,_)=>ClearForFilters();Run(Refresh);
 }
 void Run(Action a){try{a();}catch(UnauthorizedAccessException){entries.ItemsSource=attendance.ItemsSource=overhead.ItemsSource=null;week.Clear("Access denied or no active employee link.");status.Text="Access denied or no active employee link.";}catch(ArgumentException e){status.Text=e.Message;}catch(Exception){status.Text="Operation failed. Refresh before retrying.";}}
 void ClearForFilters(){clockIn.IsEnabled=clockOut.IsEnabled=false;entries.ItemsSource=attendance.ItemsSource=overhead.ItemsSource=null;status.Text="Refresh to view the selected dates.";}
 void Refresh(){ClearForFilters();var a=WorkWindowFields.Day(start);var b=WorkWindowFields.Day(end);var work=service.ReadMySubmissions(a,b);var clocks=service.ReadMyLocalAttendance(a,b);var office=service.ReadMyOverheadTime(a,b);var open=service.ReadMyOpenAttendance();entries.ItemsSource=work;attendance.ItemsSource=clocks.Select(x=>new AttendanceDisplay(x.Id,x.EntrySource,x.State,AttendanceLocalTime.Format(x.ClockIn,TimeZoneInfo.Local),x.ClockOut.HasValue?AttendanceLocalTime.Format(x.ClockOut.Value,TimeZoneInfo.Local):"Open",x.CorrectionId)).ToArray();overhead.ItemsSource=office;var clocking=service.ReadAttendancePreference().Enabled;clockIn.IsEnabled=clocking&&open==null;clockOut.IsEnabled=open!=null;status.Text=!clocking&&open==null?"Optional attendance tracking is disabled. Manual timesheets are available.":(open is null?"Clocked out.":"Clocked in since "+open.ClockIn.ToLocalTime().ToString("g")+".")+" Attendance dates and times are local.";week.Refresh();}
 void RefreshAfterSave(string message){try{Refresh();status.Text=message+" "+status.Text;}catch(UnauthorizedAccessException){ClearForFilters();status.Text=message+" Access changed; history unavailable.";}catch(Exception){ClearForFilters();status.Text=message+" Refresh failed; reload before retrying.";} }
 sealed record AttendanceDisplay(long Id,string EntrySource,string State,string ClockIn,string ClockOut,long? CorrectionId);
 void ViewOwnAttendanceHistory()
 {
  if(attendance.SelectedItem is not AttendanceDisplay selected)throw new ArgumentException("Select your attendance record.");
  var records=service.ReadMyAttendanceCorrections(selected.Id);
  var dialog=new Window{Owner=owner,Title="My attendance correction history",Width=840,Height=480,WindowStartupLocation=WindowStartupLocation.CenterOwner};
  var panel=new DockPanel{Margin=new Thickness(16)};
  var heading=new TextBlock{Text=$"Session #{selected.Id}. Recorded manager corrections; project and office time are unchanged.",TextWrapping=TextWrapping.Wrap};
  DockPanel.SetDock(heading,Dock.Top);panel.Children.Add(heading);
  var table=WorkWindowFields.Grid();
  WorkWindowFields.Columns(table,("Revision","Id"),("Corrected in (local)","ClockInLocal"),("Corrected out (local)","ClockOutLocal"),("Reason","Reason"),("Recorded UTC","RecordedUtc"));
  table.ItemsSource=records;panel.Children.Add(table);dialog.Content=panel;
  if(records.Count==0){MessageBox.Show(owner,"No corrections recorded for this session.","My attendance");return;}
  dialog.ShowDialog();
 }
 static void SetWeekBounds(DatePicker picker,DateOnly? entryDay)
 {
  if(entryDay==null)return;
  var monday=TimesheetWeekSummary.MondayOf(entryDay.Value).ToDateTime(TimeOnly.MinValue);
  picker.DisplayDateStart=monday;picker.DisplayDateEnd=monday.AddDays(6)<DateTime.Today?monday.AddDays(6):DateTime.Today;
 }
 void ReplaceOverhead()
 {
  if(overhead.SelectedItem is not OwnOverheadTime x||(x.ReviewState!="Rejected"&&x.ReviewState!="Invalidated")||x.ReplacementId.HasValue)throw new ArgumentException("Select an unreplaced rejected or invalidated overhead record.");
  SubmitOverhead(x);
 }
 void SubmitOverhead(OwnOverheadTime? original=null,DateOnly? entryDay=null)
 {
  var w=new Window{Owner=owner,Title=original==null?"Submit non-project overhead time":"Replace rejected / invalidated overhead",Width=560,Height=420,WindowStartupLocation=WindowStartupLocation.CenterOwner};var p=new StackPanel{Margin=new Thickness(16)};
  p.Children.Add(new TextBlock{Text="Overhead is nonbillable and is never allocated to a client invoice. Actual minutes count toward the same daily limit as project work.",TextWrapping=TextWrapping.Wrap});
  if(original!=null)p.Children.Add(new TextBlock{Text=$"Original #{original.Id}. Original decision remains in history; correction requires new review.",TextWrapping=TextWrapping.Wrap});
  var date=new DatePicker{SelectedDate=(original?.Date??entryDay)?.ToDateTime(TimeOnly.MinValue)??DateTime.Today};SetWeekBounds(date,entryDay);RequiredFields.Add(p,"Date",date);
  var category=new ComboBox{ItemsSource=LocalPractice.OverheadCategories,SelectedItem=original?.Category};RequiredFields.Add(p,"Category",category);
  var minutes=new TextBox{MaxLength=12,Text=original==null?"":(original.Minutes/60m).ToString("0.########",CultureInfo.InvariantCulture)};RequiredFields.Add(p,"Hours (decimal, e.g. 1.5)",minutes,true,()=>decimal.TryParse(minutes.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value)&&value>0&&value<=24);
  var note=new TextBox{MaxLength=1000,Height=80,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Text=original?.Description??""};RequiredFields.Add(p,"Description",note);
  var confirm=new CheckBox{Content="I confirm these are corrected actual minutes."};if(original!=null)RequiredFields.Add(p,"Correction confirmation",confirm);var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};p.Children.Add(feedback);var save=new Button{Content=original==null?"Save office time":"Save correction"};p.Children.Add(save);w.Content=new ScrollViewer{Content=p};var key=Guid.NewGuid();
  save.Click+=(_,_)=>{try{if(!RequiredFields.CheckRegistered(feedback,p))return;if(category.SelectedItem is not string cat)throw new ArgumentException("Select category.");var m=WorkWindowFields.DecimalMinutes(minutes.Text);if(original!=null&&confirm.IsChecked!=true)throw new ArgumentException("Confirm corrected actual facts.");var input=new OverheadTimeInput(key,WorkWindowFields.Day(date),m,cat,note.Text);if(original==null)service.SubmitOverheadTime(input);else if(original.ReviewState=="Invalidated")service.ReplaceInvalidatedOverheadTime(original.Id,input);else service.ReplaceRejectedOverheadTime(original.Id,input);w.DialogResult=true;}catch(ArgumentException ex){MessageBox.Show(w,ex.Message);}catch(UnauthorizedAccessException){MessageBox.Show(w,"Access denied.");}catch(Exception){MessageBox.Show(w,"Submission failed; check history before retrying.");}};if(w.ShowDialog()==true)RefreshAfterSave("Office time saved.");
 }
 void ReplaceRejected()
 {
  if(entries.SelectedItem is not OwnWorkSubmission x||(x.ReviewState!="Rejected"&&x.ReviewState!="Invalidated")||x.ReplacementId.HasValue)throw new ArgumentException("Select an unreplaced rejected or invalidated project record.");
  if(x.IsDirectActivity){if(x.CurrentClosureId.HasValue)throw new ArgumentException("Closed-project direct work correction requires a reviewed procedure.");if(x.Kind=="Expense"){if(!service.SupportsDirectExpenses)throw new ArgumentException("Direct expense correction unavailable on this workspace.");SubmitDirectExpense(x);}else SubmitDirect(x);return;}
  Submit(x.Kind=="Expense",x,x.CurrentClosureId.HasValue);
 }
 void SubmitDirect(OwnWorkSubmission? original=null,DateOnly? entryDay=null)
 {
  var w=new Window{Owner=owner,Title=original==null?"Add project time":"Correct project time",Width=570,Height=520,WindowStartupLocation=WindowStartupLocation.CenterOwner};
  var panel=new StackPanel{Margin=new Thickness(16)};
  var day=new DatePicker{SelectedDate=(original?.Date??entryDay)?.ToDateTime(TimeOnly.MinValue)??DateTime.Today,IsEnabled=original==null};
  SetWeekBounds(day,entryDay);
  var project=new ComboBox{DisplayMemberPath="Label",IsEnabled=original==null};
  var activity=new ComboBox{IsEditable=true,IsReadOnly=original!=null,IsEnabled=original==null,ItemsSource=service.ReadOwnActivitySuggestions(),Text=original?.Task??""};
  var hours=new TextBox{MaxLength=12,Text=original?.Minutes is int m?(m/60m).ToString("0.########",CultureInfo.InvariantCulture):""};
  var note=new TextBox{MaxLength=1000,Height=85,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Text=original?.Description??""};
  var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};var save=new Button{Content=original==null?"Save time":"Save correction"};
  void Add(string label,Control field)=>RequiredFields.Add(panel,label,field);
  Add("Date",day);Add("Project",project);Add("Activity",activity);Add("Hours (decimal, e.g. 1.5)",hours);RequiredFields.Register(hours,()=>decimal.TryParse(hours.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value)&&value>0&&value<=24,"Enter positive hours, at most 24.");Add("Description",note);panel.Children.Add(feedback);panel.Children.Add(save);
  void LoadProjects(){try{var rows=service.ReadOwnDirectWorkChoicesCandidate(WorkWindowFields.Day(day));project.ItemsSource=rows;project.SelectedItem=original==null?(rows.Count==1?rows[0]:null):rows.SingleOrDefault(x=>x.AccessId==original.DirectAccessId);feedback.Text=rows.Count==0?"No eligible projects. Ask your manager for project access.":"";save.IsEnabled=rows.Count!=0&&(original==null||project.SelectedItem!=null);}catch(Exception){project.ItemsSource=null;save.IsEnabled=false;feedback.Text="Project access unavailable for this date.";}}
  day.SelectedDateChanged+=(_,_)=>LoadProjects();LoadProjects();w.Content=new ScrollViewer{Content=panel};
  var key=Guid.NewGuid();
  save.Click+=(_,_)=>{try{if(!RequiredFields.Check(feedback,(day,day.SelectedDate.HasValue,"Select a date."),(project,project.SelectedItem is DirectWorkChoice,"Select an authorized project."),(activity,!string.IsNullOrWhiteSpace(activity.Text),"Enter an activity."),(hours,decimal.TryParse(hours.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var entered)&&entered>0&&entered<=24,"Enter positive hours, at most 24."),(note,!string.IsNullOrWhiteSpace(note.Text),"Enter a work description.")))return;if(project.SelectedItem is not DirectWorkChoice selected)throw new ArgumentException("Select an authorized project.");var minutes=WorkWindowFields.DecimalMinutes(hours.Text);var input=new DirectTimeInput(key,selected.AccessId,original?.Task??activity.Text,WorkWindowFields.Day(day),minutes,note.Text);if(original==null)service.SubmitDirectTimeCandidate(input);else service.ReplaceDirectTimeCandidate(original.Id,input);w.DialogResult=true;}catch(ArgumentException ex){feedback.Text=ex.Message;}catch(UnauthorizedAccessException){feedback.Text="Access denied.";save.IsEnabled=false;}catch(Exception){feedback.Text="Save not confirmed. Check history before retrying.";save.IsEnabled=false;}};
  if(w.ShowDialog()==true)RefreshAfterSave("Project time saved.");
 }
 void SubmitDirectExpense(OwnWorkSubmission? original=null)
 {
  var w=new Window{Owner=exerciseExpenseForm==null?owner:null,Title=original==null?"Add project expense":"Correct project expense",Width=570,Height=560,WindowStartupLocation=WindowStartupLocation.CenterOwner};
  var p=new StackPanel{Margin=new Thickness(16)};
  var date=new DatePicker{SelectedDate=original?.Date.ToDateTime(TimeOnly.MinValue)??DateTime.Today,DisplayDateEnd=DateTime.Today,IsEnabled=original==null};
  var project=new ComboBox{DisplayMemberPath="Label",IsEnabled=original==null};
  var mileage=original==null?null:service.ReadMyMileageDetails(original.Id);
  var category=new ComboBox{ItemsSource=LocalPractice.ExpenseCategories.Concat(new[]{"Mileage"}).ToArray(),SelectedItem=mileage!=null?"Mileage":original?.Category,IsEnabled=original==null};
  var amount=new TextBox{MaxLength=20,Text=mileage!=null?mileage.Miles.ToString("0.##",CultureInfo.InvariantCulture):original?.Amount?.ToString("0.00",CultureInfo.InvariantCulture)??""};
  var note=new TextBox{MaxLength=1000,Height=90,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Text=original?.Description??""};
  var confirm=new CheckBox{Content="Confirm corrected expense and supporting evidence."};
  var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};var save=new Button{Content=original==null?"Save expense":"Save correction"};
  void Field(string label,Control c)=>RequiredFields.Add(p,label,c);
  Field("Expense date",date);Field("Project",project);Field("Category",category);var quantityLabel=RequiredFields.Add(p,"Amount (USD)",amount,true,()=>decimal.TryParse(amount.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value)&&value>0);var evidenceLabel=RequiredFields.Add(p,"Description and receipt evidence reference",note);
  void QuantityLabel(){var miles=Equals(category.SelectedItem,"Mileage");void Label(TextBlock b,string label){b.Inlines.Clear();b.Inlines.Add(new System.Windows.Documents.Run(label));b.Inlines.Add(new System.Windows.Documents.Run(" *"){Foreground=System.Windows.Media.Brushes.Firebrick});}Label(quantityLabel,miles?"Business miles":"Amount (USD)");Label(evidenceLabel,miles?"Business purpose / trip description":"Description and receipt evidence reference");}
  category.SelectionChanged+=(_,_)=>{amount.Clear();QuantityLabel();};QuantityLabel();
  if(original!=null)RequiredFields.Add(p,"Correction confirmation",confirm);
  p.Children.Add(feedback);p.Children.Add(save);w.Content=new ScrollViewer{Content=p};
  void Load()
  {
   project.ItemsSource=null;save.IsEnabled=false;
   try
   {
    var choices=service.ReadOwnDirectWorkChoicesCandidate(WorkWindowFields.Day(date));project.ItemsSource=choices;
    project.SelectedItem=original==null?(choices.Count==1?choices[0]:null):choices.SingleOrDefault(x=>x.AccessId==original.DirectAccessId);
    save.IsEnabled=choices.Count>0&&(original==null||project.SelectedItem!=null);
    feedback.Text=save.IsEnabled?"":"No eligible project access for this date. Contact your manager.";
   }
   catch(Exception){feedback.Text="Project access unavailable for this date.";}
  }
  date.SelectedDateChanged+=(_,_)=>Load();Load();var key=Guid.NewGuid();bool committed=false;
  save.Click+=(_,_)=>{
   try
   {
    if(committed)return;
    if(!RequiredFields.CheckRegistered(feedback,p))return;
    if(!RequiredFields.Check(feedback,(project,project.SelectedItem is DirectWorkChoice,"Select an authorized project."),(category,category.SelectedItem is string,"Select an expense category."),(amount,decimal.TryParse(amount.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var entered)&&entered>0,"Enter a positive expense amount or business mileage."),(note,!string.IsNullOrWhiteSpace(note.Text),"Enter the business purpose and supporting details.")))return;
    if(project.SelectedItem is not DirectWorkChoice selected||category.SelectedItem is not string cat)throw new ArgumentException("Select a project and category.");
    if(!decimal.TryParse(amount.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value))throw new ArgumentException(cat=="Mileage"?"Enter business miles.":"Enter a valid USD amount.");
    if(original!=null&&confirm.IsChecked!=true)throw new ArgumentException("Confirm corrected expense.");
    // Category is descriptive; use a stable activity for the direct target.
    if(cat=="Mileage")service.SubmitMileageCandidate(new(key,selected.AccessId,WorkWindowFields.Day(date),value,note.Text),original?.Id);
    else service.SubmitDirectExpenseRehearsal(new(key,selected.AccessId,original?.Task??"Project expense",WorkWindowFields.Day(date),value,cat,note.Text),original?.Id);
    committed=true;if(exerciseExpenseForm==null)w.DialogResult=true;
   }
   catch(ArgumentException ex){feedback.Text=ex.Message;}
   catch(UnauthorizedAccessException){feedback.Text="Access denied.";save.IsEnabled=false;}
   catch(Exception){feedback.Text="Save not confirmed. Close and check expense history before retrying.";save.IsEnabled=false;}
  };
  if(exerciseExpenseForm==null){if(w.ShowDialog()==true)RefreshAfterSave("Project expense saved for review.");}else{exerciseExpenseForm(w);if(committed)RefreshAfterSave("Project expense saved for review.");}
 }
 void Submit(bool expense,OwnWorkSubmission? original=null,bool historical=false,DateOnly? entryDay=null)
 {
  var w=new Window{Owner=owner,Title=historical?(original!=null?"Correct historical record — closed project":"Report historical actual work — closed project"):original!=null?"Replace rejected or invalidated record":expense?"Submit expense":"Submit time",Width=570,Height=historical?620:470,WindowStartupLocation=WindowStartupLocation.CenterOwner};var p=new StackPanel{Margin=new Thickness(16)};
  var date=new DatePicker{SelectedDate=(original?.Date??entryDay)?.ToDateTime(TimeOnly.MinValue)??DateTime.Today};SetWeekBounds(date,entryDay);if(historical&&original!=null)date.IsEnabled=false;RequiredFields.Add(p,"Work / expense date",date);
  var task=new ComboBox{DisplayMemberPath="WorkEntryLabel"};var taskStatus=new TextBlock{TextWrapping=TextWrapping.Wrap};
  if(original==null){
   RequiredFields.Add(p,"Task for selected date",task);p.Children.Add(taskStatus);
   void LoadTasks(){task.ItemsSource=null;task.IsEnabled=false;taskStatus.Text="";
    try{var day=WorkWindowFields.Day(date);if(day>DateOnly.FromDateTime(DateTime.Today))throw new ArgumentException("Select an actual work date, not a future date.");var rows=service.ReadMyWork(day,day).Where(x=>x.CanRecordActualOn(day,historical)).ToArray();task.ItemsSource=rows;task.IsEnabled=rows.Length>0;if(rows.Length==1)task.SelectedIndex=0;if(rows.Length==0)taskStatus.Text="No eligible started task for this date. Open My work to start an assigned task on an active project, or ask your manager to assign one.";}
    catch(UnauthorizedAccessException){taskStatus.Text="Work access denied.";}catch(ArgumentException ex){taskStatus.Text=ex.Message;}catch(Exception){taskStatus.Text="Task list unavailable. Change the date or reopen this form.";}}
   date.SelectedDateChanged+=(_,_)=>LoadTasks();LoadTasks();
  }else p.Children.Add(new TextBlock{Text=$"Original #{original.Id}: {original.ProjectNumber} / {original.Task}. Original decision remains in history; corrected facts require new review.",TextWrapping=TextWrapping.Wrap});
  var amount=new TextBox{MaxLength=expense?20:12,Text=original==null?"":expense?original.Amount?.ToString("0.00",CultureInfo.InvariantCulture)??"":original.Minutes.HasValue?(original.Minutes.Value/60m).ToString("0.########",CultureInfo.InvariantCulture):""};RequiredFields.Add(p,expense?"Expense USD":"Hours (decimal, e.g. 1.5)",amount,true,()=>decimal.TryParse(amount.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var v)&&v>0&&(expense||v<=24));
  var category=new ComboBox{ItemsSource=LocalPractice.ExpenseCategories,SelectedItem=original?.Category};if(expense)RequiredFields.Add(p,"Expense category",category);
  var note=new TextBox{MaxLength=1000,Height=100,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Text=original?.Description??""};RequiredFields.Add(p,expense?"Expense description and receipt evidence reference":"Work description",note);var historicalReason=new TextBox{MaxLength=1000,Height=65,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap};if(historical){RequiredFields.Add(p,"Reason for late reporting / evidence",historicalReason);p.Children.Add(new TextBlock{Text="Only actual work performed before closure is permitted; this does not authorize further work.",TextWrapping=TextWrapping.Wrap});}var confirm=new CheckBox{Content=historical?"I confirm the actual work or expense occurred before closure.":"I confirm these are corrected actual facts."};if(original!=null||historical)RequiredFields.Add(p,"Confirmation",confirm);var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=System.Windows.Media.Brushes.DarkRed};p.Children.Add(feedback);var save=new Button{Content=original==null?"Save":"Save correction"};p.Children.Add(save);w.Content=new ScrollViewer{Content=p};var key=Guid.NewGuid();
  void UpdateSave(){/* Save remains available to show field-specific validation; service still checks every authorization and record. */}
  task.SelectionChanged+=(_,_)=>UpdateSave();date.SelectedDateChanged+=(_,_)=>UpdateSave();amount.TextChanged+=(_,_)=>UpdateSave();category.SelectionChanged+=(_,_)=>UpdateSave();historicalReason.TextChanged+=(_,_)=>UpdateSave();confirm.Checked+=(_,_)=>UpdateSave();confirm.Unchecked+=(_,_)=>UpdateSave();UpdateSave();
  save.Click+=(_,_)=>{feedback.Text="";try{if(!RequiredFields.CheckRegistered(feedback,p))return;var taskId=original?.TaskId??(task.SelectedItem as ProjectTask)?.Id??throw new ArgumentException("Select a task.");if(original!=null&&confirm.IsChecked!=true)throw new ArgumentException("Confirm corrected actual facts.");int? minutes=null;decimal? cost=null;if(expense){if(!decimal.TryParse(amount.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var v))throw new ArgumentException("Enter USD amount.");cost=v;}else{minutes=WorkWindowFields.DecimalMinutes(amount.Text);}var input=new WorkSubmissionInput(key,taskId,WorkWindowFields.Day(date),expense?"Expense":"Time",minutes,cost,expense?category.SelectedItem as string:null,note.Text);if(historical){if(original!=null){if(!original.CurrentClosureId.HasValue)throw new ArgumentException("Current closure required.");service.ReplaceClosedProjectWork(original.Id,input,original.CurrentClosureId.Value,original.ReviewState=="Invalidated",historicalReason.Text,confirm.IsChecked==true);}else{if(task.SelectedItem is not ProjectTask selected||!selected.ClosureId.HasValue)throw new ArgumentException("Select current closed task.");service.SubmitHistoricalWork(input,selected.ClosureId.Value,historicalReason.Text,confirm.IsChecked==true);}}else if(original==null)service.SubmitWork(input);else if(original.ReviewState=="Invalidated")service.ReplaceInvalidatedWork(original.Id,input);else service.ReplaceRejectedWork(original.Id,input);w.DialogResult=true;}catch(ArgumentException ex){feedback.Text=ex.Message;}catch(UnauthorizedAccessException){feedback.Text="Access denied.";save.IsEnabled=false;}catch(Exception){feedback.Text="Submission failed. Close this form and check history before retrying.";save.IsEnabled=false;}};if(w.ShowDialog()==true)RefreshAfterSave(expense?"Expense saved.":"Time saved.");
 }
}
internal sealed class WorkReviewWindow:Window
{
 public WorkReviewWindow(LocalPractice service)
 {
  Title="Review time and expenses";Width=1080;Height=650;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  Content=new WorkReviewPage(service,this);
 }
}
internal sealed class WorkReviewPage:UserControl
{
 readonly Window owner;
 readonly LocalPractice service;readonly DataGrid reviews=WorkWindowFields.Grid(),billing=WorkWindowFields.Grid(),overheadReviews=WorkWindowFields.Grid();
 readonly DatePicker start=new(){SelectedDate=DateTime.Today.AddDays(-30)},end=new(){SelectedDate=DateTime.Today};
 readonly CheckBox pending=new(){Content="Pending decisions only",IsChecked=true};
 readonly TabControl reviewTabs=new();
 TabItem? classificationTab;
 readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
 internal string DecisionStatus=>status.Text;
 readonly Func<string,string?>? testReviewNote;
 readonly Func<bool,bool>? testOwnerConfirmation;
 public WorkReviewPage(LocalPractice service,Window owner,Func<string,string?>? testReviewNote=null,Func<bool,bool>? testOwnerConfirmation=null)
 {
  this.service=service;this.owner=owner;this.testReviewNote=testReviewNote;this.testOwnerConfirmation=testOwnerConfirmation;
  var root=new DockPanel{Margin=new Thickness(16)};var head=new StackPanel();head.Children.Add(new TextBlock{Text="Review time and expenses",FontSize=24,FontWeight=FontWeights.SemiBold});head.Children.Add(new TextBlock{Text="Review actual work and classify client billing when authorized. No invoice or payment is issued.",TextWrapping=TextWrapping.Wrap});var filters=new WrapPanel();filters.Children.Add(new TextBlock{Text="From",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,4,0)});filters.Children.Add(start);filters.Children.Add(new TextBlock{Text="Through",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,4,0)});filters.Children.Add(end);filters.Children.Add(pending);WorkWindowFields.Button(filters,"Refresh",()=>Run(Refresh));if(service.Can("Work.Review"))WorkWindowFields.Button(filters,"Weekly time review",()=>Run(()=>{new WeeklyReviewWindow(service){Owner=owner}.ShowDialog();Refresh();}));if(service.Can("Work.Review")&&service.Can("Work.Correct"))WorkWindowFields.Button(filters,"Attendance corrections",()=>Run(()=>new AttendanceCorrectionWindow(service){Owner=owner}.ShowDialog()));head.Children.Add(filters);head.Children.Add(status);DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
  var tabs=reviewTabs;DockPanel Page(DataGrid g,params (string Label,Action Action)[] buttons){var p=new DockPanel();var top=new StackPanel();var bar=new WrapPanel();var advanced=new WrapPanel();foreach(var (label,action) in buttons)WorkWindowFields.Button(label is "Approve" or "Reject" or "Billable" or "Nonbillable" or "Save client billing"?bar:advanced,label,()=>Run(action));top.Children.Add(bar);if(advanced.Children.Count>0)top.Children.Add(new Expander{Header="Corrections and history",Content=advanced,IsExpanded=false});if(ReferenceEquals(g,reviews)&&service.Can("Work.Review")&&service.Can("Billing.Classify")){var legend=new WrapPanel{Margin=new Thickness(0,8,0,6)};legend.Children.Add(new TextBlock{Text="Client billing:",FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0)});foreach(var (value,label) in new (bool? Value,string Label)[]{(true,"Billable"),(false,"Nonbillable"),(null,"Not classified")}){var sample=new CheckBox{IsThreeState=true,IsChecked=value,Content=label,IsHitTestVisible=false,Focusable=false,Margin=new Thickness(0,0,20,0),VerticalAlignment=VerticalAlignment.Center};legend.Children.Add(sample);}top.Children.Add(legend);}DockPanel.SetDock(top,Dock.Top);p.Children.Add(top);p.Children.Add(g);return p;}
  foreach(var g in new[]{reviews,billing})WorkWindowFields.Columns(g,("Employee","Employee"),("Project","ProjectNumber"),("Activity / task","Task"),("Kind","Kind"),("Date","Date"),("Hours","Hours"),("Expense USD","Amount"),("Category","Category"),("Business miles","MileageMiles"),("Description","Description"));
  WorkWindowFields.Columns(reviews,("Record ID","Id"),("Replaces","ReplacesId"),("Replacement","ReplacementId"),("Current closure","CurrentClosureId"),("Entry closure","ClosureId"),("Historical evidence","HistoricalReason"),("Review","ReviewState"));WorkWindowFields.Columns(billing,("Classification","Classification"));
  WorkWindowFields.Columns(overheadReviews,("Record ID","Id"),("Replaces","ReplacesId"),("Replacement","ReplacementId"),("Employee","Employee"),("Date","Date"),("Hours","Hours"),("Category","Category"),("Description","Description"),("Review","ReviewState"));
  if(service.Can("Work.Review")){var actions=new List<(string Label,Action Action)>{("Approve",()=>Review(true)),("Reject",()=>Review(false))};if(service.Can("Billing.Classify"))actions.Add(("Save client billing",SaveSelectedBilling));if(service.SupportsDirectExpenses&&service.Can("Billing.Rates"))actions.Add(("Mileage financial details",ViewMileageFinancialDetails));if(service.Can("Work.Correct")){actions.Add(("Invalidate erroneous approved fact",InvalidateApproved));actions.Add(("Invalidation evidence",ViewInvalidation));if(service.Can("Billing.Invoices.View")&&service.Can("Billing.Invoices.Edit"))actions.Add(("Reconcile cancelled allocations",ReconcileAllocations));}tabs.Items.Add(new TabItem{Header="Review project work",Content=Page(reviews,actions.ToArray())});var overheadActions=new List<(string Label,Action Action)>{("Approve",()=>ReviewOverhead(true)),("Reject",()=>ReviewOverhead(false))};if(service.Can("Work.Correct")){overheadActions.Add(("Invalidate erroneous approved overhead",InvalidateOverhead));overheadActions.Add(("Invalidation evidence",ViewOverheadInvalidation));}tabs.Items.Add(new TabItem{Header="Office time",Content=Page(overheadReviews,overheadActions.ToArray())});}
  if(service.Can("Billing.Classify")&&!service.Can("Work.Review")){classificationTab=new TabItem{Header="Client billing classification",Content=Page(billing,("Billable",()=>Classify(true)),("Nonbillable",()=>Classify(false)))};tabs.Items.Add(classificationTab);}
  var details=new CheckBox{Content="Show record details",Margin=new Thickness(4)};filters.Children.Add(details);var technical=reviews.Columns.Skip(10).Take(6).Concat(overheadReviews.Columns.Take(3)).ToArray();if(service.Can("Billing.Classify")&&service.Can("Work.Review")){var factory=new FrameworkElementFactory(typeof(CheckBox));factory.SetValue(CheckBox.IsThreeStateProperty,true);factory.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);factory.SetBinding(CheckBox.IsCheckedProperty,new Binding("ClientBillable"){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged});factory.SetBinding(UIElement.IsEnabledProperty,new Binding("CanSelectBilling"));factory.AddHandler(System.Windows.Input.Mouse.PreviewMouseDownEvent,new System.Windows.Input.MouseButtonEventHandler((sender,_)=>{if(sender is CheckBox box&&box.DataContext is WorkReviewRow row)reviews.SelectedItem=row;}));reviews.Columns.Insert(0,new DataGridTemplateColumn{Header="Client billable",CellTemplate=new DataTemplate{VisualTree=factory}});}void ShowDetails(bool show){foreach(var col in technical)col.Visibility=show?Visibility.Visible:Visibility.Collapsed;}ShowDetails(false);details.Checked+=(_,_)=>ShowDetails(true);details.Unchecked+=(_,_)=>ShowDetails(false);
  root.Children.Add(tabs);Content=root;start.SelectedDateChanged+=(_,_)=>ClearFilters();end.SelectedDateChanged+=(_,_)=>ClearFilters();pending.Checked+=(_,_)=>Run(Refresh);pending.Unchecked+=(_,_)=>Run(Refresh);Run(Refresh);
 }
 void Run(Action a){try{a();}catch(UnauthorizedAccessException){reviews.ItemsSource=billing.ItemsSource=overheadReviews.ItemsSource=null;status.Text="Access denied.";}catch(ArgumentException e){status.Text=e.Message;}catch(Exception){reviews.ItemsSource=billing.ItemsSource=overheadReviews.ItemsSource=null;status.Text="Operation failed. Refresh before retrying.";}}
 void OpenClassification(){if(classificationTab==null||!service.Can("Billing.Classify"))throw new UnauthorizedAccessException();Refresh();reviewTabs.SelectedItem=classificationTab;status.Text=billing.Items.Count==0?"No approved work awaiting classification for these dates. Clear Pending decisions only to view prior classifications.":"Select approved work and choose Billable or Nonbillable.";} 
 void ClearFilters(){reviews.ItemsSource=billing.ItemsSource=overheadReviews.ItemsSource=null;status.Text="Refresh for selected dates.";}
 void Refresh(){ClearFilters();var a=WorkWindowFields.Day(start);var b=WorkWindowFields.Day(end);var canBill=service.Can("Billing.Classify");var canReview=service.Can("Work.Review");var classified=canBill?service.ReadBillingWork(a,b,pending.IsChecked==true):Array.Empty<WorkBillingRow>();if(canReview){var rows=service.ReadWorkReview(a,b,pending.IsChecked==true,canBill);var map=classified.ToDictionary(x=>x.Id);foreach(var row in rows){var exists=map.TryGetValue(row.Id,out var c);row.ClientBillable=c?.Classification switch{"Billable"=>true,"Nonbillable"=>false,_=>null};row.CanSelectBilling=canBill&&(row.ReviewState=="Submitted"||row.ReviewState=="Approved"&&exists&&c!.Classification=="Unclassified");}reviews.ItemsSource=rows;overheadReviews.ItemsSource=service.ReadOverheadReview(a,b,pending.IsChecked==true);}if(canBill)billing.ItemsSource=classified;status.Text="";}
 string? DecisionNote(string title)=>testReviewNote==null?WorkWindowFields.Note(owner,title):testReviewNote(title);
 bool ConfirmOwner(bool own)=>!own||(testOwnerConfirmation!=null?testOwnerConfirmation(own):MessageBox.Show(owner,"You submitted this record. Explicitly proceed under the enabled single-owner exception using your recorded justification?","Owner exception",MessageBoxButton.YesNo,MessageBoxImage.Warning)==MessageBoxResult.Yes);
 void RefreshDecision(string outcome){try{Refresh();status.Text=outcome;}catch(Exception){ClearFilters();status.Text=outcome+". Refresh failed; reload before another decision.";}}
 string? ReviewDecisionNote(string title,bool own)
 {
  if(testReviewNote!=null){var note=testReviewNote(title);return note!=null&&ConfirmOwner(own)?note:null;}
  return WorkWindowFields.Note(owner,title,own);
 }
 void Review(bool approved)
 {
  if(reviews.SelectedItem is not WorkReviewRow r||r.ReviewState!="Submitted")throw new ArgumentException("Select a submitted record.");
  bool own;try{own=service.WorkReviewRequiresOwnerConfirmation(r.Id,approved);}catch(UnauthorizedAccessException){status.Text="Review not authorized. For self-approval, check the enabled and eligible owner approval policy; otherwise use an independent authorized reviewer.";return;}
  var classify=approved&&r.CanSelectBilling&&r.ClientBillable.HasValue&&service.Can("Billing.Classify");
  var n=ReviewDecisionNote(classify?"Approve work and confirm client billing":approved?"Approve work":"Reject work",own);if(n==null)return;
  var outcome=classify?service.ApproveAndClassifyWork(r.Id,r.ClientBillable!.Value,n,own):service.ReviewWork(r.Id,approved,n,own);
  RefreshDecision(outcome+(approved&&!classify?" — client billing can be decided later.":""));
 }
 void SaveSelectedBilling()
 {
  if(reviews.SelectedItem is not WorkReviewRow r||r.ReviewState!="Approved"||!r.CanSelectBilling||!r.ClientBillable.HasValue)throw new ArgumentException("Select an approved unclassified record and choose its client-billable checkbox.");
  bool own;try{own=service.WorkClassificationRequiresOwnerConfirmation(r.Id);}catch(UnauthorizedAccessException){status.Text="Billing classification not authorized. Check the owner approval policy or use an independent authorized reviewer.";return;}
  var note=ReviewDecisionNote("Confirm client billing classification",own);if(note==null)return;RefreshDecision(service.ClassifyWork(r.Id,r.ClientBillable.Value,note,own));
 }
 void ViewMileageFinancialDetails()
 {
  if(reviews.SelectedItem is not WorkReviewRow r||r.Kind!="Expense")throw new ArgumentException("Select a mileage expense.");
  var detail=service.ReadMileageFinancialDetails(r.Id)??throw new ArgumentException("Select a mileage expense.");
  MessageBox.Show(owner,$"Business miles: {detail.Miles:0.##}\nRate: {detail.DollarsPerMile:0.####} USD/mile\nCalculated reimbursement: {detail.Reimbursement:C}\nRate effective: {detail.EffectiveOn:MMM d, yyyy}\nCalculated amount is not confirmation of payment.","Mileage financial details");
 }
 void InvalidateApproved()
 {
  if(reviews.SelectedItem is not WorkReviewRow r||r.ReviewState!="Approved")throw new ArgumentException("Select an approved fact (disable pending-only filter).");
  if(MessageBox.Show(owner,"Only demonstrably erroneous or duplicate entries never allocated to an invoice may be invalidated. Do not invalidate actual earned wages or valid reimbursement. Original approval stays in history. Continue?","Confirm correction",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
  var reason=WorkWindowFields.Note(owner,"Document factual error");if(reason==null)return;
  if(r.CurrentClosureId.HasValue)service.InvalidateClosedProjectWork(r.Id,r.CurrentClosureId.Value,reason,true);else service.InvalidateApprovedWork(r.Id,reason,true);Refresh();status.Text="Invalidation recorded. No payroll or accounting transaction created.";
 }
 void ReconcileAllocations()
 {
  if(reviews.SelectedItem is not WorkReviewRow r||r.ReviewState!="Approved")throw new ArgumentException("Select approved erroneous work.");
  var review=service.ReadWorkAllocationReview(r.ProjectId,r.Id);
  var details=string.Join("\n",review.Allocations.Select(x=>$"{x.DraftNumber} | {x.State} | USD {x.Amount:0.00}\nSHA256: {x.PayloadHash}"));
  if(!review.Eligible){MessageBox.Show(owner,"Not eligible for cancelled-only correction. Approved, live, exported or otherwise unresolved allocations remain protected.\n"+details,"Allocation review");return;}
  if(MessageBox.Show(owner,$"Source #{r.Id}; exact allocation evidence:\n{details}\n\nConfirm only if the work fact is demonstrably erroneous AND independent review confirms no external invoice was issued, including manual issuance outside this software. This does not reverse wages, payments or invoices. Continue?","Cancelled allocation reconciliation",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
  var note=WorkWindowFields.Note(owner,"Document factual error and evidence of no external issuance");if(note==null)return;
  service.ReconcileCancelledWorkAllocations(r.ProjectId,r.Id,review.EvidenceHash,r.CurrentClosureId,note,true);Refresh();status.Text="Cancelled allocation reconciliation recorded; no accounting transaction created.";
 }
 void ViewInvalidation()
 {
  if(reviews.SelectedItem is not WorkReviewRow r)throw new ArgumentException("Select a submission.");
  var e=service.ReadWorkInvalidation(r.Id)??throw new ArgumentException("No invalidation recorded.");
  MessageBox.Show(owner,$"Record #{e.SubmissionId}\nActor ID: {e.ActorId}\nRecorded (local): {LocalTimestampConverter.Display(e.RecordedUtc)}\nReason: {e.Reason}\nClosure ID: {e.ClosureId?.ToString()??"Active project"}\nAllocation review SHA256: {e.AllocationReviewHash??"Not applicable"}","Invalidation evidence");
 }
 void InvalidateOverhead()
 {
  if(overheadReviews.SelectedItem is not OverheadReviewRow r||r.ReviewState!="Approved")throw new ArgumentException("Select an approved overhead fact (disable pending-only filter).");
  if(MessageBox.Show(owner,"Invalidate only a demonstrably erroneous or duplicate entry, never actual earned wages or valid time worked. Original approval remains in history. Continue?","Confirm overhead correction",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
  var reason=WorkWindowFields.Note(owner,"Document factual error");if(reason==null)return;
  service.InvalidateApprovedOverhead(r.Id,reason,true);Refresh();status.Text="Overhead invalidation recorded. No payroll or accounting transaction created.";
 }
 void ViewOverheadInvalidation()
 {
  if(overheadReviews.SelectedItem is not OverheadReviewRow r)throw new ArgumentException("Select overhead submission.");
  var e=service.ReadOverheadInvalidation(r.Id)??throw new ArgumentException("No invalidation recorded.");
  MessageBox.Show(owner,$"Record #{e.SubmissionId}\nActor ID: {e.ActorId}\nRecorded (local): {LocalTimestampConverter.Display(e.RecordedUtc)}\nReason: {e.Reason}","Overhead invalidation evidence");
 }
 void ReviewOverhead(bool approved){if(overheadReviews.SelectedItem is not OverheadReviewRow r)throw new ArgumentException("Select overhead submission.");var own=service.WorkReviewRequiresOwnerConfirmation(r.Id,approved,true);var n=WorkWindowFields.Note(owner,own?"Owner office-time review justification":approved?"Approve overhead facts":"Reject overhead facts");if(n==null||!ConfirmOwner(own))return;var outcome=service.ReviewOverheadTime(r.Id,approved,n,own);RefreshDecision(outcome);}
 void Classify(bool billable){if(billing.SelectedItem is not WorkBillingRow r)throw new ArgumentException("Select approved work.");var own=service.WorkClassificationRequiresOwnerConfirmation(r.Id);var n=DecisionNote(own?"Owner billing classification justification":"Classify billing");if(n==null||!ConfirmOwner(own))return;var outcome=service.ClassifyWork(r.Id,billable,n,own);RefreshDecision(outcome);}
}
