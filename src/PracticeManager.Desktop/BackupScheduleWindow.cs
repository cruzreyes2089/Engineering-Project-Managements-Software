using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;

internal sealed class BackupScheduleWindow:Window
{
 public BackupScheduleWindow(LocalPractice service)
 {
  Title="Backup settings";Width=600;Height=650;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  var saved=service.ReadManagedBackupSchedule();var settings=saved.Schedule;
  var p=new StackPanel{Margin=new Thickness(18)};
  p.Children.Add(new TextBlock{Text=Title,FontSize=24,FontWeight=FontWeights.SemiBold});
  if(saved.Revision==0)p.Children.Add(new TextBlock{Text="Suggested settings below. Your existing daily policy stays in effect until you save.",TextWrapping=TextWrapping.Wrap});
  p.Children.Add(new TextBlock{Text="Backup method",Margin=new Thickness(0,8,0,4)});
  var enabled=new RadioButton{Content="While application is running",IsChecked=settings.Enabled,GroupName="BackupMethod"};
  var manual=new RadioButton{Content="Manual only",IsChecked=!settings.Enabled,GroupName="BackupMethod"};
  var unattended=new RadioButton{Content="Unattended — dedicated computer or server (not available yet)",IsEnabled=false,GroupName="BackupMethod"};
  p.Children.Add(enabled);p.Children.Add(manual);p.Children.Add(unattended);
  var daysLabel=RequiredFields.Label("Back up on these days",settings.Enabled);p.Children.Add(daysLabel);
  var days=new WrapPanel();var checks=new Dictionary<DayOfWeek,CheckBox>();
  foreach(var day in new[]{DayOfWeek.Monday,DayOfWeek.Tuesday,DayOfWeek.Wednesday,DayOfWeek.Thursday,DayOfWeek.Friday,DayOfWeek.Saturday,DayOfWeek.Sunday})
  {
   var check=new CheckBox{Content=day.ToString(),IsChecked=settings.Includes(day),Margin=new Thickness(0,3,12,3),MinWidth=115};
   days.Children.Add(check);checks.Add(day,check);
  }
  p.Children.Add(days);
  
  var time=new TextBox{Text=new TimeOnly(settings.MinuteOfDay/60,settings.MinuteOfDay%60).ToString("h:mm tt",CultureInfo.InvariantCulture),MaxLength=12};var timeLabel=RequiredFields.Add(p,"Backup time (local, e.g. 11:59 PM)",time,false,()=>!time.IsEnabled||TimeOnly.TryParseExact(time.Text.Trim(),new[]{"h:mm tt","hh:mm tt","H:mm","HH:mm"},CultureInfo.InvariantCulture,DateTimeStyles.None,out _));
  
  var keep=new TextBox{Text=settings.KeepCount.ToString(CultureInfo.InvariantCulture),MaxLength=3};var keepLabel=RequiredFields.Add(p,"Number of automatic backups to keep (1–100)",keep,false,()=>!keep.IsEnabled||int.TryParse(keep.Text,NumberStyles.None,CultureInfo.InvariantCulture,out var n)&&n>=1&&n<=100);
  var catchUp=new CheckBox{Content="Run missed backup when next available",IsChecked=settings.CatchUp,Margin=new Thickness(0,12,0,4)};p.Children.Add(catchUp);
  p.Children.Add(new TextBlock{Text="Manual backups are not automatically removed. Older automatic backups are removed only after a new verified backup, with administrator authorization. If missed backups are off, the application has 30 minutes after the selected time to start.",TextWrapping=TextWrapping.Wrap});
  p.Children.Add(new TextBlock{Text="Unattended mode requires separate administrator setup and qualification. For running-app mode, an authorized user must be signed in. Manual backups remain available in either supported mode.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,8)});
  var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};p.Children.Add(feedback);
  var buttons=new WrapPanel();var save=new Button{Content="Save settings"};var cancel=new Button{Content="Cancel",IsCancel=true};buttons.Children.Add(save);buttons.Children.Add(cancel);p.Children.Add(buttons);
  void State(){days.IsEnabled=time.IsEnabled=keep.IsEnabled=catchUp.IsEnabled=enabled.IsChecked==true;RequiredFields.MarkRequired(daysLabel,"Back up on these days",days.IsEnabled);RequiredFields.MarkRequired(timeLabel,"Backup time (local, e.g. 11:59 PM)",time.IsEnabled);RequiredFields.MarkRequired(keepLabel,"Number of automatic backups to keep (1–100)",keep.IsEnabled);RequiredFields.Recheck(time);RequiredFields.Recheck(keep);if(!days.IsEnabled)daysLabel.Foreground=System.Windows.Media.Brushes.Black;}
  foreach(var check in checks.Values)check.Checked+=(_,_)=>{daysLabel.ClearValue(TextBlock.ForegroundProperty);};
  enabled.Checked+=(_,_)=>State();enabled.Unchecked+=(_,_)=>State();manual.Checked+=(_,_)=>State();State();
  save.Click+=(_,_)=>{
   try
   {
    if(!RequiredFields.CheckRegistered(feedback,p))return;
    if(enabled.IsChecked==true&&!checks.Values.Any(x=>x.IsChecked==true)){daysLabel.Foreground=System.Windows.Media.Brushes.Firebrick;feedback.Text="Select at least one automatic backup day.";return;}
    var parsed=new TimeOnly(settings.MinuteOfDay/60,settings.MinuteOfDay%60);var count=settings.KeepCount;if(enabled.IsChecked==true&&(!TimeOnly.TryParseExact(time.Text.Trim(),new[]{"h:mm tt","hh:mm tt","H:mm","HH:mm"},CultureInfo.InvariantCulture,DateTimeStyles.None,out parsed)||!int.TryParse(keep.Text,NumberStyles.None,CultureInfo.InvariantCulture,out count)))throw new ArgumentException("Enter a valid backup time and number of copies.");
    var mask=checks.Where(x=>x.Value.IsChecked==true).Aggregate(0,(m,x)=>m|(1<<(int)x.Key));
    var next=new BackupSchedule(enabled.IsChecked==true,mask,parsed.Hour*60+parsed.Minute,count,catchUp.IsChecked==true);next.Validate();
    if(MessageBox.Show(this,"Save this backup policy? Existing backups are not removed now. Future verified automatic backups may retire older automatic copies according to the selected limit.","Confirm backup settings",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
    service.SaveManagedBackupSchedule(saved.Revision,next);DialogResult=true;
   }
   catch(ArgumentException ex){feedback.Text=ex.Message;}
   catch(UnauthorizedAccessException){feedback.Text="Access denied.";save.IsEnabled=false;}
   catch(Exception){feedback.Text="Settings not confirmed. Reopen before retrying.";save.IsEnabled=false;}
  };
  Content=new ScrollViewer{Content=p,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
 }
}
