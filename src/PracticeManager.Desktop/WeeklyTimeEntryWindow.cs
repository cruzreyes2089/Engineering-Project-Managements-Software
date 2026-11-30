using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;

// Persistent drafts are available only on the verified disposable candidate.
// Existing installed workspaces retain session-only batch entry.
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
 readonly Button saveDraft=new(){Content="Save draft"};
 readonly bool persistent;
 int revision;bool committed,uncertain,dirty;
 public WeeklyTimeEntryWindow(LocalPractice service,DateOnly monday)
 {
  this.service=service;this.monday=monday;persistent=service.SupportsPersistentWeeklyDrafts;
  Title="Enter weekly hours";Width=900;Height=690;MinWidth=620;MinHeight=480;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  var root=new DockPanel{Margin=new Thickness(16)};
  var top=new StackPanel();
  top.Children.Add(new TextBlock{Text=$"Enter hours — {monday:MMM d} to {monday.AddDays(6):MMM d, yyyy}",FontSize=22,FontWeight=FontWeights.SemiBold});
  top.Children.Add(new TextBlock{Text=persistent?"Add project and office hours, save your draft, or submit together. Submitted hours are not replaced.":"Add actual project and office hours, then submit together. Draft rows exist only in this window until submission. Existing saved time is not replaced.",TextWrapping=TextWrapping.Wrap});
  void Field(string label,Control control)=>RequiredFields.Add(inputs,label,control);
  Field("Work date",dates);Field("Type",kind);Field("Project or office category",target);var activityHeading=RequiredFields.Add(inputs,"Project activity",activity,true,()=>kind.SelectedIndex!=0||!string.IsNullOrWhiteSpace(activity.Text));Field("Decimal hours",hours);Field("Description",description);RequiredFields.Register(hours,()=>decimal.TryParse(hours.Text,System.Globalization.NumberStyles.AllowDecimalPoint,System.Globalization.CultureInfo.InvariantCulture,out var v)&&v>0&&v<=24,"Enter positive decimal hours, at most 24.");void UpdateActivityLabel(){activityHeading.Inlines.Clear();activityHeading.Inlines.Add(new System.Windows.Documents.Run("Project activity"));if(kind.SelectedIndex==0)activityHeading.Inlines.Add(new System.Windows.Documents.Run(" *"){Foreground=System.Windows.Media.Brushes.Firebrick,FontWeight=FontWeights.Bold});}kind.SelectionChanged+=(_,_)=>UpdateActivityLabel();UpdateActivityLabel();
  var rowActions=new WrapPanel();rowActions.Children.Add(add);rowActions.Children.Add(remove);inputs.Children.Add(rowActions);
  top.Children.Add(new ScrollViewer{Content=inputs,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=300});
  top.Children.Add(feedback);
  DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
  var bottom=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
  if(persistent)bottom.Children.Add(saveDraft);bottom.Children.Add(submit);var close=new Button{Content="Close"};close.Click+=(_,_)=>Close();bottom.Children.Add(close);
  DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
  WorkWindowFields.Columns(grid,("Date","Date"),("Type","Kind"),("Project / category","Target"),("Activity","Activity"),("Hours","Hours"),("Description","Description"));
  grid.ItemsSource=rows;root.Children.Add(grid);
  Content=root;
  dates.ItemsSource=Enumerable.Range(0,7).Select(i=>monday.AddDays(i)).Where(d=>d<=DateOnly.FromDateTime(DateTime.Today)).Select(d=>new EntryDay(d)).ToArray();
  dates.SelectedIndex=0;
  dates.SelectionChanged+=(_,_)=>LoadTargets();
  kind.SelectionChanged+=(_,_)=>LoadTargets();
  add.Click+=(_,_)=>AddRow();remove.Click+=(_,_)=>{if(grid.SelectedItem is DraftRow selected){rows.Remove(selected);dirty=true;Update();}};
  submit.Click+=(_,_)=>Submit();saveDraft.Click+=(_,_)=>SaveDraft();
  Closing+=(_,e)=>{
   if(!committed&&(uncertain||(persistent?dirty:rows.Count>0))&&MessageBox.Show(this,uncertain?"Operation was not confirmed. Reopen and check saved draft and submitted records before retrying. Close this window?":persistent?"Discard unsaved changes? Previously saved draft rows remain available.":"Discard the unsubmitted draft rows?","Close weekly entry",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)e.Cancel=true;
  };
  if(!service.SupportsDirectWork)kind.SelectedIndex=1;
  LoadTargets();if(persistent)LoadDraft();else Update();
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
  submit.IsEnabled=rows.Count>0&&!uncertain;remove.IsEnabled=rows.Count>0&&!uncertain;saveDraft.IsEnabled=persistent&&dirty&&!uncertain;
  feedback.Text=$"Draft: {rows.Count} entries, {rows.Sum(x=>x.Minutes)/60m:0.00} hours. "+(persistent?(dirty?"Unsaved changes.":"Saved state."):"Existing submissions are separate.");
 }
 void AddRow()
 {
  try
  {
   if(!RequiredFields.CheckRegistered(feedback,inputs))return;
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
   hours.Clear();description.Clear();dirty=true;Update();
  }
  catch(ArgumentException ex){feedback.Text=ex.Message;}
 }
 WeeklyTimeBatch Batch()=>new(monday,rows.Where(x=>x.AccessId.HasValue).Select(x=>new DirectTimeInput(x.Key,x.AccessId!.Value,x.Activity,x.Date,x.Minutes,x.Description)).ToArray(),rows.Where(x=>!x.AccessId.HasValue).Select(x=>new OverheadTimeInput(x.Key,x.Date,x.Minutes,x.Category!,x.Description)).ToArray());
 void LoadDraft()
 {
  try
  {
   var saved=service.ReadMyWeeklyDraftCandidate(monday);revision=saved.Revision;
   foreach(var x in saved.Batch.Project)
   {
    var label="Project access #"+x.AccessId;
    if(x.Date<=DateOnly.FromDateTime(DateTime.Today))
    {
     var choice=service.ReadOwnDirectWorkChoicesCandidate(x.Date).SingleOrDefault(v=>v.AccessId==x.AccessId);
     label=choice?.Label??"Project access unavailable #"+x.AccessId;
    }
    rows.Add(new(x.OperationKey,x.Date,"Project",label,x.Activity,x.Minutes,x.Description,x.AccessId,null));
   }
   foreach(var x in saved.Batch.Office)rows.Add(new(x.OperationKey,x.Date,"Office",x.Category,"",x.Minutes,x.Description,null,x.Category));
   dirty=false;Update();
  }
  catch(Exception){Freeze("Saved draft unavailable. Close and reopen before editing or submitting.");}
 }
 void Freeze(string message)
 {
  uncertain=true;inputs.IsEnabled=submit.IsEnabled=saveDraft.IsEnabled=false;feedback.Text=message;
 }
 void SaveDraft()
 {
  if(!persistent||!dirty||uncertain)return;
  try{revision=service.SaveMyWeeklyDraftCandidate(revision,Batch());dirty=false;Update();}
  catch(ArgumentException ex){feedback.Text=ex.Message;}
  catch(Exception){Freeze("Draft save not confirmed. Close and reopen to reconcile saved state.");}
 }
 void Submit()
 {
  if(rows.Count==0)return;
  if(!uncertain&&MessageBox.Show(this,"Submit all draft hours for review? All rows must pass validation before any are posted.","Submit weekly hours",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
  try
  {
   if(persistent)
   {
    if(dirty){revision=service.SaveMyWeeklyDraftCandidate(revision,Batch());dirty=false;Update();}
    service.SubmitMyWeeklyDraftCandidate(monday,revision);
   }
   else service.SubmitMyWeeklyTime(Batch());
   committed=true;DialogResult=true;
  }
  catch(ArgumentException ex){feedback.Text=ex.Message+(persistent?" Saved draft is retained if submission fails.":uncertain?" Prior submission not confirmed; review history before entering new rows.":" No new rows committed.");}
  catch(UnauthorizedAccessException){Freeze("Access denied. Contact your administrator.");}
  catch(Exception)
  {
   if(persistent)Freeze("Submission not confirmed. Close and reopen to reconcile saved draft and submitted records.");
   else{uncertain=true;inputs.IsEnabled=false;submit.Content="Retry same submission";feedback.Text="Submission not confirmed. Retry the exact same rows or close and review history before entering them again.";}
  }
 }
 sealed record EntryDay(DateOnly Day){public string Label=>Day.ToString("ddd, MMM d");}
 sealed record DraftRow(Guid Key,DateOnly Date,string Kind,string Target,string Activity,int Minutes,string Description,long? AccessId,string? Category){public decimal Hours=>Minutes/60m;}
}
