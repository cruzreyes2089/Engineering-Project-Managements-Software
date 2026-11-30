using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;

internal sealed class EmployeeScheduleWindow:Window
{
 public EmployeeScheduleWindow(LocalPractice service,EmployeeRecord employee)
 {
  Title="Employee work schedule";Width=650;Height=660;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  var prior=service.ReadEmployeeScheduleAssignments(employee.Id);
  var p=new StackPanel{Margin=new Thickness(16)};
  p.Children.Add(new TextBlock{Text=employee.First+" "+employee.Last,FontSize=22,FontWeight=FontWeights.SemiBold});
  p.Children.Add(new TextBlock{Text="Scheduled availability only. This does not establish an overtime exemption or authorize an alternative workweek for payroll.",TextWrapping=TextWrapping.Wrap});
  var history=WorkWindowFields.Grid();history.Height=135;WorkWindowFields.Columns(history,("Effective date","Effective"),("Cycle starts","Anchor"),("Week 1 hours","First"),("Week 2 hours","Second"));
  history.ItemsSource=prior.Select(x=>new{Effective=x.EffectiveOn.ToString("yyyy-MM-dd"),Anchor=x.CycleMonday.ToString("yyyy-MM-dd"),First=x.DailyMinutes.Take(7).Sum()/60m,Second=x.DailyMinutes.Length==14?(decimal?)x.DailyMinutes.Skip(7).Sum()/60m:null}).ToArray();
  p.Children.Add(history);
  var today=DateOnly.FromDateTime(DateTime.Today);var earliest=prior.Count>0&&prior[^1].EffectiveOn>=today?prior[^1].EffectiveOn.AddDays(1):today;
  var effective=new DatePicker{SelectedDate=earliest.ToDateTime(TimeOnly.MinValue),DisplayDateStart=earliest.ToDateTime(TimeOnly.MinValue)};
  var preset=new ComboBox{ItemsSource=new[]{"5/8","4/10","9/80","Custom 7-day","Custom 14-day"},SelectedIndex=0};
  var off=new ComboBox{ItemsSource=new[]{DayOfWeek.Monday,DayOfWeek.Tuesday,DayOfWeek.Wednesday,DayOfWeek.Thursday,DayOfWeek.Friday},SelectedIndex=4};
  var anchor=new DatePicker{SelectedDate=TimesheetWeekSummary.MondayOf(earliest).ToDateTime(TimeOnly.MinValue)};
  var custom=new TextBox{Text="8,8,8,8,8,0,0",MaxLength=160};
  RequiredFields.Add(p,"Effective date",effective);RequiredFields.Add(p,"Schedule",preset);var offLabel=RequiredFields.Add(p,"4/10 day off",off,false,()=>!off.IsEnabled||off.SelectedItem!=null);var anchorLabel=RequiredFields.Add(p,"First cycle Monday (working-Friday week for 9/80)",anchor,false,()=>!anchor.IsEnabled||anchor.SelectedDate.HasValue&&anchor.SelectedDate.Value.DayOfWeek==DayOfWeek.Monday);var customLabel=RequiredFields.Add(p,"Custom decimal hours, Monday–Sunday (repeat for second week)",custom,false,()=>!custom.IsEnabled||custom.Text.Split(',').Length==(preset.SelectedIndex==3?7:14)&&custom.Text.Split(',').All(x=>decimal.TryParse(x.Trim(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var h)&&h>=0&&h<=24&&h*60m==decimal.Truncate(h*60m)));
  void State(){off.IsEnabled=preset.SelectedIndex==1;anchor.IsEnabled=preset.SelectedIndex>=2;custom.IsEnabled=preset.SelectedIndex>=3;RequiredFields.MarkRequired(offLabel,"4/10 day off",off.IsEnabled);RequiredFields.MarkRequired(anchorLabel,"First cycle Monday (working-Friday week for 9/80)",anchor.IsEnabled);RequiredFields.MarkRequired(customLabel,"Custom decimal hours, Monday–Sunday (repeat for second week)",custom.IsEnabled);foreach(var c in new Control[]{off,anchor,custom})RequiredFields.Recheck(c);}
  preset.SelectionChanged+=(_,_)=>State();State();
  var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};p.Children.Add(feedback);
  var save=new Button{Content="Assign schedule"};p.Children.Add(save);
  save.Click+=(_,_)=>{
   try
   {
    if(!RequiredFields.CheckRegistered(feedback,p))return;
    var date=WorkWindowFields.Day(effective);
    var start=preset.SelectedIndex>=2?WorkWindowFields.Day(anchor):TimesheetWeekSummary.MondayOf(date);
    RecurringWorkSchedule schedule;
    if(preset.SelectedIndex==0)schedule=RecurringWorkSchedule.Standard(start);
    else if(preset.SelectedIndex==1)schedule=RecurringWorkSchedule.FourTen(start,(DayOfWeek)off.SelectedItem);
    else if(preset.SelectedIndex==2)schedule=RecurringWorkSchedule.NineEighty(start);
    else
    {
     var fields=custom.Text.Split(',');if(fields.Length!=(preset.SelectedIndex==3?7:14))throw new ArgumentException("Enter exactly seven or fourteen daily hour values.");
     var values=fields.Select(x=>{if(!decimal.TryParse(x.Trim(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var h)||h<0||h>24||h*60m!=decimal.Truncate(h*60m))throw new ArgumentException("Enter 0–24 hours in exact minute increments.");return (int)(h*60m);}).ToArray();
     schedule=new RecurringWorkSchedule(start,values);
    }
    if(MessageBox.Show(this,"Assign this availability schedule from the selected date? Earlier assignments are preserved. This does not change actual time or payroll classification.","Confirm schedule",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
    service.AssignEmployeeSchedule(employee.Id,prior.Count,date,schedule);DialogResult=true;
   }
   catch(ArgumentException ex){feedback.Text=ex.Message;}
   catch(UnauthorizedAccessException){feedback.Text="Access denied.";save.IsEnabled=false;}
   catch(Exception){feedback.Text="Assignment not confirmed. Reopen before retrying.";save.IsEnabled=false;}
  };
  Content=new ScrollViewer{Content=p,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
 }
}
