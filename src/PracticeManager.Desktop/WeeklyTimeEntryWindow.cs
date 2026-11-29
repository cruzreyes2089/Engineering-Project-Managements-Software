using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;

// Session-only draft. No database writes until explicit submission.
internal sealed class WeeklyTimeEntryWindow:Window
{
 readonly LocalPractice service;
 readonly DateOnly monday;
 readonly ObservableCollection<DraftRow> rows=new();
 readonly DataGrid grid=WorkWindowFields.Grid();
 readonly TextBlock feedback=new(){TextWrapping=TextWrapping.Wrap};
 readonly ComboBox dates=new(){DisplayMemberPath="Label",MinWidth=140};
 readonly ComboBox kind=new(){ItemsSource=new[]{"Project","Office"},SelectedIndex=0,MinWidth=100};
 readonly ComboBox target=new(){MinWidth=220,IsTextSearchEnabled=true};
 readonly TextBox activity=new(){MaxLength=200};
 readonly TextBox hours=new(){MaxLength=12};
 readonly TextBox description=new(){MaxLength=1000,AcceptsReturn=true,Height=55,TextWrapping=TextWrapping.Wrap};
 readonly Button add=new(){Content="Add to draft"},remove=new(){Content="Remove selected"},submit=new(){Content="Submit all hours"};
 readonly StackPanel inputs=new();
 bool committed,uncertain;
 public WeeklyTimeEntryWindow(LocalPractice service,DateOnly monday)
 {
  this.service=service;this.monday=monday;
  Title="Enter weekly hours";Width=900;Height=690;MinWidth=620;MinHeight=480;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  var root=new DockPanel{Margin=new Thickness(16)};
  var top=new StackPanel();
  top.Children.Add(new TextBlock{Text=$"Enter hours — {monday:MMM d} to {monday.AddDays(6):MMM d, yyyy}",FontSize=22,FontWeight=FontWeights.SemiBold});
  top.Children.Add(new TextBlock{Text="Add actual project and office hours, then submit together. Draft rows exist only in this window until submission. Existing saved time is not replaced.",TextWrapping=TextWrapping.Wrap});
  void Field(string label,Control control){inputs.Children.Add(new TextBlock{Text=label});inputs.Children.Add(control);}
  Field("Work date",dates);Field("Type",kind);Field("Project or office category",target);Field("Project activity",activity);Field("Decimal hours",hours);Field("Description",description);
  var rowActions=new WrapPanel();rowActions.Children.Add(add);rowActions.Children.Add(remove);inputs.Children.Add(rowActions);
  top.Children.Add(inputs);
  top.Children.Add(feedback);
  DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
  var bottom=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
  bottom.Children.Add(submit);var close=new Button{Content="Close"};close.Click+=(_,_)=>Close();bottom.Children.Add(close);
  DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
  WorkWindowFields.Columns(grid,("Date","Date"),("Type","Kind"),("Project / category","Target"),("Activity","Activity"),("Hours","Hours"),("Description","Description"));
  grid.ItemsSource=rows;root.Children.Add(grid);
  Content=root;
  dates.ItemsSource=Enumerable.Range(0,7).Select(i=>monday.AddDays(i)).Where(d=>d<=DateOnly.FromDateTime(DateTime.Today)).Select(d=>new EntryDay(d)).ToArray();
  dates.SelectedIndex=0;
  dates.SelectionChanged+=(_,_)=>LoadTargets();
  kind.SelectionChanged+=(_,_)=>LoadTargets();
  add.Click+=(_,_)=>AddRow();remove.Click+=(_,_)=>{if(grid.SelectedItem is DraftRow selected){rows.Remove(selected);Update();}};
  submit.Click+=(_,_)=>Submit();
  Closing+=(_,e)=>{
   if(!committed&&rows.Count>0&&MessageBox.Show(this,uncertain?"Submission was not confirmed. Review saved records before entering these hours again. Close this window?":"Discard the unsubmitted draft rows?","Close weekly entry",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)e.Cancel=true;
  };
  if(!service.SupportsDirectWork)kind.SelectedIndex=1;
  LoadTargets();Update();
 }
 void LoadTargets()
 {
  target.ItemsSource=null;target.SelectedIndex=-1;activity.IsEnabled=kind.SelectedIndex==0;
  try
  {
   if(dates.SelectedItem is not EntryDay date)return;
   if(kind.SelectedIndex==0)
   {
    if(!service.SupportsDirectWork)throw new ArgumentException("Use the scheduled task entry tab for this workspace.");
    target.DisplayMemberPath="Label";target.ItemsSource=service.ReadOwnDirectWorkChoicesCandidate(date.Day);
   }
   else{target.DisplayMemberPath="";target.ItemsSource=LocalPractice.OverheadCategories;}
   if(target.Items.Count==1)target.SelectedIndex=0;
   feedback.Text=target.Items.Count==0?"No authorized choices for this date. Contact your manager if actual time cannot be allocated.":"";
  }
  catch(ArgumentException ex){feedback.Text=ex.Message;}
  catch(Exception){feedback.Text="Entry choices unavailable. Reopen this window before submitting.";}
 }
 void Update()
 {
  submit.IsEnabled=rows.Count>0;remove.IsEnabled=rows.Count>0;
  feedback.Text=$"Draft: {rows.Count} entries, {rows.Sum(x=>x.Minutes)/60m:0.00} hours. Existing submissions are separate.";
 }
 void AddRow()
 {
  try
  {
   if(rows.Count>=500)throw new ArgumentException("Submit no more than 500 entries at once.");
   if(dates.SelectedItem is not EntryDay date)throw new ArgumentException("Select an actual work date.");
   var minutes=WorkWindowFields.DecimalMinutes(hours.Text);
   var note=description.Text.Trim();if(string.IsNullOrWhiteSpace(note))throw new ArgumentException("Enter a description.");
   if(rows.Where(x=>x.Date==date.Day).Sum(x=>x.Minutes)+minutes>1440)throw new ArgumentException("Draft exceeds 24 hours for this date.");
   if(kind.SelectedIndex==0)
   {
    if(target.SelectedItem is not DirectWorkChoice choice||string.IsNullOrWhiteSpace(activity.Text))throw new ArgumentException("Select a project and enter an activity.");
    rows.Add(new(Guid.NewGuid(),date.Day,"Project",choice.Label,activity.Text.Trim(),minutes,note,choice.AccessId,null));
   }
   else
   {
    if(target.SelectedItem is not string category)throw new ArgumentException("Select an office category.");
    rows.Add(new(Guid.NewGuid(),date.Day,"Office",category,"",minutes,note,null,category));
   }
   hours.Clear();description.Clear();Update();
  }
  catch(ArgumentException ex){feedback.Text=ex.Message;}
 }
 void Submit()
 {
  if(rows.Count==0)return;
  if(!uncertain&&MessageBox.Show(this,"Submit all draft hours for review? All rows must pass validation before any are saved.","Submit weekly hours",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
  try
  {
   var project=rows.Where(x=>x.AccessId.HasValue).Select(x=>new DirectTimeInput(x.Key,x.AccessId!.Value,x.Activity,x.Date,x.Minutes,x.Description)).ToArray();
   var office=rows.Where(x=>!x.AccessId.HasValue).Select(x=>new OverheadTimeInput(x.Key,x.Date,x.Minutes,x.Category!,x.Description)).ToArray();
   service.SubmitMyWeeklyTime(new(monday,project,office));committed=true;DialogResult=true;
  }
  catch(ArgumentException ex){feedback.Text=ex.Message+(uncertain?" Prior submission not confirmed; review history before entering new rows.":" No new rows committed.");}
  catch(UnauthorizedAccessException){feedback.Text="Access denied. Contact your administrator.";inputs.IsEnabled=submit.IsEnabled=false;}
  catch(Exception){uncertain=true;inputs.IsEnabled=false;submit.Content="Retry same submission";feedback.Text="Submission not confirmed. Retry the exact same rows or close and review history before entering them again.";}
 }
 sealed record EntryDay(DateOnly Day){public string Label=>Day.ToString("ddd, MMM d");}
 sealed record DraftRow(Guid Key,DateOnly Date,string Kind,string Target,string Activity,int Minutes,string Description,long? AccessId,string? Category){public decimal Hours=>Minutes/60m;}
}
