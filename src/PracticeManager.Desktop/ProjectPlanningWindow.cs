using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;
internal sealed class ProjectPlanningWindow:Window
{
 public ProjectPlanningWindow(LocalPractice service,long project)
 {
  Title="Project phases and tasks";Width=1000;Height=670;MinHeight=480;MinWidth=560;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  Content=new ProjectPlanningPage(service,project,this);
 }
}
internal sealed class ProjectPlanningPage:UserControl
{
 readonly Window owner;
 readonly LocalPractice service;readonly long project;
 readonly DataGrid phases=new(){IsReadOnly=true,AutoGenerateColumns=false,CanUserAddRows=false,SelectionMode=DataGridSelectionMode.Single};
 readonly DataGrid tasks=new(){IsReadOnly=true,AutoGenerateColumns=false,CanUserAddRows=false,SelectionMode=DataGridSelectionMode.Single};
 readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
 readonly Dictionary<string,Button> actions=new();string? planningState;
 public ProjectPlanningPage(LocalPractice service,long project,Window owner)
 {
  this.service=service;this.project=project;this.owner=owner;
  var root=new Grid{Margin=new Thickness(12),MinHeight=390,Height=390};root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto,MaxHeight=152});root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});var head=new StackPanel();head.Children.Add(new TextBlock{Text="Project planning (optional)",FontSize=20,FontWeight=FontWeights.SemiBold});head.Children.Add(new TextBlock{Text="Plan phases and tasks here. Project start and access remain separate; cancelled and discontinued work stays in history.",TextWrapping=TextWrapping.Wrap});head.Children.Add(status);
  var buttons=new WrapPanel();var secondary=new WrapPanel();void Add(string label,Action a){var b=new Button{Content=label,Margin=new Thickness(2)};b.Click+=(_,_)=>Run(a);(label is "New phase" or "Edit phase" or "New task" or "Edit planned task" or "Refresh"?buttons:secondary).Children.Add(b);actions.Add(label,b);}
  if(service.SupportsDirectWork)Add("Project time access",()=>OpenTimeAccess(service,project,owner));Add("New phase",()=>EditPhase(null));Add("Edit phase",()=>EditPhase(phases.SelectedItem as ProjectPhase??throw new ArgumentException("Select phase.")));Add("New task",()=>EditTask(null));Add("Edit planned task",()=>EditTask(tasks.SelectedItem as ProjectTask??throw new ArgumentException("Select task.")));Add("Cancel planned task",CancelTask);Add("Cancellation evidence",ViewCancellation);Add("Discontinue started task",DiscontinueTask);Add("Discontinuation evidence",ViewDiscontinuation);if(service.SupportsProposalIntake){Add("Reopen completed task",ReopenTask);Add("Reopen history",ViewReopenHistory);}Add("Refresh",Refresh);head.Children.Add(buttons);head.Children.Add(new Expander{Header="Project access, task lifecycle and history",Content=secondary,IsExpanded=false});var headerScroll=new ScrollViewer{Content=head,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};Grid.SetRow(headerScroll,0);root.Children.Add(headerScroll);
  void Col(DataGrid g,string title,string prop)=>g.Columns.Add(new DataGridTextColumn{Header=title,Binding=new Binding(prop),Width=DataGridLength.Auto});
  foreach(var (label,prop) in new[]{("Phase","Name"),("Start","Start"),("End","End")})Col(phases,label,prop);
  foreach(var (label,prop) in new[]{("Task","Title"),("Phase","Phase"),("Employee","Employee"),("Start","Start"),("End","End"),("Estimated hours","EstimatedHours"),("Scope status","ScopeState"),("Conflict screening","ConflictStatus"),("State","State"),("Stopped on","StoppedOn")})Col(tasks,label,prop);
  var split=new Grid();split.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star),MinHeight=88});split.RowDefinitions.Add(new RowDefinition{Height=new GridLength(8)});split.RowDefinitions.Add(new RowDefinition{Height=new GridLength(2,GridUnitType.Star),MinHeight=110});var phaseGroup=new GroupBox{Header="Phases",Content=phases};var taskGroup=new GroupBox{Header="Tasks",Content=tasks};var splitter=new GridSplitter{Height=8,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Center,ResizeDirection=GridResizeDirection.Rows,ResizeBehavior=GridResizeBehavior.PreviousAndNext};Grid.SetRow(phaseGroup,0);Grid.SetRow(splitter,1);Grid.SetRow(taskGroup,2);split.Children.Add(phaseGroup);split.Children.Add(splitter);split.Children.Add(taskGroup);Grid.SetRow(split,1);root.Children.Add(split);var viewport=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};viewport.SizeChanged+=(_,e)=>root.Height=Math.Max(390,e.NewSize.Height-24);Content=viewport;phases.SelectionChanged+=(_,_)=>UpdateActions();tasks.SelectionChanged+=(_,_)=>UpdateActions();Run(Refresh);
 }
 internal static void OpenTimeAccess(LocalPractice service,long project,Window owner)
 {
  var w=new Window{Owner=owner,Title="Project time access",Width=850,Height=530,WindowStartupLocation=WindowStartupLocation.CenterOwner};
  var root=new DockPanel{Margin=new Thickness(16)};var head=new StackPanel();
  head.Children.Add(new TextBlock{Text="Employees authorized to record project time and expenses",FontSize=22,FontWeight=FontWeights.SemiBold});
  head.Children.Add(new TextBlock{Text="Grant project access without assigning tasks. Revoking access retains all previously recorded time and expenses.",TextWrapping=TextWrapping.Wrap});
  var message=new TextBlock{TextWrapping=TextWrapping.Wrap};head.Children.Add(message);var actions=new WrapPanel();head.Children.Add(actions);
  var grid=WorkWindowFields.Grid();WorkWindowFields.Columns(grid,("Employee","Employee"),("Scope","Scope"),("From","From"),("Through","Through"),("Status","Status"),("Reason","Reason"),("Revocation reason","RevocationReason"));
  void Reload(){grid.ItemsSource=null;grid.ItemsSource=service.ReadProjectTimeAccess(project);}
  void Safe(Action action){try{action();}catch(ArgumentException ex){message.Text=ex.Message;}catch(UnauthorizedAccessException){grid.ItemsSource=null;message.Text="Access denied.";}catch(Exception){message.Text="Operation not confirmed. Refresh before retrying.";}}
  WorkWindowFields.Button(actions,"Grant access",()=>Safe(()=>{
   var dialog=new Window{Owner=w,Title="Grant project time access",Width=480,Height=460,WindowStartupLocation=WindowStartupLocation.CenterOwner};
   var p=new StackPanel{Margin=new Thickness(16)};var staff=new ComboBox{ItemsSource=service.ReadEligibleDirectWorkEmployees(project),DisplayMemberPath="Name"};if(staff.Items.Count==1)staff.SelectedIndex=0;
   var scope=new ComboBox{ItemsSource=service.ReadTaskScopeOptions(project).Where(x=>x.State is "Base scope" or "Authorized").ToArray(),DisplayMemberPath="Label",SelectedIndex=0};
   var from=new DatePicker{SelectedDate=DateTime.Today};var through=new DatePicker();var note=new TextBox{MaxLength=1000,Text="Project work access"};
   void Field(string label,Control control)=>RequiredFields.Add(p,label,control,!label.Contains("(optional)",StringComparison.Ordinal));
   Field("Employee",staff);Field("Scope",scope);Field("Access begins",from);Field("Access ends (optional)",through);Field("Reason",note);
   var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};p.Children.Add(feedback);var save=new Button{Content="Grant access"};p.Children.Add(save);
   save.Click+=(_,_)=>{try{if(!RequiredFields.CheckRegistered(feedback,p))return;if(staff.SelectedItem is not EmployeeRecord employee||scope.SelectedItem is not TaskScopeOption option)throw new ArgumentException("Select an eligible employee and authorized scope.");service.GrantDirectWorkCandidate(project,employee.Id,option.Id,Day(from),through.SelectedDate.HasValue?Day(through):null,note.Text);dialog.DialogResult=true;}catch(ArgumentException ex){feedback.Text=ex.Message;}catch(Exception){feedback.Text="Grant not confirmed. Close and refresh.";save.IsEnabled=false;}};
   dialog.Content=new ScrollViewer{Content=p};if(dialog.ShowDialog()==true)Reload();
  }));
  WorkWindowFields.Button(actions,"Revoke selected",()=>Safe(()=>{if(grid.SelectedItem is not ProjectTimeAccess row||row.Status=="Revoked")throw new ArgumentException("Select an unrecalled access grant.");var reason=WorkWindowFields.Note(w,"Revoke project time access");if(reason==null)return;service.RevokeDirectWorkCandidate(row.Id,reason);Reload();}));
  WorkWindowFields.Button(actions,"Refresh",()=>Safe(Reload));DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);root.Children.Add(grid);w.Content=root;Reload();w.ShowDialog();
 }
 void ClearPlanning(){planningState=null;phases.ItemsSource=null;tasks.ItemsSource=null;UpdateActions();}
 void UpdateActions()
 {
  var editable=planningState is "Pending" or "Active";var selected=tasks.SelectedItem as ProjectTask;
  if(actions.TryGetValue("Project time access",out var access))access.IsEnabled=planningState!=null;
  if(actions.TryGetValue("Reopen completed task",out var reopen))reopen.IsEnabled=planningState=="Active"&&selected?.State=="Completed";
  if(actions.TryGetValue("Reopen history",out var history))history.IsEnabled=selected!=null;
  actions["New phase"].IsEnabled=editable;
  actions["Edit phase"].IsEnabled=editable&&phases.SelectedItem is ProjectPhase;
  actions["New task"].IsEnabled=editable&&phases.Items.Count>0;
  actions["Edit planned task"].IsEnabled=editable&&selected?.State=="Planned";
  actions["Cancel planned task"].IsEnabled=editable&&selected?.State=="Planned";
  actions["Discontinue started task"].IsEnabled=planningState=="Active"&&selected?.State=="InProgress";
  actions["Cancellation evidence"].IsEnabled=planningState!=null&&selected?.State=="Cancelled";
  actions["Discontinuation evidence"].IsEnabled=planningState!=null&&selected?.State=="Discontinued";
 }
 void Run(Action a){try{a();}catch(UnauthorizedAccessException){ClearPlanning();status.Text="Access denied.";}catch(ArgumentException e){ClearPlanning();status.Text=e.Message+" Refresh to continue.";}catch(Exception){ClearPlanning();status.Text="Operation failed. Refresh before retrying.";}}
 void Refresh()
 {
  ClearPlanning();var snapshot=service.ReadProjectPlanningSnapshot(project);
  phases.ItemsSource=snapshot.Phases;tasks.ItemsSource=snapshot.Tasks;planningState=snapshot.State;UpdateActions();
  status.Text=planningState=="OperationalClosed"?"Project closed. Planning is read-only; history remains available.":"Select a phase or task to see available actions.";
 }
 TextBox Field(StackPanel p,string label,string value){var b=new TextBox{Text=value,MaxLength=200};RequiredFields.Add(p,label,b);return b;}
 DatePicker DateField(StackPanel p,string label,DateOnly day){var d=new DatePicker{SelectedDate=day.ToDateTime(TimeOnly.MinValue)};RequiredFields.Add(p,label,d);return d;}
 static DateOnly Day(DatePicker d)=>d.SelectedDate.HasValue?DateOnly.FromDateTime(d.SelectedDate.Value):throw new ArgumentException("Select a date.");
 void Editor(string title,StackPanel panel,Action save)
 {
  var w=new Window{Owner=owner,Title=title,Width=500,Height=500,WindowStartupLocation=WindowStartupLocation.CenterOwner};var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=System.Windows.Media.Brushes.DarkRed};panel.Children.Add(feedback);var b=new Button{Content="Save"};panel.Children.Add(b);w.Content=new ScrollViewer{Content=panel};b.Click+=(_,_)=>{feedback.Text="";try{if(!RequiredFields.CheckRegistered(feedback,panel))return;save();w.DialogResult=true;}catch(UnauthorizedAccessException){w.DialogResult=false;ClearPlanning();status.Text="Access denied.";}catch(ArgumentException e){feedback.Text=e.Message;}catch(Exception){feedback.Text="Save failed. Refresh before retrying.";}};if(w.ShowDialog()==true)Refresh();
 }
 void ReopenTask()
 {
  var task=tasks.SelectedItem as ProjectTask??throw new ArgumentException("Select a completed task.");
  var reason=WorkWindowFields.Note(owner,"Reopen completed task — reason");if(reason==null)return;
  if(MessageBox.Show(owner,"Reopen this task? Existing time, approvals, estimates and original dates remain unchanged.","Reopen task",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
  service.ReopenCompletedTask(project,task.Id,task.Revision,reason,true);Refresh();
 }
 void ViewReopenHistory()
 {
  var task=tasks.SelectedItem as ProjectTask??throw new ArgumentException("Select task.");
  var rows=service.ReadTaskReopenHistory(project,task.Id);
  MessageBox.Show(owner,rows.Count==0?"No reopening recorded.":string.Join("\n\n",rows.Select(x=>$"Completed revision {x.CompletedRevision} | Actor {x.ActorId} | {LocalTimestampConverter.Display(x.RecordedUtc)}\n{x.Reason}")),"Task reopening history");
 }
 void CancelTask()
 {
  var x=tasks.SelectedItem as ProjectTask??throw new ArgumentException("Select task.");
  if(x.State!="Planned")throw new ArgumentException("Select an unstarted planned task.");
  var p=new StackPanel{Margin=new Thickness(18)};p.Children.Add(new TextBlock{Text=$"Cancel {x.Title}? Original assignment and estimate will remain in history. This cannot be undone.",TextWrapping=TextWrapping.Wrap});
  var reason=Field(p,"Cancellation reason","");reason.MaxLength=1000;
  var confirm=new CheckBox{Content="I explicitly authorize cancellation of this task."};p.Children.Add(confirm);
  Editor("Cancel planned task",p,()=>service.CancelPlannedTask(project,x.Id,x.Revision,reason.Text,confirm.IsChecked==true));
 }
 void ViewCancellation()
 {
  var x=tasks.SelectedItem as ProjectTask??throw new ArgumentException("Select task.");
  var evidence=service.ReadTaskCancellation(project,x.Id)??throw new ArgumentException("No cancellation recorded.");
  MessageBox.Show(owner,$"Task: {x.Title}\nPlan revision: {evidence.PlanRevision}\nRecorded by ID: {evidence.ActorId}\nRecorded (local): {LocalTimestampConverter.Display(evidence.RecordedUtc)}\nReason: {evidence.Reason}","Cancellation evidence");
 }
 void DiscontinueTask()
 {
  var x=tasks.SelectedItem as ProjectTask??throw new ArgumentException("Select task.");
  if(x.State!="InProgress")throw new ArgumentException("Select a started task.");
  var p=new StackPanel{Margin=new Thickness(18)};p.Children.Add(new TextBlock{Text=$"Discontinue {x.Title}? Stop future work now. Actual work and financial history remain. This cannot be undone; create a separate assignment for remaining work.",TextWrapping=TextWrapping.Wrap});
  var reason=Field(p,"Discontinuation reason","");reason.MaxLength=1000;
  var confirm=new CheckBox{Content="I explicitly authorize stopping this assignment."};p.Children.Add(confirm);
  Editor("Discontinue started task",p,()=>service.DiscontinueStartedTask(project,x.Id,x.Revision,reason.Text,confirm.IsChecked==true));
 }
 void ViewDiscontinuation()
 {
  var x=tasks.SelectedItem as ProjectTask??throw new ArgumentException("Select task.");
  var evidence=service.ReadTaskDiscontinuation(project,x.Id)??throw new ArgumentException("No discontinuation recorded.");
  MessageBox.Show(owner,$"Task: {x.Title}\nRevision: {evidence.TaskRevision}\nStop date: {evidence.StoppedOn:yyyy-MM-dd}\nRecorded by ID: {evidence.ActorId}\nRecorded (local): {LocalTimestampConverter.Display(evidence.RecordedUtc)}\nReason: {evidence.Reason}","Discontinuation evidence");
 }
 ComboBox SuggestedName(StackPanel p,string label,string value,IReadOnlyList<string> suggestions)
 {
  var box=new ComboBox{IsEditable=true,IsTextSearchEnabled=false,ItemsSource=suggestions,Text=value};RequiredFields.Add(p,label+" — select or type your own",box);return box;
 }
 void EditPhase(ProjectPhase? x)
 {
  var p=new StackPanel{Margin=new Thickness(18)};var name=SuggestedName(p,"Phase",x?.Name??"",service.ReadConfiguredPlanningSuggestions().Phases);var today=DateOnly.FromDateTime(DateTime.Today);var s=DateField(p,"Start",x?.Start??today);var e=DateField(p,"End",x?.End??today);Editor("Phase",p,()=>{if(x==null)service.CreateProjectPhase(project,name.Text,Day(s),Day(e));else service.EditProjectPhase(project,x.Id,x.Revision,name.Text,Day(s),Day(e));});
 }
 void EditTask(ProjectTask? x)
 {
  if(x!=null&&x.State!="Planned")throw new ArgumentException("Select an unstarted planned task.");
  var p=new StackPanel{Margin=new Thickness(18)};var phase=new ComboBox{ItemsSource=service.ReadProjectPhases(project),DisplayMemberPath="Name",SelectedValuePath="Id",IsEnabled=x==null};phase.SelectedValue=x?.PhaseId??(phases.SelectedItem as ProjectPhase)?.Id;if(x==null&&phase.SelectedItem==null&&phase.Items.Count==1)phase.SelectedIndex=0;RequiredFields.Add(p,"Phase",phase);
  var staff=new ComboBox{ItemsSource=service.ReadEmployees().Where(e=>e.Active).ToArray(),DisplayMemberPath="Name",SelectedValuePath="Id"};if(x!=null)staff.SelectedValue=x.EmployeeId;else if(staff.Items.Count==1)staff.SelectedIndex=0;RequiredFields.Add(p,"Assigned employee",staff);
  var options=service.ReadTaskScopeOptions(project);var scope=new ComboBox{ItemsSource=options,DisplayMemberPath="Label",IsEnabled=x==null};scope.SelectedItem=options.FirstOrDefault(o=>o.Id==x?.ScopeChangeId);RequiredFields.Add(p,"Authorized base scope or additional scope request",scope);
  var name=SuggestedName(p,"Task",x?.Title??"",service.ReadConfiguredPlanningSuggestions().Activities);var today=DateOnly.FromDateTime(DateTime.Today);var s=DateField(p,"Start",x?.Start??today);var e=DateField(p,"End",x?.End??today);var estimate=Field(p,"Estimated hours (decimal)",x==null?"1":(x.EstimateMinutes/60m).ToString("0.######",CultureInfo.InvariantCulture));
  var range=new TextBlock{TextWrapping=TextWrapping.Wrap};p.Children.Add(range);
  void ShowPhaseRange(bool reset)
  {
   if(phase.SelectedItem is not ProjectPhase h){range.Text="Select a phase.";return;}
   range.Text=$"Task dates must fall within {h.Start:yyyy-MM-dd} through {h.End:yyyy-MM-dd}.";
   if(reset){var day=today<h.Start?h.Start:today>h.End?h.End:today;s.SelectedDate=day.ToDateTime(TimeOnly.MinValue);e.SelectedDate=day.ToDateTime(TimeOnly.MinValue);}
  }
  phase.SelectionChanged+=(_,_)=>ShowPhaseRange(x==null);ShowPhaseRange(x==null);
  RequiredFields.Register(estimate,()=>decimal.TryParse(estimate.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var v)&&v>=1m/60m&&v<=int.MaxValue/60m,"Enter a positive estimate of at least one minute.");
  Editor("Task plan",p,()=>{if(phase.SelectedItem is not ProjectPhase h||staff.SelectedItem is not EmployeeRecord emp)throw new ArgumentException("Phase and active employee required.");if(!decimal.TryParse(estimate.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var hours)||hours<=0||hours>int.MaxValue/60m)throw new ArgumentException("Enter a positive estimate in decimal hours.");var minutes=(int)decimal.Round(hours*60m,0,MidpointRounding.AwayFromZero);if(minutes<=0)throw new ArgumentException("Estimate must be at least one minute.");if(Day(s)<h.Start||Day(e)>h.End||Day(e)<Day(s))throw new ArgumentException("Task dates must fall within the selected phase, with end on or after start.");if(scope.SelectedItem is not TaskScopeOption option)throw new ArgumentException("Select scope.");var input=new ProjectTaskPlan(h.Id,emp.Id,name.Text,Day(s),Day(e),minutes,option.Id);if(x==null)service.CreateProjectTask(project,input);else service.EditProjectTask(project,x.Id,x.Revision,input);});
 }
}
internal sealed class WorkScheduleWindow:Window
{
 public WorkScheduleWindow(LocalPractice service,bool own)
 {
  Title=own?"My work":"Staff schedule";Width=1050;Height=590;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  Content=new WorkSchedulePage(service,own,this);
 }
}
internal sealed class WorkSchedulePage:UserControl
{
 readonly Window owner;
 readonly LocalPractice service;readonly bool own;
 readonly DataGrid grid=new(){IsReadOnly=true,AutoGenerateColumns=false,CanUserAddRows=false,SelectionMode=DataGridSelectionMode.Single};
 readonly DatePicker start=new(){SelectedDate=DateTime.Today.AddDays(-30)},end=new(){SelectedDate=DateTime.Today.AddDays(60)};
 readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
 readonly Button taskAction=new(){Content="Start task",IsEnabled=false};
 public WorkSchedulePage(LocalPractice service,bool own,Window owner)
 {
  this.service=service;this.own=own;this.owner=owner;
  var root=new DockPanel{Margin=new Thickness(16)};var head=new StackPanel();head.Children.Add(new TextBlock{Text=own?"My work":"Staff schedule",FontSize=24,FontWeight=FontWeights.SemiBold});head.Children.Add(new TextBlock{Text=own?"Select a task to start or complete it. Contact your reviewer if work is on hold.":"Task estimates are total hours, not daily allocations. Cancelled and stopped tasks remain in history.",TextWrapping=TextWrapping.Wrap});var bar=new WrapPanel();bar.Children.Add(new TextBlock{Text="From"});bar.Children.Add(start);bar.Children.Add(new TextBlock{Text="Through"});bar.Children.Add(end);void Add(string label,Action action){var b=new Button{Content=label,Margin=new Thickness(2)};b.Click+=(_,_)=>Run(action);bar.Children.Add(b);}Add("Refresh",Refresh);if(own){taskAction.Click+=(_,_)=>Run(AdvanceSelected);bar.Children.Add(taskAction);}else Add("Workload scenario",()=>{if(start.SelectedDate is not DateTime a||end.SelectedDate is not DateTime b)throw new ArgumentException("Select both dates.");new StaffWorkloadWindow(service,DateOnly.FromDateTime(a),DateOnly.FromDateTime(b)){Owner=owner}.ShowDialog();});head.Children.Add(bar);head.Children.Add(status);DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
  foreach(var (label,prop) in new[]{("Project","ProjectNumber"),("Project state","ProjectState"),("Phase","Phase"),("Task","Title"),("Employee","Employee"),("Start","Start"),("End","End"),("Estimate hours","EstimatedHours"),("Scope status","ScopeState"),("Conflict screening","ConflictStatus"),("State","State"),("Stopped on","StoppedOn")})grid.Columns.Add(new DataGridTextColumn{Header=label,Binding=new Binding(prop),Width=DataGridLength.Auto});
  root.Children.Add(grid);Content=root;grid.SelectionChanged+=(_,_)=>UpdateAction();start.SelectedDateChanged+=(_,_)=>ClearForFilter();end.SelectedDateChanged+=(_,_)=>ClearForFilter();Run(Refresh);
 }
 void UpdateAction(){var x=grid.SelectedItem as ProjectTask;taskAction.Content=x?.State=="InProgress"?"Mark as complete":"Start task";taskAction.IsEnabled=own&&(x?.CanStart==true||x?.CanComplete==true);}
 void ClearForFilter(){grid.ItemsSource=null;UpdateAction();status.Text="Refresh to view the selected dates.";}
 void Run(Action action){try{action();}catch(UnauthorizedAccessException){grid.ItemsSource=null;status.Text="Access denied or no active employee link.";}catch(ArgumentException e){grid.ItemsSource=null;status.Text=e.Message;}catch(Exception){grid.ItemsSource=null;status.Text="Operation failed. Refresh before retrying.";}finally{UpdateAction();}}
 void Refresh(){grid.ItemsSource=null;if(start.SelectedDate==null||end.SelectedDate==null)throw new ArgumentException("Select both dates.");var a=DateOnly.FromDateTime(start.SelectedDate.Value);var b=DateOnly.FromDateTime(end.SelectedDate.Value);grid.ItemsSource=own?service.ReadMyWork(a,b):service.ReadStaffSchedule(a,b);status.Text="";UpdateAction();}
 void AdvanceSelected(){if(grid.SelectedItem is not ProjectTask x||!(x.CanStart||x.CanComplete))throw new ArgumentException("Select an available task.");var next=x.CanStart?"InProgress":"Completed";if(next=="Completed"&&MessageBox.Show(owner,$"Mark {x.Title} as complete?","Complete task",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;service.AdvanceMyTask(x.Id,x.Revision,next);try{Refresh();status.Text=next=="InProgress"?"Task started.":"Task completed.";}catch{grid.ItemsSource=null;status.Text="Task update saved. Refresh to view current tasks.";}}
}
