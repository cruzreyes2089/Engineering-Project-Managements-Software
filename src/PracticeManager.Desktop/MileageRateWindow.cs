using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;
internal sealed class MileageRateWindow:Window
{
 readonly LocalPractice service;readonly DataGrid grid=WorkWindowFields.Grid();
 readonly DatePicker date=new(){SelectedDate=DateTime.Today};
 readonly TextBox rate=new(){MaxLength=12};
 readonly TextBlock feedback=new(){TextWrapping=TextWrapping.Wrap};
 readonly Button save=new(){Content="Add rate"};
 int revision;
 public MileageRateWindow(LocalPractice service)
 {
  this.service=service;Title="Mileage reimbursement rates";Width=660;Height=490;MinHeight=390;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  var root=new DockPanel{Margin=new Thickness(16)};var top=new StackPanel();
  top.Children.Add(new TextBlock{Text="Mileage reimbursement",FontSize=22,FontWeight=FontWeights.SemiBold});
  top.Children.Add(new TextBlock{Text="Set the reviewed company reimbursement rate. No default rate is assumed. Client billing is separate; existing mileage records retain their rate.",TextWrapping=TextWrapping.Wrap});
  RequiredFields.Add(top,"Effective date",date);
  RequiredFields.Add(top,"USD per business mile",rate,true,()=>decimal.TryParse(rate.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value)&&value>0);top.Children.Add(save);top.Children.Add(feedback);
  DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
  WorkWindowFields.Columns(grid,("Effective date","EffectiveOn"),("USD / mile","DollarsPerMile"),("Revision","Revision"));root.Children.Add(grid);Content=root;
  save.Click+=(_,_)=>Save();Load();
 }
 void Load()
 {
  grid.ItemsSource=null;save.IsEnabled=false;
  try{var rows=service.ReadMileageRateHistory();grid.ItemsSource=rows;revision=rows.Count;
   if(rows.Count>0){var next=rows[^1].EffectiveOn.AddDays(1).ToDateTime(TimeOnly.MinValue);var earliest=next>DateTime.Today?next:DateTime.Today.AddDays(1);date.DisplayDateStart=earliest;date.SelectedDate=earliest;}
   save.IsEnabled=true;
  }
  catch(Exception){feedback.Text="Rate history unavailable. Close and reopen.";}
 }
 void Save()
 {
  try
  {
   if(!RequiredFields.CheckRegistered(feedback,(DependencyObject)rate.Parent))return;
   if(!decimal.TryParse(rate.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value))throw new ArgumentException("Enter USD per mile.");
   if(MessageBox.Show(this,"Confirm this company reimbursement rate and effective date? Previous rates will be retained.","Confirm mileage rate",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
   service.AddMileageRate(revision,WorkWindowFields.Day(date),value);rate.Clear();Load();feedback.Text="Rate recorded.";
  }
  catch(ArgumentException ex){feedback.Text=ex.Message;}
  catch(Exception){save.IsEnabled=false;feedback.Text="Save not confirmed. Reopen and check history before retrying.";}
 }
}
