using System.Windows;
using System.Windows.Controls;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;
internal sealed class PayPeriodSettingsWindow:Window
{
 public PayPeriodSettingsWindow(LocalPractice service)
 {
  Title="Pay period settings";Width=510;Height=380;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  var settings=service.ReadPayPeriodSettings();var p=new StackPanel{Margin=new Thickness(16)};
  p.Children.Add(new TextBlock{Text="Select the company reporting period. This controls date ranges only; it does not calculate wages or authorize payroll.",TextWrapping=TextWrapping.Wrap});
  var mode=new ComboBox{ItemsSource=new[]{"Weekly","Biweekly","Semimonthly","Monthly"},SelectedItem=settings.Policy?.Mode};RequiredFields.Add(p,"Pay period",mode);
  var anchor=new DatePicker{SelectedDate=settings.Policy?.Anchor.ToDateTime(TimeOnly.MinValue)};var anchorHeading=RequiredFields.Add(p,"Reference period start (weekly/biweekly)",anchor,false,()=>mode.SelectedItem is not ("Weekly" or "Biweekly")||anchor.SelectedDate.HasValue);p.Children.Add(new TextBlock{Text="Semimonthly uses 1–15 and 16–month end.",TextWrapping=TextWrapping.Wrap});
  var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};p.Children.Add(feedback);var save=new Button{Content="Save pay period"};p.Children.Add(save);
  void Update(){anchor.IsEnabled=mode.SelectedItem is "Weekly" or "Biweekly";anchorHeading.Inlines.Clear();anchorHeading.Inlines.Add(new System.Windows.Documents.Run("Reference period start (weekly/biweekly)"));if(anchor.IsEnabled)anchorHeading.Inlines.Add(new System.Windows.Documents.Run(" *"){Foreground=System.Windows.Media.Brushes.Firebrick});}mode.SelectionChanged+=(_,_)=>Update();Update();
  save.Click+=(_,_)=>{try{if(!RequiredFields.CheckRegistered(feedback,p))return;if(mode.SelectedItem is not string chosen)throw new ArgumentException("Select a pay period.");var day=chosen is "Weekly" or "Biweekly"?WorkWindowFields.Day(anchor):new DateOnly(2000,1,1);service.SavePayPeriodSettings(settings.Revision,new(chosen,day));DialogResult=true;}catch(ArgumentException ex){feedback.Text=ex.Message;}catch(Exception){feedback.Text="Pay period not saved. Reopen settings.";save.IsEnabled=false;}};
  Content=new ScrollViewer{Content=p};
 }
}
