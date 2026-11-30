using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;
public partial class MainWindow : Window
{
 LocalPractice? service; bool setup; DevelopmentWorkspace? workspace; string? productionAcceptanceId;bool configured54Acceptance;
 bool workspaceSetupAcceptance;
 InstalledReleaseAuthorization? productionAuthorization;
 bool IsProduction=>productionAuthorization!=null;
 WorkspaceSetupAcceptance.Prepared? preparedWorkspace;
 readonly DispatcherTimer sessionGuard=new(){Interval=TimeSpan.FromSeconds(5)};
 bool authenticated,locking,lockFault,renewService;
 int operationDepth;
 string? accessStamp;
 EngagementPage? engagementPage;
 DateTimeOffset nextManagedBackupCheck;
 LocalPractice S=>service??throw new InvalidOperationException("Local store unavailable.");
 public MainWindow(){InitializeComponent();sessionGuard.Tick+=(_,_)=>{if(CheckSession()){TryManagedBackup();if(operationDepth==0&&DateTimeOffset.UtcNow>=nextRequestRefresh)RefreshEmployeeRequestAlerts();}};InputManager.Current.PreProcessInput+=OnSessionInput;Activated+=(_,_)=>CheckSession();Closed+=(_,_)=>{sessionGuard.Stop();InputManager.Current.PreProcessInput-=OnSessionInput;service?.Logout();};try{var args=Environment.GetCommandLineArgs().Skip(1).ToArray();if(Application.Current is App app&&app.ProductionAuthorization!=null){productionAuthorization=app.ProductionAuthorization;StartInstalledPractice();return;}if(args.SequenceEqual(new[]{"--workspace-acceptance-new"})){StartWorkspaceSetup();return;}if(args.Length==2&&args[0]=="--workspace-acceptance-session"){workspaceSetupAcceptance=true;ShowWorkspaceSession(WorkspaceSetupAcceptance.Reopen(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),args[1]));return;}if(args.Length>0&&args[0] is "--production-acceptance-new" or "--production-acceptance-session" or "--configured-acceptance-new" or "--configured-acceptance-session"){var session=ProductionAcceptanceStartup.Open(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),args);productionAcceptanceId=session.SessionId;configured54Acceptance=args[0].StartsWith("--configured-acceptance-",StringComparison.Ordinal);service=session.Service;var acceptanceLabel=configured54Acceptance?"SYNTHETIC CONFIGURED ACCEPTANCE 54":"SYNTHETIC PRODUCTION ACCEPTANCE";Title="CRC Practice Manager — "+acceptanceLabel+" — "+productionAcceptanceId;BuildLabel.Text=acceptanceLabel+" · "+productionAcceptanceId;Status.Text=AcceptanceStatus();ShowLogin();LoginMessage.Text="Synthetic test data only. Retain the session ID to reopen.";return;}workspace=DevelopmentWorkspace.Resolve(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),Environment.GetCommandLineArgs().Skip(1).ToArray(),out var freshDev);if(workspace.IsAcceptance){Title="CRC Practice Manager — "+(workspace.IsIntegratedAcceptance?"SYNTHETIC INTEGRATED ACCEPTANCE":workspace.IsDocumentAcceptance?"SYNTHETIC DOCUMENT ACCEPTANCE":workspace.IsBudgetAcceptance?"SYNTHETIC BUDGET ACCEPTANCE":"SYNTHETIC ACCEPTANCE")+" — "+workspace.AcceptanceId;BuildLabel.Text=(workspace.IsIntegratedAcceptance?"SYNTHETIC INTEGRATED ACCEPTANCE":workspace.IsDocumentAcceptance?"SYNTHETIC DOCUMENT ACCEPTANCE":workspace.IsBudgetAcceptance?"SYNTHETIC BUDGET ACCEPTANCE":"SYNTHETIC ACCEPTANCE")+" · "+workspace.AcceptanceId;Status.Text=AcceptanceStatus();}service=workspace.IsIntegratedAcceptance?LocalPractice.OpenIntegratedAcceptance(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),workspace.AcceptanceId!,args.SequenceEqual(new[]{"--integrated-acceptance-new"})):workspace.IsDocumentAcceptance?LocalPractice.OpenDocumentAcceptance(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),workspace.AcceptanceId!,Environment.GetCommandLineArgs().Skip(1).SequenceEqual(new[]{"--document-acceptance-new"})):workspace.IsBudgetAcceptance?LocalPractice.OpenBudgetAcceptance(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),workspace.AcceptanceId!,Environment.GetCommandLineArgs().Skip(1).SequenceEqual(new[]{"--budget-acceptance-new"})):workspace.IsAcceptance&&Environment.GetCommandLineArgs().Skip(1).SequenceEqual(new[]{"--acceptance-new"})?new LocalPractice(workspace.DatabasePath):freshDev?LocalPractice.InitializeDefaultDevelopmentWorkspace(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),workspace):LocalPractice.ReopenDevelopmentWorkspace(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),workspace);ShowLogin();if(workspace.IsAcceptance)LoginMessage.Text="Synthetic test data only. Session ID is in the title; retain it to reopen."; }catch(ArgumentException e){LoginMessage.Text=e.Message;LoginButton.IsEnabled=false;RequiredPasswordButton.IsEnabled=false;}catch(Exception){LoginMessage.Text="Cannot open requested workspace. No fallback database opened.";LoginButton.IsEnabled=false;RequiredPasswordButton.IsEnabled=false;}}
 void StartInstalledPractice()
 {
  var state=InstalledPracticeStartup.Open(productionAuthorization!);
  Title="CRC Practice Manager";BuildLabel.Text="NATIVE WINDOWS · LOCAL PRACTICE";
  Status.Text=AcceptanceStatus();
  if(!state.NeedsSetup){service=state.Service;ShowLogin();return;}
  SetupInstructions.Text="Choose dedicated project and backup locations. New folders are created only when you continue.";
  SetupBackupInstructions.Text="Keep a separate protected backup on another supported fixed drive. A copy on the same disk is not disaster recovery.";
  SetupProjectsPath.Text=state.Projects;SetupBackupsPath.Text=state.Backups;
  LoginPanel.Visibility=Visibility.Collapsed;WorkspaceSetupPanel.Visibility=Visibility.Visible;
 }
 void BrowseInstalled(TextBox field,string name)
 {
  var picker=new Microsoft.Win32.OpenFolderDialog{Title="Choose a parent folder for "+name,Multiselect=false};
  if(picker.ShowDialog(this)!=true)return;
  field.Text=Path.Combine(picker.FolderName,name);WorkspaceSetupMessage.Text="";
 }
 void StartWorkspaceSetup()
 {
  workspaceSetupAcceptance=true;
  preparedWorkspace=WorkspaceSetupAcceptance.Prepare(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
  productionAcceptanceId=preparedWorkspace.SessionId;
  Title="CRC Practice Manager — SYNTHETIC WORKSPACE SETUP — "+productionAcceptanceId;
  BuildLabel.Text="SYNTHETIC WORKSPACE SETUP · "+productionAcceptanceId;
  Status.Text=AcceptanceStatus();
  SetupProjectsPath.Text=preparedWorkspace.Projects[0];SetupBackupsPath.Text=preparedWorkspace.Backups[0];
  LoginPanel.Visibility=Visibility.Collapsed;WorkspaceSetupPanel.Visibility=Visibility.Visible;
 }
 void BrowsePrepared(TextBox field,string[] allowed)
 {
  var picker=new Microsoft.Win32.OpenFolderDialog{Title="Choose a prepared synthetic folder",InitialDirectory=field.Text,Multiselect=false};
  if(picker.ShowDialog(this)!=true)return;
  if(!allowed.Contains(picker.FolderName,StringComparer.OrdinalIgnoreCase))
  {WorkspaceSetupMessage.Text="Choose one of the two prepared synthetic folders for this location.";return;}
  field.Text=allowed.Single(path=>string.Equals(path,picker.FolderName,StringComparison.OrdinalIgnoreCase));
  WorkspaceSetupMessage.Text="";
 }
 void BrowseSetupProjects_Click(object sender,RoutedEventArgs e)
 {if(IsProduction)BrowseInstalled(SetupProjectsPath,"CRC Practice Manager Projects");else if(preparedWorkspace!=null)BrowsePrepared(SetupProjectsPath,preparedWorkspace.Projects);}
 void BrowseSetupBackups_Click(object sender,RoutedEventArgs e)
 {if(IsProduction)BrowseInstalled(SetupBackupsPath,"CRC Practice Manager Backups");else if(preparedWorkspace!=null)BrowsePrepared(SetupBackupsPath,preparedWorkspace.Backups);}
 void CancelWorkspaceSetup_Click(object sender,RoutedEventArgs e)=>Close();
 void CompleteWorkspaceSetup_Click(object sender,RoutedEventArgs e)
 {
  if((!IsProduction&&preparedWorkspace==null)||service!=null)return;
  CompleteWorkspaceSetup.IsEnabled=false;
  try
  {
   if(IsProduction){service=InstalledPracticeStartup.Create(productionAuthorization!,SetupProjectsPath.Text,SetupBackupsPath.Text);WorkspaceSetupPanel.Visibility=Visibility.Collapsed;ShowLogin();return;}
   var session=WorkspaceSetupAcceptance.Complete(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    preparedWorkspace!.SessionId,SetupProjectsPath.Text,SetupBackupsPath.Text);
   ShowWorkspaceSession(session);
   preparedWorkspace=null;
  }
  catch(Exception)
  {
   // An interrupted creation must never be retried over existing data.
   WorkspaceSetupMessage.Text=IsProduction?"Setup requires review. Close the application; existing records were not replaced.":"Setup requires review. Close this test session; no replacement workspace was created.";
   preparedWorkspace=null;
  }
 }
 void ShowWorkspaceSession(ProductionAcceptanceSession session)
 {
  productionAcceptanceId=session.SessionId;service=session.Service;
  Title="CRC Practice Manager — SYNTHETIC WORKSPACE ACCEPTANCE — "+productionAcceptanceId;
  BuildLabel.Text="SYNTHETIC WORKSPACE ACCEPTANCE · "+productionAcceptanceId;
  Status.Text=AcceptanceStatus();WorkspaceSetupPanel.Visibility=Visibility.Collapsed;
  ShowLogin();LoginMessage.Text="Synthetic test data only. Retain the session ID to reopen.";
 }
 string AcceptanceStatus()=>IsProduction?"Local practice · Accounting remains external":productionAcceptanceId!=null?(configured54Acceptance?"SYNTHETIC CONFIGURED ACCEPTANCE 54 · ":"SYNTHETIC PRODUCTION ACCEPTANCE · ")+productionAcceptanceId+" · No real data or accounting credentials":workspace?.IsAcceptance==true?"SYNTHETIC ACCEPTANCE · "+workspace.AcceptanceId+" · No real data or accounting credentials":"Development preview · Local database · No live data";
 void OnSessionInput(object sender,PreProcessInputEventArgs e)
 {
  if(!authenticated||locking)return;
  var input=e.StagingItem.Input;
  if(input is not KeyEventArgs { IsDown:true }&&input is not MouseButtonEventArgs { ButtonState:MouseButtonState.Pressed }&&input is not MouseWheelEventArgs&&input is not TouchEventArgs)return;
  try{S.RegisterSessionActivity();}catch(Exception){LockSession("Session expired. Sign in again.");}
 }
 bool CheckSession()
 {
  if(!authenticated||locking)return false;
  try{if(accessStamp!=null&&S.ReadSessionAccessStamp()==accessStamp)return true;}catch(Exception){}
  LockSession("Session expired or access changed. Sign in again.");return false;
 }
 void ClearWorkspace()
 {
  ModuleHost.Content=null;ModuleHost.Visibility=Visibility.Collapsed;engagementPage=null;IdentityLabel.Text="";IdentityLabel.Visibility=ProfileNav.Visibility=Visibility.Collapsed;BackupHealth.Text="";BackupHealth.Visibility=Visibility.Collapsed;nextManagedBackupCheck=default;
  Workspace.Visibility=Visibility.Collapsed;CrmPanel.Visibility=Visibility.Collapsed;AdvancedNav.IsExpanded=false;AdvancedNav.Visibility=Visibility.Collapsed;
  ClientGrid.ItemsSource=null;ContactGrid.ItemsSource=null;Search.Clear();
  EmployeeRequestsText.Text="";EmployeeRequestsPanel.Visibility=Visibility.Collapsed;EmployeeRequestsNav.IsEnabled=false;EmployeeRequestsNav.Content="Pending requests";nextRequestRefresh=DateTimeOffset.MinValue;
  LicenseReminderText.Text="";LicenseReminderPanel.Visibility=Visibility.Collapsed;WorkProfileText.Text="";WorkProfilePanel.Visibility=WorkProfileButton.Visibility=Visibility.Collapsed;
  ClientCount.Text=ProjectSummaryText.Text="";ClientSummaryPanel.Visibility=ProjectSummaryPanel.Visibility=Visibility.Collapsed;ContactsHeading.Text="Select a client to view contacts";FirmLabel.Text="";
  Status.Text=AcceptanceStatus();Password.Clear();Confirm.Clear();Username.Clear();Firm.Clear();Prefix.Text="CL";
 }
 void CloseOwned(Window owner)
 {
  foreach(var child in owner.OwnedWindows.Cast<Window>().ToArray())
  {
   CloseOwned(child);
   try{child.IsEnabled=false;child.Close();if(child.IsVisible){child.Hide();lockFault=true;}}
   catch(Exception){lockFault=true;try{child.Hide();}catch(Exception){}}
  }
  if(owner.OwnedWindows.Count!=0)lockFault=true;
 }
 void UpdateLoginAvailability()
 {
  var ready=!locking&&!lockFault&&!authenticated&&operationDepth==0&&service!=null;
  LoginButton.IsEnabled=ready;RequiredPasswordButton.IsEnabled=ready&&!setup;
 }
 void LockSession(string message)
 {
  if(locking||!authenticated)return;
  locking=true;authenticated=false;accessStamp=null;sessionGuard.Stop();
  // Invalidate the old service before closing any modal or running close callbacks.
  service?.Logout();renewService=true;
  try
  {
   ClearWorkspace();SignOut.Visibility=Visibility.Collapsed;
   CloseOwned(this);ShowLogin();
   LoginMessage.Text=lockFault?"Session closed. Restart the application before signing in.":message;
  }
  catch(Exception){lockFault=true;Workspace.Visibility=Visibility.Collapsed;LoginPanel.Visibility=Visibility.Visible;LoginMessage.Text="Session closed. Restart the application before signing in.";}
  finally{locking=false;UpdateLoginAvailability();}
 }
 void Run(Action a)
 {
  if(!CheckSession())return;
  operationDepth++;
  try{a();}
  catch(UnauthorizedAccessException){if(CheckSession())Status.Text="Access denied.";}
  catch(ArgumentException e){if(CheckSession())MessageBox.Show(this,e.Message,"Check entry",MessageBoxButton.OK,MessageBoxImage.Warning);}
  catch(Exception){if(CheckSession())MessageBox.Show(this,"Operation failed. No successful change is assumed.","Development application",MessageBoxButton.OK,MessageBoxImage.Error);}
  finally{operationDepth--;if(authenticated)CheckSession();else UpdateLoginAvailability();}
 }
 void ShowLogin(){S.Logout();Workspace.Visibility=Visibility.Collapsed;SignOut.Visibility=Visibility.Collapsed;LoginPanel.Visibility=Visibility.Visible;setup=!S.IsInitialized();InitialAdminStoragePanel.Visibility=setup&&(IsProduction||configured54Acceptance)?Visibility.Visible:Visibility.Collapsed;if(InitialAdminStoragePanel.Visibility==Visibility.Visible)InitialAdminStorage.Text=S.SuggestedInitialAdministrativeRoot();ComplianceSetupPanel.Visibility=setup&&(IsProduction||configured54Acceptance||workspace?.IsIntegratedAcceptance==true)?Visibility.Visible:Visibility.Collapsed;RequiredPasswordButton.Visibility=setup?Visibility.Collapsed:Visibility.Visible;SetupPanel.Visibility=ConfirmPanel.Visibility=setup?Visibility.Visible:Visibility.Collapsed;LoginHeading.Text=setup?"Set up your practice":"Sign in";LoginButton.Content=setup?"Create company":"Sign in";Password.Clear();Confirm.Clear();LoginMessage.Text="";Username.Focus();UpdateLoginAvailability();}
 void Login_Click(object sender,RoutedEventArgs e){if(authenticated||locking||lockFault||operationDepth!=0)return;try{if(renewService){if(IsProduction){service=InstalledPracticeStartup.Open(productionAuthorization!).Service??throw new InvalidOperationException("Existing practice required.");}else if(productionAcceptanceId!=null){service=workspaceSetupAcceptance?WorkspaceSetupAcceptance.Reopen(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),productionAcceptanceId).Service:ProductionAcceptanceStartup.Open(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),new[]{configured54Acceptance?"--configured-acceptance-session":"--production-acceptance-session",productionAcceptanceId}).Service;}else{workspace=workspace!.RevalidateExisting(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));service=workspace.IsIntegratedAcceptance?LocalPractice.OpenIntegratedAcceptance(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),workspace.AcceptanceId!,false):workspace.IsDocumentAcceptance?LocalPractice.OpenDocumentAcceptance(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),workspace.AcceptanceId!,false):workspace.IsBudgetAcceptance?LocalPractice.OpenBudgetAcceptance(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),workspace.AcceptanceId!,false):LocalPractice.ReopenDevelopmentWorkspace(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),workspace);}renewService=false;}if(setup){if(Password.Password!=Confirm.Password)throw new ArgumentException("Passwords do not match.");if(IsProduction||configured54Acceptance||workspace?.IsIntegratedAcceptance==true){if(FirmComplianceChoice.SelectedItem is not ComboBoxItem choice||choice.Tag is not string mode)throw new ArgumentException("Select Standard or Enhanced conflict screening.");S.BootstrapConfiguredFirm(Firm.Text,Username.Text,Password.Password,Prefix.Text,mode,automaticProjectFolders:IsProduction||configured54Acceptance,administrativeRoot:(IsProduction||configured54Acceptance)?InitialAdminStorage.Text.Trim():null);}else S.Bootstrap(Firm.Text,Username.Text,Password.Password,Prefix.Text);setup=false;ShowLogin();LoginMessage.Text="Company created. Sign in with your new credentials.";return;}if(!S.Login(Username.Text,Password.Password)){LoginMessage.Text="Sign-in unsuccessful. Check credentials or try later.";return;}authenticated=true;accessStamp=S.ReadSessionAccessStamp();FirmLabel.Text=S.FirmName();RefreshIdentity();CrmNav.IsEnabled=S.Can("Clients.View");AccountingNav.IsEnabled=!IsProduction&&productionAcceptanceId==null&&S.CanTestAccountingConnection();EngagementNav.IsEnabled=S.Can("Clients.View")&&(S.Can("Engagements.View")||S.Can("Projects.View"));StaffNav.IsEnabled=S.Can("Administration.Manage")||S.Can("Employees.View");WorkNav.IsEnabled=S.Can("Work.Own");ScheduleNav.IsEnabled=S.Can("Projects.Plan")&&S.Can("Projects.View")&&S.Can("Clients.View")&&S.Can("Employees.View");TimeNav.IsEnabled=S.Can("Work.Own");ReviewNav.IsEnabled=S.Can("Work.Review")||S.Can("Billing.Classify");InvoiceNav.IsEnabled=S.Can("Billing.Invoices.View")||S.Can("Billing.Rates");var reportAccess=S.ReadProjectReportAccess();ReportsNav.IsEnabled=reportAccess.Operations||reportAccess.Financial;CompanyNav.IsEnabled=S.Can("Administration.RecoveryCopy")||S.Can("Administration.Manage");LegacyNav.IsEnabled=!IsProduction&&productionAcceptanceId==null&&S.Can("Administration.LegacyCrmImport")&&S.Can("Administration.Manage");HistoricalNav.IsEnabled=!IsProduction&&productionAcceptanceId==null&&S.Can("HistoricalProjects.View")&&S.Can("Clients.View");AdvancedNav.IsExpanded=false;AdvancedNav.Visibility=new[]{AccountingNav,CompanyNav,LegacyNav,HistoricalNav}.Any(b=>b.IsEnabled)?Visibility.Visible:Visibility.Collapsed;Dashboard();if(CheckSession()){LoginPanel.Visibility=Visibility.Collapsed;Workspace.Visibility=Visibility.Visible;SignOut.Visibility=Visibility.Visible;nextManagedBackupCheck=DateTimeOffset.UtcNow.AddSeconds(30);sessionGuard.Start();}}catch(ArgumentException ex){if(authenticated)LockSession("Sign-in setup failed. Sign in again.");else LoginMessage.Text=ex.Message;}catch(Exception){if(authenticated)LockSession("Sign-in setup failed. Sign in again.");else LoginMessage.Text="Operation failed. Check the local development database.";}finally{Password.Clear();Confirm.Clear();}}
 void SignOut_Click(object sender,RoutedEventArgs e)=>LockSession("Signed out.");
 void RefreshIdentity()
 {
  IdentityLabel.Text="";IdentityLabel.Visibility=ProfileNav.Visibility=Visibility.Collapsed;if(!authenticated)return;
  var identity=S.ReadOwnIdentity();
  IdentityLabel.Text=(identity.EmployeeName??identity.Username)+" · "+identity.Role+
   (identity.EmployeeActive==false?" · Inactive profile":identity.EmployeeName==null?" · No linked employee":"");
  IdentityLabel.Visibility=ProfileNav.Visibility=Visibility.Visible;
 }
 void Profile_Click(object sender,RoutedEventArgs e)=>Run(()=>{
  if(!LeaveModule())return;
  var identity=S.ReadOwnIdentity();
  var p=new StackPanel{Margin=new Thickness(8)};
  p.Children.Add(new TextBlock{Text="My profile",FontSize=28,FontWeight=FontWeights.SemiBold});
  void Field(string label,string value){p.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,8,0,2)});p.Children.Add(new TextBox{Text=value,IsReadOnly=true});}
  Field("Username",identity.Username);Field("Role",identity.Role);Field("Employee",identity.EmployeeName??"Not linked");Field("Employee number",identity.EmployeeNumber??"Not assigned");Field("Profile status",identity.EmployeeActive==true?"Active":identity.EmployeeActive==false?"Inactive":"Not linked");
  if(identity.EmployeeName==null&&S.Can("Work.Own")&&S.ReadOwnWorkProfileStatus().CanCreate)
  {var setup=new Button{Content="Set up my work profile",HorizontalAlignment=HorizontalAlignment.Left};setup.Click+=(_,_)=>{WorkProfile_Click(setup,new RoutedEventArgs());if(CheckSession())Profile_Click(setup,new RoutedEventArgs());};p.Children.Add(setup);}
  else p.Children.Add(new TextBlock{Text="Contact your administrator to correct employee details or account association.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,0)});
  DashboardPanel.Visibility=CrmPanel.Visibility=Visibility.Collapsed;ModuleHost.Content=new ScrollViewer{Content=p};ModuleHost.Visibility=Visibility.Visible;
 });
 bool LeaveModule()
 {
  if(ModuleHost.Visibility==Visibility.Visible&&engagementPage!=null&&ReferenceEquals(ModuleHost.Content,engagementPage)&&engagementPage.HasOpenProposalForm)
  {
   if(MessageBox.Show(this,"Leave this proposal form? Unsaved changes will be discarded.","Leave proposal form",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return false;
   ModuleHost.Content=null;engagementPage=null;
  }
  if(!CheckSession())return false;ModuleHost.Visibility=Visibility.Collapsed;ModuleHost.Content=null;return true;
 }
 void Dashboard(){if(!LeaveModule())return;DashboardSubtitle.Text=IsProduction?"Local practice workspace":"Local practice workspace — development preview";DashboardPanel.Visibility=Visibility.Visible;CrmPanel.Visibility=Visibility.Collapsed;Status.Text=AcceptanceStatus();RefreshDashboardCounts();RefreshWorkProfile();RefreshIdentity();RefreshLicenseReminders();RefreshEmployeeRequestAlerts();}
 void RefreshDashboardCounts(){ClientCount.Text=ProjectSummaryText.Text="";ClientSummaryPanel.Visibility=ProjectSummaryPanel.Visibility=Visibility.Collapsed;if(!authenticated)return;
  try{if(S.Can("Clients.View")){ClientCount.Text=S.ReadClientCount().ToString();ClientSummaryPanel.Visibility=Visibility.Visible;}}catch(UnauthorizedAccessException){}catch(Exception){Status.Text="Client summary unavailable.";}
  try{if(S.Can("Clients.View")&&S.Can("Projects.View")){var counts=S.ReadProjectDashboardCounts();ProjectSummaryText.Text=$"{counts.Active} active · {counts.Pending} pending";ProjectSummaryPanel.Visibility=Visibility.Visible;}}catch(UnauthorizedAccessException){}catch(Exception){Status.Text="Project summary unavailable.";}
 }
 void RefreshWorkProfile()
 {
  AttendancePanel.Visibility=Visibility.Collapsed;AttendanceStatus.Text="";ClockInButton.IsEnabled=ClockOutButton.IsEnabled=false;
  WorkProfilePanel.Visibility=WorkProfileButton.Visibility=Visibility.Collapsed;WorkProfileText.Text="";WorkNav.IsEnabled=TimeNav.IsEnabled=false;if(!authenticated)return;
  try{if(!S.Can("Work.Own"))return;var profile=S.ReadOwnWorkProfileStatus();WorkNav.IsEnabled=TimeNav.IsEnabled=profile.State=="Active";if(profile.State=="Active"){AttendancePanel.Visibility=Visibility.Visible;RefreshAttendance();return;}
   WorkProfileText.Text=profile.State=="Inactive"?"Your employee profile is inactive. Contact your administrator.":profile.CanCreate?"Create your employee profile once to use My work and time entry.":"Ask your administrator to link your employee profile before recording work.";
   WorkProfilePanel.Visibility=Visibility.Visible;WorkProfileButton.Visibility=profile.CanCreate?Visibility.Visible:Visibility.Collapsed;
  }catch(UnauthorizedAccessException){}catch(Exception){WorkProfileText.Text="Work profile unavailable. Refresh the dashboard.";WorkProfilePanel.Visibility=Visibility.Visible;}
 }
 void WorkProfile_Click(object sender,RoutedEventArgs e)=>Run(()=>{
  if(!S.ReadOwnWorkProfileStatus().CanCreate)throw new UnauthorizedAccessException();
  var w=new Window{Owner=this,Title="Set up my work profile",Width=480,Height=380,WindowStartupLocation=WindowStartupLocation.CenterOwner};var p=new StackPanel{Margin=new Thickness(18)};
  TextBox Field(string label,int length,string value=""){p.Children.Add(new TextBlock{Text=label});var box=new TextBox{MaxLength=length,Text=value};p.Children.Add(box);return box;}
  var first=Field("First name",60);var last=Field("Last name",60);var email=Field("Email (optional)",150);var title=Field("Job title (optional)",100);var save=new Button{Content="Save profile"};p.Children.Add(save);w.Content=new ScrollViewer{Content=p};
  save.Click+=(_,_)=>{try{S.CreateOwnEmployeeProfile(new(first.Text,last.Text,email.Text,title.Text,true));w.DialogResult=true;}catch(ArgumentException ex){MessageBox.Show(w,ex.Message);}catch(UnauthorizedAccessException){w.DialogResult=false;}catch(Exception){MessageBox.Show(w,"Profile not confirmed. Close and refresh before retrying.");}};
  w.ShowDialog();if(authenticated){RefreshWorkProfile();RefreshIdentity();}
 });
 void RefreshAttendance(string? result=null)
 {
  ClockInButton.IsEnabled=ClockOutButton.IsEnabled=false;AttendanceStatus.Text="Attendance unavailable.";
  if(!authenticated||!S.Can("Work.Own")||S.ReadOwnWorkProfileStatus().State!="Active"){AttendancePanel.Visibility=Visibility.Collapsed;return;}
  var open=S.ReadMyOpenAttendance();ClockInButton.IsEnabled=open==null;ClockOutButton.IsEnabled=open!=null;
  var state=open==null?"Clocked out":"Clocked in since "+open.ClockIn.ToLocalTime().ToString("g");
  AttendanceStatus.Text=(result==null?"":result+" — ")+state;
 }
 void ClockIn_Click(object sender,RoutedEventArgs e)=>Run(()=>RefreshAttendance(S.ClockIn()));
 void ClockOut_Click(object sender,RoutedEventArgs e)=>Run(()=>{var open=S.ReadMyOpenAttendance();RefreshAttendance(open==null?"No open session":S.ClockOut(open.Id));});
 void AttendanceRefresh_Click(object sender,RoutedEventArgs e)=>Run(()=>RefreshAttendance());
 void ShowWorkEntries(string? entry=null)
 {
  if(!S.Can("Work.Own")||S.ReadOwnWorkProfileStatus().State!="Active")throw new UnauthorizedAccessException();
  if(!LeaveModule()||!CheckSession())return;
  var page=new WorkEntriesPage(S,this);
  DashboardPanel.Visibility=CrmPanel.Visibility=Visibility.Collapsed;ModuleHost.Content=page;ModuleHost.Visibility=Visibility.Visible;
  if(entry!=null&&CheckSession())page.OpenEntry(entry);
 }
 void OpenDashboardTimeEntry(string kind)
 {
  if(!S.Can("Work.Own")||S.ReadOwnWorkProfileStatus().State!="Active")throw new UnauthorizedAccessException();
  if(!CheckSession())return;
  // Reuse the same validated entry dialog without replacing the current module.
  var page=new WorkEntriesPage(S,this);
  page.OpenEntry(kind);
  if(CheckSession()){RefreshWorkProfile();RefreshIdentity();}
 }
 void RecordProjectTime_Click(object sender,RoutedEventArgs e)=>Run(()=>OpenDashboardTimeEntry("project"));
 void RecordOfficeTime_Click(object sender,RoutedEventArgs e)=>Run(()=>OpenDashboardTimeEntry("office"));
 void Time_Click(object sender,RoutedEventArgs e)=>Run(()=>ShowWorkEntries());
 void Legacy_Click(object sender,RoutedEventArgs e)=>Run(()=>new LegacyCrmImportWindow(S){Owner=this}.ShowDialog());
 void Historical_Click(object sender,RoutedEventArgs e)=>Run(()=>new HistoricalProjectWindow(S,workspace?.IsAcceptance==true){Owner=this}.ShowDialog());
 void TryManagedBackup()
 {
  if(!IsProduction||!authenticated||operationDepth!=0||OwnedWindows.Count!=0||DateTimeOffset.UtcNow<nextManagedBackupCheck)return;
  if(engagementPage?.HasOpenProposalForm==true&&ReferenceEquals(ModuleHost.Content,engagementPage))return;
  nextManagedBackupCheck=DateTimeOffset.UtcNow.AddMinutes(15);
  try
  {
   if(!S.Can("Administration.RecoveryCopy"))return;
   BackupHealth.Visibility=Visibility.Visible;BackupHealth.Text="Checking backup";
   var receipt=S.CreateManagedBackupIfDue();
   if(!CheckSession())return;
   var policy=S.ReadManagedBackupSchedule();
   BackupHealth.Text=receipt!=null?"Backup verified "+LocalTimestampConverter.Display(receipt.CreatedUtc):policy.Revision==0?"Managed backup is current":!policy.Schedule.Enabled?"Automatic backups off":"No automatic backup due; see backup history.";
  }
  catch(Exception){if(CheckSession()){BackupHealth.Visibility=Visibility.Visible;BackupHealth.Text="Backup needs attention";}}
 }
 void AddProjectFolderSettings(StackPanel panel)
 {
  var settings=S.ReadConfiguredFolderPreferences();
  var content=new StackPanel{Margin=new Thickness(4)};
  content.Children.Add(new TextBlock{Text="Project storage location"});
  var currentRoot=new TextBox{Text=S.ReadConfiguredProjectRoot(),TextWrapping=TextWrapping.Wrap};
  var locationStatus=new TextBlock{TextWrapping=TextWrapping.Wrap};
  var rootActions=new WrapPanel();
  var browseRoot=new Button{Content="Browse..."};
  browseRoot.Click+=(_,_)=>{var picker=new Microsoft.Win32.OpenFolderDialog{Title="Select engineering storage directory"};if(picker.ShowDialog(this)==true)currentRoot.Text=picker.FolderName;};
  rootActions.Children.Add(browseRoot);
  var changeRoot=new Button{Content="Save location"};
  changeRoot.Click+=(_,_)=>Run(()=>{try{
   if(string.Equals(S.ReadConfiguredProjectRoot(),currentRoot.Text.Trim(),StringComparison.OrdinalIgnoreCase)){locationStatus.Text="Location unchanged.";return;}
   var result=S.ReviewNewProjectStorageRoot(currentRoot.Text.Trim());
   if(MessageBox.Show(this,"Save this project location? A missing dedicated folder may be created. Existing projects keep their original locations. No files will be moved.","Change project storage",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
   settings=S.ChangeConfiguredEngineeringRoot(settings.Revision,result.ProposedRoot,true);currentRoot.Text=S.ReadConfiguredProjectRoot();locationStatus.Text="Project location saved. Existing project files unchanged.";
  }catch(ArgumentException ex){locationStatus.Text=ex.Message;}catch(Exception){locationStatus.Text="Location change not confirmed. Reopen settings before retrying.";}});rootActions.Children.Add(changeRoot);
  content.Children.Add(currentRoot);content.Children.Add(rootActions);content.Children.Add(locationStatus);
  content.Children.Add(new TextBlock{Text="Choose a dedicated folder. New folders are created only when saved; existing project files remain in place.",TextWrapping=TextWrapping.Wrap});

  var automatic=new CheckBox{Content="Automatically create folders when projects are authorized to start",IsChecked=settings.Automatic};
  content.Children.Add(automatic);
  var byYear=new CheckBox{Content="Organize new project folders by assigned project year (recommended)",IsChecked=settings.OrganizeByYear};content.Children.Add(byYear);
  content.Children.Add(new TextBlock{Text=@"Example: Projects\2026\26-0001. Existing project folder locations remain unchanged.",TextWrapping=TextWrapping.Wrap});
  content.Children.Add(new TextBlock{Text="Preferred folder names — one per line. Existing folders are never renamed or deleted.",TextWrapping=TextWrapping.Wrap});
  var names=new TextBox{AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Height=170,Text=string.Join("\n",settings.Template.Where(x=>x.IncludedByDefault).Select(x=>x.Name))};content.Children.Add(names);
  var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};var buttons=new WrapPanel();
  var defaults=new Button{Content="Use suggested names"};defaults.Click+=(_,_)=>names.Text=string.Join("\n",ProjectFolderTemplate.Defaults.Where(x=>x.IncludedByDefault).Select(x=>x.Name));buttons.Children.Add(defaults);
  var save=new Button{Content="Save folder preferences"};save.Click+=(_,_)=>Run(()=>{try{var template=names.Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(x=>new ProjectFolderTemplateItem(x.Trim(),true)).Where(x=>x.Name.Length>0).ToArray();settings=S.SaveConfiguredFolderPreferences(settings.Revision,automatic.IsChecked==true,template,byYear.IsChecked==true);feedback.Text="Folder preferences saved. Applies to future provisioning; existing files remain unchanged.";}catch(ArgumentException ex){feedback.Text=ex.Message;}catch(Exception){feedback.Text="Folder settings not confirmed. Reopen this page before retrying.";}});buttons.Children.Add(save);
  content.Children.Add(buttons);content.Children.Add(feedback);
  panel.Children.Add(new TextBlock{Text="Storage locations",FontSize=20,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,12,0,4)});
  panel.Children.Add(content);
  var adminFolders=new StackPanel{Margin=new Thickness(4)};
  adminFolders.Children.Add(new TextBlock{Text="Administrative documents location (separate from engineering and backups)"});
  var adminRoot=new TextBox{Text=settings.AdministrativeRoot??"",ToolTip="Dedicated local folder; a missing folder can be created when saved"};adminFolders.Children.Add(adminRoot);
  var browseAdmin=new Button{Content="Browse...",HorizontalAlignment=HorizontalAlignment.Left};browseAdmin.Click+=(_,_)=>{var picker=new Microsoft.Win32.OpenFolderDialog{Title="Select administrative documents directory"};if(picker.ShowDialog(this)==true)adminRoot.Text=picker.FolderName;};adminFolders.Children.Add(browseAdmin);
  var autoAdmin=new CheckBox{Content="Automatically create administrative folders",IsChecked=settings.AutomaticAdministrativeFolders};adminFolders.Children.Add(autoAdmin);
  adminFolders.Children.Add(new TextBlock{Text=@"Example: Administration\2026\26-0001 (proposal number). Awarded projects use that same administrative folder, even when their project number differs. Existing folder locations remain unchanged.",TextWrapping=TextWrapping.Wrap});
  var adminStatus=new TextBlock{TextWrapping=TextWrapping.Wrap};var saveAdmin=new Button{Content="Save administrative folder settings",HorizontalAlignment=HorizontalAlignment.Left};
  saveAdmin.Click+=(_,_)=>Run(()=>{try{if(!string.Equals(settings.AdministrativeRoot,adminRoot.Text.Trim(),StringComparison.OrdinalIgnoreCase)&&MessageBox.Show(this,"Save this administrative location? A missing dedicated folder may be created. Existing administrative records stay in place.","Change administrative storage",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;settings=S.SaveAdministrativeFolderSettings(settings.Revision,adminRoot.Text.Trim(),autoAdmin.IsChecked==true);adminRoot.Text=settings.AdministrativeRoot;adminStatus.Text="Administrative storage saved. Existing folders unchanged.";}catch(ArgumentException ex){adminStatus.Text=ex.Message;}catch(Exception){adminStatus.Text="Administrative settings not confirmed. Reopen before retrying.";}});adminFolders.Children.Add(saveAdmin);adminFolders.Children.Add(adminStatus);
  panel.Children.Add(adminFolders);
  var library=new StackPanel{Margin=new Thickness(4)};
  library.Children.Add(new TextBlock{Text="Suggested phases and activities — one per line. These are optional choices, not automatically created tasks.",TextWrapping=TextWrapping.Wrap});
  TextBox ListField(string label,IEnumerable<string> values){library.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,8,0,2)});var field=new TextBox{AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Height=120,Text=string.Join("\n",values)};library.Children.Add(field);return field;}
  var phases=ListField("Phases",settings.Phases??PlanningSuggestions.Phases);var activities=ListField("Activities",settings.Activities??PlanningSuggestions.Activities);
  var libraryStatus=new TextBlock{TextWrapping=TextWrapping.Wrap};var libraryActions=new WrapPanel();
  var suggested=new Button{Content="Use suggested names"};suggested.Click+=(_,_)=>{phases.Text=string.Join("\n",PlanningSuggestions.Phases);activities.Text=string.Join("\n",PlanningSuggestions.Activities);};libraryActions.Children.Add(suggested);
  var librarySave=new Button{Content="Save activity library"};librarySave.Click+=(_,_)=>Run(()=>{try{string[] Names(TextBox field)=>field.Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()).Where(x=>x.Length>0).ToArray();settings=S.SaveConfiguredPlanningSuggestions(settings.Revision,Names(phases),Names(activities));libraryStatus.Text="Suggestions saved. Existing project tasks remain unchanged.";}catch(ArgumentException ex){libraryStatus.Text=ex.Message;}catch(Exception){libraryStatus.Text="Settings not confirmed. Reopen before retrying.";}});libraryActions.Children.Add(librarySave);
  library.Children.Add(libraryActions);library.Children.Add(libraryStatus);
  panel.Children.Add(new Expander{Header="Phase and activity library",Content=library,Margin=new Thickness(0,4,0,4)});
 }
 void Company_Click(object sender,RoutedEventArgs e)=>Run(()=>{
  var admin=S.Can("Administration.Manage");var recovery=S.Can("Administration.RecoveryCopy");if(!admin&&!recovery)throw new UnauthorizedAccessException();
  if(!LeaveModule())return;
  var p=new StackPanel{Margin=new Thickness(4)};
  p.Children.Add(new TextBlock{Text="Company & backups",FontSize=28,FontWeight=FontWeights.SemiBold});
  if(admin){var settings=S.ReadCompanySettings();p.Children.Add(new TextBlock{Text="Registered company name"});p.Children.Add(new TextBox{Text=settings.Name,IsReadOnly=true});p.Children.Add(new TextBlock{Text="Client number prefix"});p.Children.Add(new TextBox{Text=settings.ClientPrefix,IsReadOnly=true});var compliance=S.ReadFirmComplianceStatus();p.Children.Add(new TextBlock{Text="Conflict screening: "+compliance.Mode});p.Children.Add(new TextBlock{Text=$"{compliance.Source} (database schema {compliance.Schema})",TextWrapping=TextWrapping.Wrap});p.Children.Add(new TextBlock{Text="Identity, numbering and screening policy are established at company setup; changes require a reviewed procedure.",TextWrapping=TextWrapping.Wrap});}if(admin&&S.SupportsDirectExpenses){var mileage=new Button{Content="Mileage reimbursement settings"};mileage.Click+=(_,_)=>Run(()=>new MileageRateWindow(S){Owner=this}.ShowDialog());p.Children.Add(mileage);}
  else p.Children.Add(new TextBlock{Text=S.FirmName(),TextWrapping=TextWrapping.Wrap});
  if(admin&&S.IsProductionAcceptance)AddProjectFolderSettings(p);
  if(recovery)
  {
   p.Children.Add(new TextBlock{Text="Backups",FontSize=20,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,16,0,4)});
   if(S.IsProductionAcceptance)
   {
    p.Children.Add(new TextBlock{Text="Choose when to back up and how many recent automatic backups to keep. Backups currently require an authorized idle signed-in session; the application checks about every 15 minutes. Manual backups are kept separately. Database backups do not include external project and administrative files.",TextWrapping=TextWrapping.Wrap});
    var backupLocation=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,2)};p.Children.Add(backupLocation);
    var backupRootInput=new TextBox{TextWrapping=TextWrapping.Wrap,IsReadOnly=!admin};var backupRootActions=new WrapPanel();
    BackupDestinationSettings? destinationSettings=null;
    if(admin){p.Children.Add(backupRootInput);p.Children.Add(backupRootActions);
     var browse=new Button{Content="Browse..."};browse.Click+=(_,_)=>{var picker=new Microsoft.Win32.OpenFolderDialog{Title="Select backup directory"};if(picker.ShowDialog(this)==true)backupRootInput.Text=picker.FolderName;};backupRootActions.Children.Add(browse);}

    var backupTiming=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,2,0,8)};p.Children.Add(backupTiming);
    var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};
    var history=new DataGrid{AutoGenerateColumns=false,IsReadOnly=true,CanUserAddRows=false,Height=210,SelectionMode=DataGridSelectionMode.Single};
    history.Columns.Add(new DataGridTextColumn{Header="Created (local)",Binding=LocalTimestampConverter.Bind("CreatedUtc"),Width=220});
    history.Columns.Add(new DataGridTextColumn{Header="Backup file",Binding=new System.Windows.Data.Binding("FileName"),Width=new DataGridLength(1,DataGridLengthUnitType.Star),MinWidth=200});
    history.Columns.Add(new DataGridCheckBoxColumn{Header="Automatic",Binding=new System.Windows.Data.Binding("Automatic"),Width=85});
    history.Columns.Add(new DataGridTextColumn{Header="Status",Binding=new System.Windows.Data.Binding("RetirementState"),Width=145});
    history.Columns.Add(new DataGridTextColumn{Header="Original location",Binding=new System.Windows.Data.Binding("DestinationRoot"){TargetNullValue="Original configured location"},Width=200});
    var bar=new WrapPanel();var restore=new Button{Content="Verify selected backup",IsEnabled=false};
    void LoadHistory()
    {
     history.ItemsSource=null;restore.IsEnabled=false;backupLocation.Text="Backup location unavailable.";backupTiming.Text="Backup timing unavailable.";
     destinationSettings=null;try{destinationSettings=S.ReadBackupDestinationSettings();backupRootInput.Text=destinationSettings.Root;backupLocation.Text="Backup location: "+S.ReadManagedBackupDestination();}catch(Exception){backupLocation.Text="Backup location unavailable or requires permission/storage review. An administrator can select a new location.";}
     try
     {
      var records=S.ReadManagedBackupHistory();history.ItemsSource=records;
      var latest=records.FirstOrDefault(x=>x.RetirementState=="Active"&&destinationSettings!=null&&(x.DestinationRoot==destinationSettings.Root||x.DestinationRoot==null&&destinationSettings.Revision==0));
      var policy=S.ReadManagedBackupSchedule();var now=DateTimeOffset.UtcNow;
      var lastText=latest==null?"No active backup recorded at current location.":"Last backup recorded at current location: "+LocalTimestampConverter.Display(latest.CreatedUtc);
      if(policy.Revision==0)
       backupTiming.Text=lastText+"\nExisting daily backup policy remains active until new settings are saved.";
      else if(!policy.Schedule.Enabled)backupTiming.Text=lastText+"\nAutomatic backups are off.";
      else
      {
       var due=policy.Schedule.LatestDue(now,policy.EffectiveUtc,TimeZoneInfo.Local);
       var next=policy.Schedule.NextSlot(now,TimeZoneInfo.Local);
       backupTiming.Text=lastText+"\nNext scheduled backup: "+LocalTimestampConverter.Display(next)+"\nKeep last "+policy.Schedule.KeepCount+" automatic backups.";
       if(due.HasValue&&(latest==null||latest.CreatedUtc<due.Value))backupTiming.Text+="\nA scheduled backup is due; awaiting an available authorized session.";
      }
     }catch(Exception){feedback.Text="Backup history unavailable; review storage or access.";}
    }
    if(admin){var saveLocation=new Button{Content="Save backup location"};
     saveLocation.Click+=(_,_)=>Run(()=>{try{
      if(destinationSettings==null)throw new ArgumentException("Reload backup settings first.");
      if(string.Equals(destinationSettings.Root,backupRootInput.Text.Trim(),StringComparison.OrdinalIgnoreCase)){feedback.Text="Backup location unchanged.";return;}
      if(MessageBox.Show(this,"Use this new location for future backups? Previous backups remain at their original locations and are excluded from automatic cleanup at the new location.","Change backup storage",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
      S.ChangeManagedBackupDestination(destinationSettings.Revision,backupRootInput.Text.Trim(),true);LoadHistory();feedback.Text="Backup location saved. Use Backup now to create a copy in the new location.";
     }catch(ArgumentException ex){feedback.Text=ex.Message;}catch(Exception){feedback.Text="Backup location change not confirmed. Reload history before retrying.";}});backupRootActions.Children.Add(saveLocation);}
    var backup=new Button{Content="Backup now"};backup.Click+=(_,_)=>Run(()=>{try{var saved=S.CreateManagedBackup();feedback.Text="Backup saved and verified: "+saved.FileName;BackupHealth.Text="Backup verified "+LocalTimestampConverter.Display(saved.CreatedUtc);BackupHealth.Visibility=Visibility.Visible;LoadHistory();}catch(Exception){feedback.Text="Backup not confirmed. Check storage and history before retrying.";BackupHealth.Text="Backup needs attention";BackupHealth.Visibility=Visibility.Visible;}});bar.Children.Add(backup);
    var refresh=new Button{Content="Refresh history"};refresh.Click+=(_,_)=>Run(LoadHistory);bar.Children.Add(refresh);
    if(admin){var schedule=new Button{Content="Backup settings"};schedule.Click+=(_,_)=>Run(()=>{new BackupScheduleWindow(S){Owner=this}.ShowDialog();LoadHistory();});bar.Children.Add(schedule);}
    if(admin){history.SelectionChanged+=(_,_)=>restore.IsEnabled=history.SelectedItem is ManagedBackupReceipt selected&&selected.RetirementState=="Active";restore.Click+=(_,_)=>Run(()=>{if(history.SelectedItem is not ManagedBackupReceipt selected)return;if(MessageBox.Show(this,"Verify this backup into a new separate file? The active database will not be replaced.","Verify recovery",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;try{var result=S.VerifyManagedBackup(selected.FileName);feedback.Text=$"Isolated restore verified. Clients: {result.Clients}; projects: {result.Projects}. Active database unchanged. Saved: {result.Path}"+(result.WorkflowPreferencesPath==null?" — Older backup; company settings bundle unavailable.":" — Company settings bundle verified: "+result.WorkflowPreferencesPath);}catch(ArgumentException ex){feedback.Text=ex.Message;}catch(Exception){feedback.Text="Restore not confirmed. Review the selected backup.";}});bar.Children.Add(restore);var external=new Button{Content="Verify other backup (advanced)"};external.Click+=(_,_)=>Run(()=>RestoreBackup(this));bar.Children.Add(external);}
    p.Children.Add(bar);p.Children.Add(history);p.Children.Add(feedback);LoadHistory();
   }
   else
   {
    p.Children.Add(new TextBlock{Text="Keep confidential recovery copies in protected local storage and retain the verification hash separately.",TextWrapping=TextWrapping.Wrap});
    var backup=new Button{Content="Create backup"};backup.Click+=(_,_)=>Run(()=>CreateBackup(this));p.Children.Add(backup);
    if(admin){var restore=new Button{Content="Verify and restore to separate file"};restore.Click+=(_,_)=>Run(()=>RestoreBackup(this));p.Children.Add(restore);}
   }
  }
  DashboardPanel.Visibility=CrmPanel.Visibility=Visibility.Collapsed;ModuleHost.Content=new ScrollViewer{Content=p};ModuleHost.Visibility=Visibility.Visible;
 });
 void RestoreBackup(Window owner)
 {
  var open=new Microsoft.Win32.OpenFileDialog{Title="Select trusted recovery copy",Filter="Recovery copy (*.db)|*.db",CheckFileExists=true};if(open.ShowDialog(owner)!=true)return;
  var w=new Window{Owner=owner,Title="Restore to separate file",Width=570,Height=300,WindowStartupLocation=WindowStartupLocation.CenterOwner};var p=new StackPanel{Margin=new Thickness(16)};
  p.Children.Add(new TextBlock{Text="Enter the SHA-256 recorded when this recovery copy was made, from a trusted separate record. This never replaces the active database. Accounting credentials remain absent and posting held.",TextWrapping=TextWrapping.Wrap});
  p.Children.Add(new TextBlock{Text="Original verification hash (SHA-256)"});var hash=new TextBox{MaxLength=64};p.Children.Add(hash);var b=new Button{Content="Choose new destination and verify"};p.Children.Add(b);w.Content=p;
  b.Click+=(_,_)=>{try{var save=new Microsoft.Win32.SaveFileDialog{Title="New isolated restored database",Filter="SQLite database (*.db)|*.db",DefaultExt=".db",FileName="CRC-isolated-restore.db",AddExtension=true,OverwritePrompt=true};if(!S.IsProductionAcceptance&&save.ShowDialog(w)!=true)return;
   var result=S.IsProductionAcceptance?S.VerifyConfiguredAcceptanceBackup(open.FileName,hash.Text.Trim()):S.RestoreRecoveryCopyToNewFile(open.FileName,hash.Text.Trim(),save.FileName);
   MessageBox.Show(w,$"Isolated restore verified.\nClients: {result.Clients}; projects: {result.Projects}; historical projects: {result.HistoricalProjects}; document copies: {result.Documents}\nSHA-256: {result.Sha256}\nCurrent database remains unchanged.","Recovery",MessageBoxButton.OK,MessageBoxImage.Information);w.DialogResult=true;
  }catch(ArgumentException ex){MessageBox.Show(w,ex.Message);}catch(UnauthorizedAccessException){MessageBox.Show(w,"Access denied.");}catch(Exception){MessageBox.Show(w,"Restore failed; no success assumed.");}};
  w.ShowDialog();
 }
 void CreateBackup(Window owner)
 {
  if(!S.Can("Administration.RecoveryCopy"))throw new UnauthorizedAccessException();
  if(MessageBox.Show(owner,"This confidential backup contains firm records, password hashes and documents. Save only to protected local storage. Accounting credentials are removed. The active database remains unchanged.","Create backup",MessageBoxButton.OKCancel,MessageBoxImage.Warning)!=MessageBoxResult.OK)return;
  var dialog=new Microsoft.Win32.SaveFileDialog{Title="Save confidential recovery copy",Filter="SQLite recovery copy (*.db)|*.db",FileName="CRC-recovery-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".db",AddExtension=true,DefaultExt=".db",OverwritePrompt=true};
  if(!S.IsProductionAcceptance&&dialog.ShowDialog(owner)!=true)return;
  var result=S.IsProductionAcceptance?S.CreateConfiguredAcceptanceBackup():S.CreateRecoveryCopy(dialog.FileName);
  var receipt=new Window{Owner=owner,Title="Backup verified",Width=620,Height=340,WindowStartupLocation=WindowStartupLocation.CenterOwner};var p=new StackPanel{Margin=new Thickness(18)};
  p.Children.Add(new TextBlock{Text="Backup saved and verified. The active database is unchanged.",TextWrapping=TextWrapping.Wrap});p.Children.Add(new TextBlock{Text="Saved file"});p.Children.Add(new TextBox{Text=result.Path,IsReadOnly=true,TextWrapping=TextWrapping.Wrap});p.Children.Add(new TextBlock{Text=$"Size: {result.Bytes:N0} bytes"});p.Children.Add(new TextBlock{Text="Verification hash (keep in a separate trusted record)"});p.Children.Add(new TextBox{Text=result.Sha256,IsReadOnly=true,TextWrapping=TextWrapping.Wrap});p.Children.Add(new TextBlock{Text="Select and copy the hash before closing. The hash verifies integrity; it does not encrypt the backup.",TextWrapping=TextWrapping.Wrap});var done=new Button{Content="Done",IsDefault=true};done.Click+=(_,_)=>receipt.Close();p.Children.Add(done);receipt.Content=new ScrollViewer{Content=p};receipt.ShowDialog();
 }
 void ShowModulePage(Func<UserControl> factory)
 {
  if(!LeaveModule()||!CheckSession())return;
  var page=factory();
  if(!CheckSession())return;
  DashboardPanel.Visibility=CrmPanel.Visibility=Visibility.Collapsed;ModuleHost.Content=page;ModuleHost.Visibility=Visibility.Visible;
 }
 void Reports_Click(object sender,RoutedEventArgs e)=>Run(()=>{var access=S.ReadProjectReportAccess();if(!access.Operations&&!access.Financial)throw new UnauthorizedAccessException();ShowModulePage(()=>new ProjectReportsPage(S,this));});
 void Invoice_Click(object sender,RoutedEventArgs e)=>Run(()=>{if(!S.Can("Billing.Invoices.View")&&!S.Can("Billing.Rates"))throw new UnauthorizedAccessException();ShowModulePage(()=>new InvoicePreparationPage(S,this));});
 void Review_Click(object sender,RoutedEventArgs e)=>Run(()=>{if(!S.Can("Work.Review")&&!S.Can("Billing.Classify"))throw new UnauthorizedAccessException();ShowModulePage(()=>new WorkReviewPage(S,this));});
 void ShowSchedule(bool own)
 {
  if(own){if(!S.Can("Work.Own")||S.ReadOwnWorkProfileStatus().State!="Active")throw new UnauthorizedAccessException();}
  else if(!S.Can("Projects.Plan")||!S.Can("Projects.View")||!S.Can("Clients.View")||!S.Can("Employees.View"))throw new UnauthorizedAccessException();
  if(!LeaveModule()||!CheckSession())return;
  var page=new WorkSchedulePage(S,own,this);
  DashboardPanel.Visibility=CrmPanel.Visibility=Visibility.Collapsed;ModuleHost.Content=page;ModuleHost.Visibility=Visibility.Visible;
 }
 void Work_Click(object sender,RoutedEventArgs e)=>Run(()=>ShowSchedule(true));
 void Schedule_Click(object sender,RoutedEventArgs e)=>Run(()=>ShowSchedule(false));
 DateTimeOffset nextRequestRefresh=DateTimeOffset.MinValue;
 void RefreshEmployeeRequestAlerts()
 {
  nextRequestRefresh=DateTimeOffset.UtcNow.AddMinutes(1);
  EmployeeRequestsText.Text="";EmployeeRequestsPanel.Visibility=Visibility.Collapsed;EmployeeRequestsNav.IsEnabled=false;EmployeeRequestsNav.Content="Pending requests";
  if(!authenticated)return;
  try
  {
   if(!S.Can("Administration.Manage")||!S.Can("Employees.View")||!S.Can("Employees.Edit"))return;
   EmployeeRequestsNav.IsEnabled=true;
   var requests=S.ReadPendingEmployeeRequests();
   EmployeeRequestsNav.Content=requests.Count==0?"Pending requests":$"Pending requests ({requests.Count})";
   EmployeeRequestsText.Text=requests.Count==0?"No outstanding requests.":$"{requests.Count} outstanding employee requests require review.";
   EmployeeRequestsPanel.Visibility=Visibility.Visible;
  }
  catch(UnauthorizedAccessException){}
  catch(Exception){if(authenticated){EmployeeRequestsNav.Content="Pending requests (check)";EmployeeRequestsText.Text="Request status unavailable. Open the inbox to refresh.";EmployeeRequestsPanel.Visibility=Visibility.Visible;}}
 }
 void EmployeeRequests_Click(object sender,RoutedEventArgs e)=>Run(()=>{if(!S.Can("Administration.Manage")||!S.Can("Employees.View")||!S.Can("Employees.Edit"))throw new UnauthorizedAccessException();new EmployeeRequestInboxWindow(S){Owner=this}.ShowDialog();RefreshEmployeeRequestAlerts();});
 void RefreshLicenseReminders()
 {
  LicenseReminderText.Text="";LicenseReminderPanel.Visibility=Visibility.Collapsed;
  if(!authenticated)return;
  try{
   if(!S.Can("Employees.View"))return;
   var counts=S.ReadLicenseReminderCounts(DateOnly.FromDateTime(DateTime.Today));
   LicenseReminderText.Text=$"{counts.Expired} expired • {counts.DueToday} due today • {counts.Upcoming} due within the next 30 days. Recorded dates only; verify regulatory status separately.";
   LicenseReminderPanel.Visibility=counts.Expired+counts.DueToday+counts.Upcoming>0?Visibility.Visible:Visibility.Collapsed;
  }catch(UnauthorizedAccessException){}catch(Exception){if(authenticated){LicenseReminderText.Text="License reminder unavailable. Review the license register.";LicenseReminderPanel.Visibility=Visibility.Visible;}}
 }
 void LicenseReminder_Click(object sender,RoutedEventArgs e)=>Run(()=>{if(!S.Can("Employees.View"))throw new UnauthorizedAccessException();new LicenseExpiryWindow(S){Owner=this}.ShowDialog();RefreshLicenseReminders();});
 void Staff_Click(object sender,RoutedEventArgs e)=>Run(()=>{if(!S.Can("Administration.Manage")&&!S.Can("Employees.View"))throw new UnauthorizedAccessException();ShowModulePage(()=>new StaffPage(S,this));});
 void RequiredPassword_Click(object sender,RoutedEventArgs e)
 {
  if(setup||authenticated||locking||lockFault||operationDepth!=0)return;var w=new Window{Owner=this,Title="Change temporary password",Width=440,Height=290,WindowStartupLocation=WindowStartupLocation.CenterOwner};var p=new StackPanel{Margin=new Thickness(18)};p.Children.Add(new TextBlock{Text="Enter current temporary password on the sign-in screen first. Choose a different permanent password." ,TextWrapping=TextWrapping.Wrap});var next=new PasswordBox{MaxLength=256};var confirm=new PasswordBox{MaxLength=256};p.Children.Add(new TextBlock{Text="New password (14–256 characters)"});p.Children.Add(next);p.Children.Add(new TextBlock{Text="Confirm"});p.Children.Add(confirm);var b=new Button{Content="Change password"};p.Children.Add(b);w.Content=p;
  b.Click+=(_,_)=>{try{if(next.Password!=confirm.Password)throw new ArgumentException("Passwords do not match.");if(S.ChangeRequiredPassword(Username.Text,Password.Password,next.Password)){w.DialogResult=true;}else MessageBox.Show(w,"Password change unsuccessful. Verify temporary credentials or try later.");}catch(ArgumentException ex){MessageBox.Show(w,ex.Message);}catch(Exception){MessageBox.Show(w,"Password change failed.");}finally{next.Clear();confirm.Clear();}};
  if(w.ShowDialog()==true)LoginMessage.Text="Password changed. Sign in with your new password.";Password.Clear();
 }
 void Engagement_Click(object sender,RoutedEventArgs e)=>Run(()=>{
  if(!S.Can("Clients.View")||(!S.Can("Engagements.View")&&!S.Can("Projects.View")))throw new UnauthorizedAccessException();
  if(ModuleHost.Visibility==Visibility.Visible&&ReferenceEquals(ModuleHost.Content,engagementPage))return;
  if(!LeaveModule()||!CheckSession())return;
  engagementPage??=new EngagementPage(S,this);engagementPage.RefreshPage();
  DashboardPanel.Visibility=CrmPanel.Visibility=Visibility.Collapsed;ModuleHost.Content=engagementPage;ModuleHost.Visibility=Visibility.Visible;
 });
 void Accounting_Click(object sender,RoutedEventArgs e)=>Run(()=>{if(!S.CanTestAccountingConnection())throw new UnauthorizedAccessException();new AccountingConnectionWindow(S){Owner=this}.ShowDialog();});
 void Dashboard_Click(object sender,RoutedEventArgs e)=>Run(Dashboard);
 void Crm_Click(object sender,RoutedEventArgs e)=>Run(()=>{if(!LeaveModule())return;DashboardPanel.Visibility=Visibility.Collapsed;CrmPanel.Visibility=Visibility.Visible;RefreshClients();});
 void Search_Changed(object sender,TextChangedEventArgs e){if(service!=null&&CrmPanel?.Visibility==Visibility.Visible)Run(()=>RefreshClients());}
 void RefreshClients(long? select=null){ClientGrid.ItemsSource=null;ContactGrid.ItemsSource=null;var rows=S.SearchClients(Search.Text);ClientGrid.ItemsSource=rows;if(select!=null)ClientGrid.SelectedItem=rows.FirstOrDefault(x=>x.Id==select);NewClientButton.IsEnabled=S.Can("Clients.Edit");UpdateContacts();}
 void Client_Changed(object sender,SelectionChangedEventArgs e){if(service!=null&&CrmPanel?.Visibility==Visibility.Visible)Run(UpdateContacts);}
 void Contact_Changed(object sender,SelectionChangedEventArgs e){if(service!=null&&CrmPanel?.Visibility==Visibility.Visible)Run(UpdateButtons);}
 void UpdateButtons(){var client=ClientGrid.SelectedItem as Client;EditClientButton.IsEnabled=client!=null&&S.Can("Clients.Edit");var edit=client?.Status=="Active"&&S.Can("Contacts.View")&&S.Can("Contacts.Edit");NewContactButton.IsEnabled=edit;EditContactButton.IsEnabled=edit&&ContactGrid.SelectedItem is Contact;}
 void UpdateContacts(){var client=ClientGrid.SelectedItem as Client;ContactGrid.ItemsSource=null;ContactsHeading.Text=client==null?"Select a client to view contacts":$"Contacts · {client.DisplayName}";if(client!=null&&S.Can("Contacts.View"))ContactGrid.ItemsSource=S.Contacts(client.Id);UpdateButtons();}
 void NewClient_Click(object sender,RoutedEventArgs e)=>Run(()=>EditClient(null));
 void EditClient_Click(object sender,RoutedEventArgs e)=>Run(()=>{if(ClientGrid.SelectedItem is Client x)EditClient(x);});
 void EditClient(Client? x){if(!S.Can("Clients.Edit"))throw new UnauthorizedAccessException();var fields=new (string,string)[]{("Client type",x?.Type??"Business / Company"),("Company",x?.Company??""),("First name",x?.First??""),("Last name",x?.Last??""),("Email",x?.Email??""),("Phone",x?.Phone??""),("Address 1",x?.Address1??""),("Address 2",x?.Address2??""),("City",x?.City??""),("State",x?.State??""),("ZIP",x?.Zip??""),("Notes",x?.Notes??""),("Status (Active / Inactive)",x?.Status??"Active")};long? savedId=null;if(EditDialog(x==null?"New client":"Edit client",fields,v=>{savedId=S.SaveClient(new Client(x?.Id??0,x?.Number??"",v[0],v[1],v[2],v[3],v[4],v[5],v[6],v[7],v[8],v[9],v[10],v[11],v[12]));})){Search.Text="";RefreshClients(savedId);}}
 void NewContact_Click(object sender,RoutedEventArgs e)=>Run(()=>EditContact(null));
 void EditContact_Click(object sender,RoutedEventArgs e)=>Run(()=>{if(ContactGrid.SelectedItem is Contact x)EditContact(x);});
 void EditContact(Contact? x){if(ClientGrid.SelectedItem is not Client client)return;if(!S.Can("Contacts.Edit"))throw new UnauthorizedAccessException();var fields=new (string,string)[]{("First name",x?.First??""),("Last name",x?.Last??""),("Title",x?.Title??""),("Email",x?.Email??""),("Phone",x?.Phone??""),("Primary (Yes / No)",x?.Primary==true?"Yes":"No")};if(EditDialog("Contact · "+client.DisplayName,fields,v=>{if(!string.Equals(v[5],"Yes",StringComparison.OrdinalIgnoreCase)&&!string.Equals(v[5],"No",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Enter Yes or No for Primary.");S.SaveContact(new Contact(x?.Id??0,client.Id,v[0],v[1],v[2],v[3],v[4],string.Equals(v[5],"Yes",StringComparison.OrdinalIgnoreCase)));}))UpdateContacts();}
 bool EditDialog(string title,(string Label,string Value)[] fields,Action<string[]> save){var dialog=new Window{Owner=this,Title=title,Width=480,Height=Math.Min(710,150+fields.Length*64),WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,Background=System.Windows.Media.Brushes.White};var panel=new DockPanel{Margin=new Thickness(20)};var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};DockPanel.SetDock(footer,Dock.Bottom);var ok=new Button{Content="Save",IsDefault=true};var cancel=new Button{Content="Cancel",IsCancel=true};footer.Children.Add(ok);footer.Children.Add(cancel);panel.Children.Add(footer);var stack=new StackPanel();var getters=new List<Func<string>>();foreach(var (label,value) in fields){stack.Children.Add(new TextBlock{Text=label});string[]? choices=label=="Client type"?PracticeManager.Core.Validation.ClientTypes.ToArray():label.StartsWith("Status (")?new[]{"Active","Inactive"}:label.StartsWith("Primary (")?new[]{"Yes","No"}:null;if(choices!=null){var combo=new ComboBox{ItemsSource=choices,SelectedItem=value,Margin=new Thickness(0,3,0,8),Padding=new Thickness(7)};getters.Add(()=>combo.SelectedItem as string??"");stack.Children.Add(combo);}else{var isPhone=label=="Phone";var box=new TextBox{Text=isPhone?PracticeManager.Core.Validation.PhoneForDisplay(value):value};if(isPhone){box.MaxLength=40;box.ToolTip="10 digits, optional +1; format (XXX)XXX-XXXX";box.LostFocus+=(_,_)=>{box.Text=PracticeManager.Core.Validation.PhoneForDisplay(box.Text);};}getters.Add(()=>isPhone?PracticeManager.Core.Validation.Phone(box.Text):box.Text);stack.Children.Add(box);}}panel.Children.Add(new ScrollViewer{Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});dialog.Content=panel;ok.Click+=(_,_)=>{try{save(getters.Select(g=>g()).ToArray());dialog.DialogResult=true;}catch(ArgumentException ex){MessageBox.Show(dialog,ex.Message,"Check entry");}catch(UnauthorizedAccessException){MessageBox.Show(dialog,"Permission denied.");}catch(Exception){MessageBox.Show(dialog,"Operation failed; refresh the register before retrying.");}};return dialog.ShowDialog()==true;}
}
