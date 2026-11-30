using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;

// Weekly read-only rollup over the existing authorized submission services.
// Individual saves continue to use the established immutable work ledger.
internal sealed class TimesheetWeekPage:UserControl
{
 readonly LocalPractice service;
 readonly DataGrid grid=WorkWindowFields.Grid();
 readonly TextBlock period=new(){TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold};
 readonly TextBlock totals=new(){TextWrapping=TextWrapping.Wrap};
 readonly ComboBox entryDay=new(){MinWidth=150,DisplayMemberPath="Label"};
 readonly Button projectEntry=new(){Content="Add project time"},officeEntry=new(){Content="Add office time"},weeklyEntry=new(){Content="Enter weekly hours",IsEnabled=false};
 DateOnly monday=TimesheetWeekSummary.MondayOf(DateOnly.FromDateTime(DateTime.Today));
 public TimesheetWeekPage(LocalPractice service,Action<DateOnly> addProject,Action<DateOnly> addOffice)
 {
  this.service=service;
  var root=new DockPanel();var top=new StackPanel();
  var navigation=new WrapPanel();
  WorkWindowFields.Button(navigation,"Previous week",()=>Move(-7));
  WorkWindowFields.Button(navigation,"Current week",()=>{monday=TimesheetWeekSummary.MondayOf(DateOnly.FromDateTime(DateTime.Today));Refresh();});
  WorkWindowFields.Button(navigation,"Next week",()=>Move(7));
  WorkWindowFields.Button(navigation,"Refresh",Refresh);
  WorkWindowFields.Button(navigation,"My requests",()=>{try{new EmployeeRequestsWindow(service){Owner=Window.GetWindow(this)}.ShowDialog();Refresh();}catch(Exception){Clear("Requests unavailable. Refresh to continue.");}});
  top.Children.Add(navigation);top.Children.Add(period);
  var actions=new WrapPanel();
  actions.Children.Add(new TextBlock{Text="Entry date",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(2)});actions.Children.Add(entryDay);
  actions.Children.Add(weeklyEntry);actions.Children.Add(projectEntry);actions.Children.Add(officeEntry);
  weeklyEntry.Click+=(_,_)=>{try{new WeeklyTimeEntryWindow(service,monday){Owner=Window.GetWindow(this)}.ShowDialog();Refresh();}catch(Exception){Clear("Weekly entry unavailable. Refresh saved records before retrying.");}};
  projectEntry.Click+=(_,_)=>{if(entryDay.SelectedItem is EntryDate selected){addProject(selected.Day);Refresh();}};
  officeEntry.Click+=(_,_)=>{if(entryDay.SelectedItem is EntryDate selected){addOffice(selected.Day);Refresh();}};
  entryDay.SelectionChanged+=(_,_)=>projectEntry.IsEnabled=officeEntry.IsEnabled=entryDay.SelectedItem is EntryDate;
  top.Children.Add(actions);
  top.Children.Add(new TextBlock{Text="Use Enter weekly hours to collect and submit project and office time together. Previously saved records remain separate. Corrections are in the detail tabs.",TextWrapping=TextWrapping.Wrap});
  top.Children.Add(totals);
  DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
  WorkWindowFields.Columns(grid,("Project","Project"),("Activity","Activity"),("Review","Review"));
  foreach(var (label,property) in new[]{("Mon","Mon"),("Tue","Tue"),("Wed","Wed"),("Thu","Thu"),("Fri","Fri"),("Sat","Sat"),("Sun","Sun"),("Total","Total")})
   grid.Columns.Add(new DataGridTextColumn{Header=label,Binding=new Binding(property){StringFormat="0.00"},Width=DataGridLength.Auto});
  root.Children.Add(grid);Content=root;
 }
 void Move(int days)
 {
  try{monday=monday.AddDays(days);Refresh();}
  catch(ArgumentOutOfRangeException){Clear("Week outside supported dates.");}
 }
 public void Clear(string message){grid.ItemsSource=null;totals.Text=message;projectEntry.IsEnabled=officeEntry.IsEnabled=weeklyEntry.IsEnabled=false;}
 public void Refresh()
 {
  Clear("Loading weekly records.");
  try
  {
   var sunday=monday.AddDays(6);
   period.Text=$"{monday:MMM d, yyyy} – {sunday:MMM d, yyyy}";
   var week=service.ReadMyTimesheetWeek(monday);
   var prior=(entryDay.SelectedItem as EntryDate)?.Day;
   var today=DateOnly.FromDateTime(DateTime.Today);
   var days=Enumerable.Range(0,7).Select(i=>monday.AddDays(i)).Where(x=>x<=today).Select(x=>new EntryDate(x)).ToArray();
   entryDay.ItemsSource=days;
   entryDay.SelectedItem=days.FirstOrDefault(x=>x.Day==prior)??days.FirstOrDefault(x=>x.Day==today)??days.FirstOrDefault();
   projectEntry.IsEnabled=officeEntry.IsEnabled=weeklyEntry.IsEnabled=entryDay.SelectedItem is EntryDate;
   var items=week.Rows.Select(x=>new DisplayRow(x.Project,x.Activity,x.ReviewState,x.DailyMinutes,x.TotalMinutes)).ToList();
   items.Add(new DisplayRow("Total","Current recorded work","",week.Days.Select(x=>x.ActualMinutes).ToArray(),week.ActualMinutes));
   string leaveStatus;
   try
   {
    var usage=service.ReadMyTimesheetLeave(monday).Where(x=>x.PaidMinutes+x.UnpaidMinutes>0).ToArray();
    foreach(var group in usage.GroupBy(x=>new{x.Category,x.Status,x.ReviewChanged}))
    {
     var paid=week.Days.Select(d=>group.Where(x=>x.Date==d.Date).Sum(x=>x.PaidMinutes)).ToArray();
     var unpaid=week.Days.Select(d=>group.Where(x=>x.Date==d.Date).Sum(x=>x.UnpaidMinutes)).ToArray();
     var state=group.Key.ReviewChanged?"Needs review — excluded":group.Key.Status;
     if(paid.Sum()>0)items.Add(new DisplayRow("Leave",group.Key.Category,state,paid,paid.Sum()));
     if(unpaid.Sum()>0)items.Add(new DisplayRow("Leave",group.Key.Category=="Unpaid leave"?"Unpaid leave":group.Key.Category+" — unpaid",state+" (record only)",unpaid,unpaid.Sum()));
    }
    var credited=usage.Where(x=>!x.ReviewChanged&&x.Status!="Scheduled").Sum(x=>x.PaidMinutes);
    var unpaidTotal=usage.Sum(x=>x.UnpaidMinutes);
    var planned=usage.Where(x=>x.Status=="Scheduled"&&!x.ReviewChanged).Sum(x=>x.PaidMinutes);
    leaveStatus=$" | Approved/recorded paid leave {credited/60m:0.00} h | Work + paid leave {(week.ActualMinutes+credited)/60m:0.00} h (not payroll)";
    if(unpaidTotal>0)leaveStatus+=$" | Unpaid leave {unpaidTotal/60m:0.00} h (record only)";
    if(planned>0)leaveStatus+=$" | Future paid leave {planned/60m:0.00} h (scheduled)";
    if(usage.Any(x=>x.ReviewChanged))leaveStatus+=" — leave review needed; affected hours excluded";
   }
   catch(Exception){leaveStatus=" | Leave records unavailable";}
   // Missing historical schedules remain unknown; never display them as zero.
   try
   {
    var history=new EmployeeScheduleHistory(service.ReadMyScheduleAssignments().Select(x=>new EffectiveWorkSchedule(x.EffectiveOn,x.ToSchedule())));
    var scheduled=week.Days.Select(x=>history.ScheduledMinutes(x.Date)).ToArray();
    items.Insert(0,new DisplayRow("Schedule","Expected availability","",scheduled,scheduled.All(x=>x.HasValue)?scheduled.Sum(x=>x!.Value):null));
   }
   catch(Exception){items.Insert(0,new DisplayRow("Schedule","Unavailable","",new int?[7],null));}
   grid.ItemsSource=items;
   string Hours(int n)=>(n/60m).ToString("0.00",CultureInfo.CurrentCulture);
   totals.Text=$"Project {Hours(week.Days.Sum(x=>x.ProjectMinutes))} h | Office {Hours(week.Days.Sum(x=>x.OfficeMinutes))} h | Recorded work {Hours(week.ActualMinutes)} h | Pending {Hours(week.PendingMinutes)} h | Approved {Hours(week.ApprovedMinutes)} h"+leaveStatus;
  }
  catch(UnauthorizedAccessException){Clear("Access denied or employee profile unavailable.");}
  catch(ArgumentException ex){Clear(ex.Message);}
  catch(Exception){Clear("Weekly records unavailable. Refresh before relying on totals.");}
 }
 sealed record EntryDate(DateOnly Day){public string Label=>Day.ToString("ddd, MMM d",CultureInfo.CurrentCulture);}
 sealed class DisplayRow
 {
  public string Project{get;} public string Activity{get;} public string Review{get;}
  readonly IReadOnlyList<int?> minutes;
  public decimal? Mon=>minutes[0]/60m;public decimal? Tue=>minutes[1]/60m;public decimal? Wed=>minutes[2]/60m;
  public decimal? Thu=>minutes[3]/60m;public decimal? Fri=>minutes[4]/60m;public decimal? Sat=>minutes[5]/60m;public decimal? Sun=>minutes[6]/60m;
  public decimal? Total{get;}
  public DisplayRow(string project,string activity,string review,IReadOnlyList<int> values,int total)
  :this(project,activity,review,values.Select(x=>(int?)x).ToArray(),total){}
  public DisplayRow(string project,string activity,string review,IReadOnlyList<int?> values,int? total)
  {Project=project;Activity=activity;Review=review;minutes=values;Total=total/60m;}
 }
}
