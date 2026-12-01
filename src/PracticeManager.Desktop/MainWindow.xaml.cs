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
 string? selectedInitialAdministration;
 readonly DispatcherTimer sessionGuard=new(){Interval=TimeSpan.FromSeconds(5)};
 bool authenticated,locking,lockFault,renewService;
 int operationDepth;
 string? accessStamp;
 EngagementPage? engagementPage;
 DateTimeOffset nextManagedBackupCheck;
 LocalPractice S=>service??throw new InvalidOperationException("Local store unavailable.");
 public MainWindow():this(null,null){}
 internal MainWindow(string[]? syntheticArguments,string? syntheticProfile){InitializeComponent();sessionGuard.Tick+=(_,_)=>{if(CheckSession()){TryManagedBackup();if(operationDepth==0&&DateTimeOffset.UtcNow>=nextRequestRefresh)RefreshEmployeeRequestAlerts();}};InputManager.Current.PreProcessInput+=OnSessionInput;Activated+=(_,_)=>CheckSession();Closed+=(_,_)=>{sessionGuard.Stop();InputManager.Current.PreProcessInput-=OnSessionInput;service?.Logout();};try{var args=syntheticArguments??Environment.GetCommandLineArgs().Skip(1).ToArray();if(syntheticArguments!=null&&(!args.SequenceEqual(new[]{"--configured-acceptance-new"})||string.IsNullOrWhiteSpace(syntheticProfile)))throw new ArgumentException("Explicit synthetic UI test required.");if(Application.Current is App app&&app.ProductionAuthorization!=null){productionAuthorization=app.ProductionAuthorization;StartInstalledPractice();return;}if(args.SequenceEqual(new[]{"--workspace-acceptance-new"})){StartWorkspaceSetup();return;}if(args.Length==2&&args[0]=="--workspace-acceptance-session"){workspaceSetupAcceptance=true;ShowWorkspaceSession(WorkspaceSetupAcceptance.Reopen(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),args[1]));return;}if(args.Length>0&&args[0] is "--production-acceptance-new" or "--production-acceptance-session" or "--configured-acceptance-new" or "--configured-acceptance-session"){var session=ProductionAcceptanceStartup.Open(syntheticProfile??Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),args);productionAcceptanceId=session.SessionId;configured54Acceptance=args[0].StartsWith("--configured-acceptance-",StringComparison.Ordinal);service=session.Service;var acceptanceLabel=configured54Acceptance?"SYNTHETIC CONFIGURED ACCEPTANCE 54":"SYNTHETIC PRODUCTION ACCEPTANCE";Title="CRC Practice Manager — "+acceptanceLabel+" — "+productionAcceptanceId;BuildLabel.Text=acceptanceLabel+" · "+productionAcceptanceId;Status.Text=AcceptanceStatus();ShowLogin();LoginMessage.Text="Synthetic test data only. Retain the session ID to reopen.";return;}workspace=DevelopmentWorkspace.Resolve(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),Environment.GetCommandLineArgs().Skip(1).ToArray(),out var freshDev);if(workspace.IsAcceptance){Title="CRC Practice Manager — "+(workspace.IsIntegratedAcceptance?"SYNTHETIC INTEGRATED ACCEPTANCE":workspace.IsDocumentAcceptance?"SYNTHETIC DOCUMENT ACCEPTANCE":workspace.IsBudgetAcceptance?"SYNTHETIC BUDGET ACCEPTANCE":"SYNTHETIC ACCEPTANCE")+" — "+workspace.AcceptanceId;BuildLabel.Text=(workspace.IsIntegratedAcceptance?"SYNTHETIC INTEGRATED ACCEPTANCE":workspace.IsDocumentAcceptance?"SYNTHETIC DOCUMENT ACCEPTANCE":workspace.IsBudgetAcceptance?"SYNTHETIC BUDGET ACCEPTANCE":"SYNTHETIC ACCEPTANCE")+" · "+workspace.AcceptanceId;Status.Text=AcceptanceStatus();}service=workspace.IsIntegratedAcceptance?LocalPractice.OpenIntegratedAcceptance(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),workspace.AcceptanceId!,args.SequenceEqual(new[]{"--integrated-acceptance-new"})):workspace.IsDocumentAcceptance?LocalPractice.OpenDocumentAcceptance(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),workspace.AcceptanceId!,Environment.GetCommandLineArgs().Skip(1).SequenceEqual(new[]{"--document-acceptance-new"})):workspace.IsBudgetAcceptance?LocalPractice.OpenBudgetAcceptance(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),workspace.AcceptanceId!,Environment.GetCommandLineArgs().Skip(1).SequenceEqual(new[]{"--budget-acceptance-new"})):workspace.IsAcceptance&&Environment.GetCommandLineArgs().Skip(1).SequenceEqual(new[]{"--acceptance-new"})?new LocalPractice(workspace.DatabasePath):freshDev?LocalPractice.InitializeDefaultDevelopmentWorkspace(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),workspace):LocalPractice.ReopenDevelopmentWorkspace(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),workspace);ShowLogin();if(workspace.IsAcceptance)LoginMessage.Text="Synthetic test data only. Session ID is in the title; retain it to reopen."; }catch(ArgumentException e){LoginMessage.Text=e.Message;LoginButton.IsEnabled=false;RequiredPasswordButton.IsEnabled=false;}catch(Exception){LoginMessage.Text="Cannot open requested workspace. No fallback database opened.";LoginButton.IsEnabled=false;RequiredPasswordButton.IsEnabled=false;}}
 void StartInstalledPractice()
 {
  var state=InstalledPracticeStartup.Open(productionAuthorization!);
  Title="CRC Practice Manager";BuildLabel.Text="NATIVE WINDOWS · LOCAL PRACTICE";
  Status.Text=AcceptanceStatus();
  if(!state.NeedsSetup){service=state.Service;ShowLogin();return;}
  SetupInstructions.Text="Choose separate project, administrative and backup locations. Existing files will not be moved or deleted.";
  SetupAdministrativePanel.Visibility=Visibility.Visible;SetupProjectsPath.IsReadOnly=SetupBackupsPath.IsReadOnly=false;
  SetupAdministrationPath.Text=Path.Combine(Path.GetDirectoryName(state.Projects)!,"CRC Practice Manager Administration");
  SetupBackupInstructions.Text="Keep a separate protected backup on another supported fixed drive. A copy on the same disk is not disaster recovery.";
  SetupProjectsPath.Text=state.Projects;SetupBackupsPath.Text=state.Backups;
  LoginPanel.Visibility=Visibility.Collapsed;WorkspaceSetupPanel.Visibility=Visibility.Visible;
 }
 void BrowseInstalled(TextBox field,string name)
 {
  var picker=new Microsoft.Win32.OpenFolderDialog{Title="Choose the exact folder for "+name,Multiselect=false};
  if(picker.ShowDialog(this)!=true)return;
  field.Text=picker.FolderName;WorkspaceSetupMessage.Text="";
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
 void BrowseInitialLocation(TextBox field,string label)
 {
  if(!setup||(!IsProduction&&!configured54Acceptance))return;
  var picker=new Microsoft.Win32.OpenFolderDialog{Title="Choose the exact "+label+" folder",Multiselect=false};
  if(Directory.Exists(field.Text))picker.InitialDirectory=field.Text;
  if(picker.ShowDialog(this)==true){field.Text=picker.FolderName;LoginMessage.Text="";}
 }
 void BrowseInitialProjects_Click(object sender,RoutedEventArgs e)=>BrowseInitialLocation(InitialProjectStorage,"project files");
 void BrowseInitialAdministration_Click(object sender,RoutedEventArgs e)=>BrowseInitialLocation(InitialAdminStorage,"administrative documents");
 void BrowseInitialBackups_Click(object sender,RoutedEventArgs e)=>BrowseInitialLocation(InitialBackupStorage,"backup");
 void BrowseSetupAdministration_Click(object sender,RoutedEventArgs e){if(IsProduction)BrowseInstalled(SetupAdministrationPath,"administrative documents");}
 void BrowseSetupBackups_Click(object sender,RoutedEventArgs e)
 {if(IsProduction)BrowseInstalled(SetupBackupsPath,"CRC Practice Manager Backups");else if(preparedWorkspace!=null)BrowsePrepared(SetupBackupsPath,preparedWorkspace.Backups);}
 void CancelWorkspaceSetup_Click(object sender,RoutedEventArgs e)=>Close();
 void CompleteWorkspaceSetup_Click(object sender,RoutedEventArgs e)
 {
  if((!IsProduction&&preparedWorkspace==null)||service!=null)return;
  var checks=new List<(Control Field,bool Valid,string Message)>{(SetupProjectsPath,RequiredFields.Present(SetupProjectsPath),"Enter project files location."),(SetupBackupsPath,RequiredFields.Present(SetupBackupsPath),"Enter backup location.")};if(IsProduction)checks.Add((SetupAdministrationPath,RequiredFields.Present(SetupAdministrationPath),"Enter administrative documents location."));foreach(var field in new[]{SetupProjectsPath,SetupBackupsPath,SetupAdministrationPath})RequiredFields.Register(field,()=>RequiredFields.Present(field),"Enter storage location.");if(!RequiredFields.Check(WorkspaceSetupMessage,checks.ToArray()))return;
  CompleteWorkspaceSetup.IsEnabled=false;
  try
  {
   if(IsProduction){selectedInitialAdministration=InstalledPracticeStartup.ReviewInitialAdministrativeDirectory(productionAuthorization!,SetupProjectsPath.Text,SetupAdministrationPath.Text,SetupBackupsPath.Text);service=InstalledPracticeStartup.Create(productionAuthorization!,SetupProjectsPath.Text,SetupBackupsPath.Text);WorkspaceSetupPanel.Visibility=Visibility.Collapsed;ShowLogin();return;}
   var session=WorkspaceSetupAcceptance.Complete(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    preparedWorkspace!.SessionId,SetupProjectsPath.Text,SetupBackupsPath.Text);
   ShowWorkspaceSession(session);
   preparedWorkspace=null;
  }
  catch(ArgumentException ex) when(IsProduction&&service==null&&selectedInitialAdministration==null)
  {WorkspaceSetupMessage.Text=ex.Message;CompleteWorkspaceSetup.IsEnabled=true;}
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
 void ShowLogin(){RequiredFields.Register(Firm,()=>!string.IsNullOrWhiteSpace(Firm.Text),"Enter company name.");RequiredFields.Register(Prefix,()=>!string.IsNullOrWhiteSpace(Prefix.Text)&&Prefix.Text.Trim().All(char.IsAsciiLetterOrDigit),"Enter an alphanumeric client prefix.");RequiredFields.Register(Username,()=>!string.IsNullOrWhiteSpace(Username.Text),"Enter username.");RequiredFields.Register(Password,()=>Password.Password.Length>=(setup?14:1),"Enter password.");RequiredFields.Register(Confirm,()=>Confirm.Password.Length>0&&Confirm.Password==Password.Password,"Confirm password.");RequiredFields.Register(FirmComplianceChoice,()=>FirmComplianceChoice.SelectedItem!=null,"Select conflict screening policy.");foreach(var field in new[]{InitialProjectStorage,InitialAdminStorage,InitialBackupStorage})RequiredFields.Register(field,()=>!string.IsNullOrWhiteSpace(field.Text),"Enter a storage location.");S.Logout();Workspace.Visibility=Visibility.Collapsed;SignOut.Visibility=Visibility.Collapsed;LoginPanel.Visibility=Visibility.Visible;setup=!S.IsInitialized();InitialAdminStoragePanel.Visibility=setup&&(IsProduction||configured54Acceptance)?Visibility.Visible:Visibility.Collapsed;if(InitialAdminStoragePanel.Visibility==Visibility.Visible){var locations=S.SuggestedInitialStorageLocations();InitialProjectStorage.Text=locations.Projects;InitialAdminStorage.Text=selectedInitialAdministration??locations.Administration;InitialBackupStorage.Text=locations.Backups;InitialAutoProject.IsChecked=InitialAutoAdmin.IsChecked=InitialOrganizeByYear.IsChecked=true;}ComplianceSetupPanel.Visibility=setup&&(IsProduction||configured54Acceptance||workspace?.IsIntegratedAcceptance==true)?Visibility.Visible:Visibility.Collapsed;RequiredPasswordButton.Visibility=Visibility.Collapsed;SetupPanel.Visibility=ConfirmPanel.Visibility=setup?Visibility.Visible:Visibility.Collapsed;LoginHeading.Text=setup?"Set up your practice":"Sign in";LoginButton.Content=setup?"Create company":"Sign in";Password.Clear();Confirm.Clear();LoginMessage.Text="";Username.Focus();UpdateLoginAvailability();}
 void Login_Click(object sender,RoutedEventArgs e){if(authenticated||locking||lockFault||operationDepth!=0)return;try{if(renewService){if(IsProduction){service=InstalledPracticeStartup.Open(productionAuthorization!).Service??throw new InvalidOperationException("Existing practice required.");}else if(productionAcceptanceId!=null){service=workspaceSetupAcceptance?WorkspaceSetupAcceptance.Reopen(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),productionAcceptanceId).Service:ProductionAcceptanceStartup.Open(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),new[]{configured54Acceptance?"--configured-acceptance-session":"--production-acceptance-session",productionAcceptanceId}).Service;}else{workspace=workspace!.RevalidateExisting(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));service=workspace.IsIntegratedAcceptance?LocalPractice.OpenIntegratedAcceptance(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),workspace.AcceptanceId!,false):workspace.IsDocumentAcceptance?LocalPractice.OpenDocumentAcceptance(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),workspace.AcceptanceId!,false):workspace.IsBudgetAcceptance?LocalPractice.OpenBudgetAcceptance(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),workspace.AcceptanceId!,false):LocalPractice.ReopenDevelopmentWorkspace(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),workspace);}renewService=false;}if(setup){var checks=new List<(Control Field,bool Valid,string Message)>{(Firm,!string.IsNullOrWhiteSpace(Firm.Text),"Enter company name."),(Prefix,!string.IsNullOrWhiteSpace(Prefix.Text)&&Prefix.Text.Trim().All(char.IsAsciiLetterOrDigit),"Enter an alphanumeric client prefix."),(Username,!string.IsNullOrWhiteSpace(Username.Text),"Enter username."),(Password,Password.Password.Length>=14,"Enter a password of at least 14 characters."),(Confirm,Confirm.Password.Length>0&&Confirm.Password==Password.Password,"Confirm password.")};if(IsProduction||configured54Acceptance||workspace?.IsIntegratedAcceptance==true)checks.Add((FirmComplianceChoice,FirmComplianceChoice.SelectedItem!=null,"Select conflict screening policy."));if(IsProduction||configured54Acceptance){checks.Add((InitialProjectStorage,!string.IsNullOrWhiteSpace(InitialProjectStorage.Text),"Enter project files location."));checks.Add((InitialAdminStorage,!string.IsNullOrWhiteSpace(InitialAdminStorage.Text),"Enter administrative documents location."));checks.Add((InitialBackupStorage,!string.IsNullOrWhiteSpace(InitialBackupStorage.Text),"Enter backup location."));}if(!RequiredFields.Check(LoginMessage,checks.ToArray()))return;if(Password.Password!=Confirm.Password)throw new ArgumentException("Passwords do not match.");if(IsProduction||configured54Acceptance||workspace?.IsIntegratedAcceptance==true){if(FirmComplianceChoice.SelectedItem is not ComboBoxItem choice||choice.Tag is not string mode)throw new ArgumentException("Select Standard or Enhanced conflict screening.");S.BootstrapConfiguredFirm(Firm.Text,Username.Text,Password.Password,Prefix.Text,mode,automaticProjectFolders:(IsProduction||configured54Acceptance)&&InitialAutoProject.IsChecked==true,administrativeRoot:(IsProduction||configured54Acceptance)?InitialAdminStorage.Text.Trim():null,automaticAdministrativeFolders:InitialAutoAdmin.IsChecked==true,initialProjectRoot:(IsProduction||configured54Acceptance)?InitialProjectStorage.Text.Trim():null,initialBackupRoot:(IsProduction||configured54Acceptance)?InitialBackupStorage.Text.Trim():null,initialOrganizeByYear:InitialOrganizeByYear.IsChecked==true);}else S.Bootstrap(Firm.Text,Username.Text,Password.Password,Prefix.Text);setup=false;ShowLogin();LoginMessage.Text="Company created. Sign in with your new credentials.";return;}if(!RequiredFields.Check(LoginMessage,(Username,!string.IsNullOrWhiteSpace(Username.Text),"Enter username."),(Password,Password.Password.Length>0,"Enter password.")))return;var signIn=S.InteractiveSignIn(Username.Text,Password.Password);if(signIn==SignInResult.PasswordChangeRequired){ShowRequiredPasswordChange(Username.Text,Password.Password);return;}if(signIn!=SignInResult.Authenticated){LoginMessage.Text="Sign-in unsuccessful. Check credentials or try later.";return;}authenticated=true;accessStamp=S.ReadSessionAccessStamp();FirmLabel.Text=S.FirmName();RefreshIdentity();CrmNav.IsEnabled=S.Can("Clients.View");AccountingNav.IsEnabled=(S.UsesInstalledReadOnlyAccounting||(!IsProduction&&productionAcceptanceId==null))&&S.CanTestAccountingConnection();EngagementNav.IsEnabled=S.Can("Clients.View")&&(S.Can("Engagements.View")||S.Can("Projects.View"));StaffNav.IsEnabled=S.Can("Administration.Manage")||S.Can("Employees.View");WorkNav.IsEnabled=S.Can("Work.Own");ScheduleNav.IsEnabled=S.Can("Projects.Plan")&&S.Can("Projects.View")&&S.Can("Clients.View")&&S.Can("Employees.View");TimeNav.IsEnabled=S.Can("Work.Own");ReviewNav.IsEnabled=S.Can("Work.Review")||S.Can("Billing.Classify");InvoiceNav.IsEnabled=S.Can("Billing.Invoices.View");var reportAccess=S.ReadProjectReportAccess();ReportsNav.IsEnabled=reportAccess.Operations||reportAccess.Financial||S.CanReadEmployeeTimeReport();CompanyNav.IsEnabled=S.Can("Administration.RecoveryCopy")||S.Can("Administration.Manage");LegacyNav.IsEnabled=!IsProduction&&productionAcceptanceId==null&&S.Can("Administration.LegacyCrmImport")&&S.Can("Administration.Manage");HistoricalNav.IsEnabled=!IsProduction&&productionAcceptanceId==null&&S.Can("HistoricalProjects.View")&&S.Can("Clients.View");AdvancedNav.IsExpanded=false;AdvancedNav.Visibility=new[]{AccountingNav,CompanyNav,LegacyNav,HistoricalNav}.Any(b=>b.IsEnabled)?Visibility.Visible:Visibility.Collapsed;Dashboard();if(CheckSession()){LoginPanel.Visibility=Visibility.Collapsed;Workspace.Visibility=Visibility.Visible;SignOut.Visibility=Visibility.Visible;nextManagedBackupCheck=DateTimeOffset.UtcNow.AddSeconds(30);sessionGuard.Start();}}catch(ArgumentException ex){if(authenticated)LockSession("Sign-in setup failed. Sign in again.");else LoginMessage.Text=ex.Message;}catch(Exception){if(authenticated)LockSession("Sign-in setup failed. Sign in again.");else LoginMessage.Text="Operation failed. Check the local development database.";}finally{Password.Clear();Confirm.Clear();}}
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
  TextBox Field(string label,int length,string value=""){var box=new TextBox{MaxLength=length,Text=value};RequiredFields.Add(p,label,box,label is "First name" or "Last name");return box;}
  var first=Field("First name",60);var last=Field("Last name",60);var email=Field("Email (optional)",150);var title=Field("Job title (optional)",100);var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};p.Children.Add(feedback);var save=new Button{Content="Save profile"};p.Children.Add(save);w.Content=new ScrollViewer{Content=p};
  save.Click+=(_,_)=>{try{if(!RequiredFields.CheckRegistered(feedback,p))return;S.CreateOwnEmployeeProfile(new(first.Text,last.Text,email.Text,title.Text,true));w.DialogResult=true;}catch(ArgumentException ex){MessageBox.Show(w,ex.Message);}catch(UnauthorizedAccessException){w.DialogResult=false;}catch(Exception){MessageBox.Show(w,"Profile not confirmed. Close and refresh before retrying.");}};
  w.ShowDialog();if(authenticated){RefreshWorkProfile();RefreshIdentity();}
 });
 void RefreshAttendance(string? result=null)
 {
  ClockInButton.IsEnabled=ClockOutButton.IsEnabled=false;AttendanceStatus.Text="Attendance unavailable.";
  if(!authenticated||!S.Can("Work.Own")||S.ReadOwnWorkProfileStatus().State!="Active"){AttendancePanel.Visibility=Visibility.Collapsed;return;}
  var open=S.ReadMyOpenAttendance();var enabled=S.ReadAttendancePreference().Enabled;DashboardClocks.Visibility=AttendanceStatus.Visibility=Visibility.Visible;ClockInButton.IsEnabled=enabled&&open==null;ClockOutButton.IsEnabled=open!=null;EnableAttendanceButton.Visibility=!enabled&&S.Can("Administration.Manage")?Visibility.Visible:Visibility.Collapsed;
  var state=open!=null?"Clocked in since "+open.ClockIn.ToLocalTime().ToString("g"):enabled?"Clocked out":S.Can("Administration.Manage")?"Clock in/out is disabled. Enable it here to start tracking attendance.":"Clock in/out is disabled by your company. Ask your administrator to enable it.";
  AttendanceStatus.Text=(result==null?"":result+" — ")+state;
 }
 void EnableAttendance_Click(object sender,RoutedEventArgs e)=>Run(()=>{if(!S.Can("Administration.Manage"))throw new UnauthorizedAccessException();var preference=S.ReadAttendancePreference();if(!preference.Enabled)S.SaveAttendancePreference(preference.Revision,true);RefreshAttendance("Attendance tracking enabled");});
 void ClockIn_Click(object sender,RoutedEventArgs e)=>Run(()=>{if(!S.ReadAttendancePreference().Enabled)throw new ArgumentException("Optional attendance tracking is disabled by the company.");RefreshAttendance(S.ClockIn());});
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
 void RecordExpense_Click(object sender,RoutedEventArgs e)=>Run(()=>OpenDashboardTimeEntry("expense"));
 void RequestTimeOff_Click(object sender,RoutedEventArgs e)=>Run(()=>{if(!S.Can("Work.Own"))throw new UnauthorizedAccessException();new EmployeeRequestsWindow(S,openTimeOff:true){Owner=this}.ShowDialog();RefreshEmployeeRequestAlerts();});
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
  var settings=S.ReadConfiguredFolderPreferences();var backupSettings=S.ReadBackupDestinationSettings();
  var content=new StackPanel{Margin=new Thickness(4)};
  panel.Children.Add(new TextBlock{Text="Storage settings",FontSize=20,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,12,0,4)});
  TextBox PathField(string label,string value){content.Children.Add(RequiredFields.Label(label));var row=new DockPanel();var field=new TextBox{Text=value,TextWrapping=TextWrapping.Wrap};var browse=new Button{Content="Browse..."};DockPanel.SetDock(browse,Dock.Right);row.Children.Add(browse);row.Children.Add(field);browse.Click+=(_,_)=>{var picker=new Microsoft.Win32.OpenFolderDialog{Title=label};if(picker.ShowDialog(this)==true)field.Text=picker.FolderName;};content.Children.Add(row);RequiredFields.Register(field,()=>!string.IsNullOrWhiteSpace(field.Text),"Enter "+label+".");return field;}
  var currentRoot=PathField("Project files location",S.ReadConfiguredProjectRoot());
  var adminRoot=PathField("Administrative documents location",settings.AdministrativeRoot??"");
  var backupRoot=PathField("Backup location",backupSettings.Root);
  var automatic=new CheckBox{Content="Automatically create engineering project folders",IsChecked=settings.Automatic};content.Children.Add(automatic);
  var autoAdmin=new CheckBox{Content="Automatically create administrative folders",IsChecked=settings.AutomaticAdministrativeFolders};content.Children.Add(autoAdmin);
  var byYear=new CheckBox{Content="Organize new project folders by year",IsChecked=settings.OrganizeByYear};content.Children.Add(byYear);
  content.Children.Add(new TextBlock{Text="Existing project and administrative files and backup receipts stay in their original locations. New locations must be separate, dedicated and protected.",TextWrapping=TextWrapping.Wrap});
  var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};var save=new Button{Content="Save settings"};
  save.Click+=(_,_)=>Run(()=>{try{if(!RequiredFields.CheckRegistered(feedback,content))return;if(MessageBox.Show(this,"Save these storage settings? Existing files will not be moved or deleted.","Storage settings",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;var saved=S.SaveUnifiedStorageSettings(settings.Revision,backupSettings.Revision,currentRoot.Text,adminRoot.Text,backupRoot.Text,automatic.IsChecked==true,autoAdmin.IsChecked==true,byYear.IsChecked==true,true);settings=saved.Folders;backupSettings=saved.Backup;currentRoot.Text=S.ReadConfiguredProjectRoot();adminRoot.Text=settings.AdministrativeRoot;backupRoot.Text=backupSettings.Root;feedback.Text="Storage settings saved. Refresh backup history to see the new location.";}catch(ArgumentException ex){feedback.Text=ex.Message;}catch(Exception){feedback.Text="Settings save not confirmed. Reopen Company & backups before retrying.";save.IsEnabled=false;}});
  content.Children.Add(save);content.Children.Add(feedback);panel.Children.Add(content);
  var templatePanel=new StackPanel{Margin=new Thickness(4)};templatePanel.Children.Add(new TextBlock{Text="Preferred folder names — one per line. Existing folders remain unchanged.",TextWrapping=TextWrapping.Wrap});
  var names=new TextBox{AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Height=170,Text=string.Join("\n",settings.Template.Where(x=>x.IncludedByDefault).Select(x=>x.Name))};templatePanel.Children.Add(names);
  var templateFeedback=new TextBlock{TextWrapping=TextWrapping.Wrap};var defaults=new Button{Content="Use suggested names"};defaults.Click+=(_,_)=>names.Text=string.Join("\n",ProjectFolderTemplate.Defaults.Where(x=>x.IncludedByDefault).Select(x=>x.Name));templatePanel.Children.Add(defaults);
  var saveTemplate=new Button{Content="Save folder template"};saveTemplate.Click+=(_,_)=>Run(()=>{try{var template=names.Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(n=>new ProjectFolderTemplateItem(n.Trim(),true)).Where(n=>n.Name.Length>0).ToArray();settings=S.SaveConfiguredFolderPreferences(settings.Revision,settings.Automatic,template,settings.OrganizeByYear);templateFeedback.Text="Folder template saved.";}catch(ArgumentException ex){templateFeedback.Text=ex.Message;}});templatePanel.Children.Add(saveTemplate);templatePanel.Children.Add(templateFeedback);panel.Children.Add(new Expander{Header="Folder template (optional)",Content=templatePanel});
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
  if(admin&&recovery&&S.IsProductionAcceptance)AddProjectFolderSettings(p);
  if(admin){var pay=new Button{Content="Pay period settings"};pay.Click+=(_,_)=>Run(()=>new PayPeriodSettingsWindow(S){Owner=this}.ShowDialog());p.Children.Add(pay);
   var attendance=S.ReadAttendancePreference();var enabled=new CheckBox{Content="Enable optional clock in / clock out",IsChecked=attendance.Enabled};p.Children.Add(enabled);p.Children.Add(new TextBlock{Text="Employees may use attendance tracking if enabled. Manual timesheets remain available; only authorized managers can correct attendance.",TextWrapping=TextWrapping.Wrap});var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};var save=new Button{Content="Save attendance preference"};save.Click+=(_,_)=>Run(()=>{try{attendance=S.SaveAttendancePreference(attendance.Revision,enabled.IsChecked==true);feedback.Text="Attendance preference saved.";}catch(ArgumentException ex){feedback.Text=ex.Message;}});p.Children.Add(save);p.Children.Add(feedback);}

  if(recovery)
  {
   p.Children.Add(new TextBlock{Text="Backups",FontSize=20,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,16,0,4)});
   if(S.IsProductionAcceptance)
   {
    p.Children.Add(new TextBlock{Text="Choose when to back up and how many recent automatic backups to keep. Backups currently require an authorized idle signed-in session; the application checks about every 15 minutes. Manual backups are kept separately. Database backups do not include external project and administrative files.",TextWrapping=TextWrapping.Wrap});
    var backupLocation=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,2)};p.Children.Add(backupLocation);
    BackupDestinationSettings? destinationSettings=null;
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
     destinationSettings=null;try{destinationSettings=S.ReadBackupDestinationSettings();backupLocation.Text="Backup location: "+S.ReadManagedBackupDestination();}catch(Exception){backupLocation.Text="Backup location unavailable or requires permission/storage review. An administrator can select a new location.";}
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
  var hash=new TextBox{MaxLength=64};RequiredFields.Add(p,"Original verification hash (SHA-256)",hash,true,()=>hash.Text.Trim().Length==64&&hash.Text.Trim().All(Uri.IsHexDigit));var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};p.Children.Add(feedback);var b=new Button{Content="Choose new destination and verify"};p.Children.Add(b);w.Content=p;
  b.Click+=(_,_)=>{try{if(!RequiredFields.CheckRegistered(feedback,p))return;var save=new Microsoft.Win32.SaveFileDialog{Title="New isolated restored database",Filter="SQLite database (*.db)|*.db",DefaultExt=".db",FileName="CRC-isolated-restore.db",AddExtension=true,OverwritePrompt=true};if(!S.IsProductionAcceptance&&save.ShowDialog(w)!=true)return;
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
 void Reports_Click(object sender,RoutedEventArgs e)=>Run(()=>{var access=S.ReadProjectReportAccess();if(!access.Operations&&!access.Financial&&!S.CanReadEmployeeTimeReport())throw new UnauthorizedAccessException();ShowModulePage(()=>new ProjectReportsPage(S,this));});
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
 internal Action<Window>? ExercisePasswordChangeForm { get; set; }
 void RequiredPassword_Click(object sender,RoutedEventArgs e)
 {
  if(setup||authenticated||locking||lockFault||operationDepth!=0)return;
  // Compatibility entry point; use the same normal authentication route.
  Login_Click(sender,e);
 }
 void ShowRequiredPasswordChange(string username,string temporary)
 {
  var w=new Window{Title="Set your new password",Width=490,Height=400,WindowStartupLocation=WindowStartupLocation.CenterOwner};
  if(ExercisePasswordChangeForm==null)w.Owner=this;
  var p=new StackPanel{Margin=new Thickness(18)};
  p.Children.Add(new TextBlock{Text="First sign-in — choose a new password",FontSize=20,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
  p.Children.Add(new TextBlock{Text="Your temporary credentials were accepted. Choose a different password of 14–256 characters.",TextWrapping=TextWrapping.Wrap});
  var next=new PasswordBox{MaxLength=256};var confirm=new PasswordBox{MaxLength=256};
  RequiredFields.Add(p,"New password",next,true,()=>next.Password.Length>=14&&next.Password!=temporary);RequiredFields.Add(p,"Confirm password",confirm,true,()=>confirm.Password.Length>0&&confirm.Password==next.Password);next.PasswordChanged+=(_,_)=>RequiredFields.Recheck(confirm);
  var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};p.Children.Add(feedback);
  var b=new Button{Content="Change password"};p.Children.Add(b);var cancel=new Button{Content="Cancel",IsCancel=true};p.Children.Add(cancel);w.Content=new ScrollViewer{Content=p};
  bool changed=false;
  b.Click+=(_,_)=>{try{if(!RequiredFields.Check(feedback,(next,next.Password.Length>=14&&next.Password!=temporary,"Choose a different password of at least 14 characters."),(confirm,confirm.Password.Length>0&&next.Password==confirm.Password,"Confirm the new password.")))return;
   if(!S.ChangeRequiredPassword(username,temporary,next.Password)){feedback.Text="Password change unsuccessful. Sign in again with current credentials or contact your administrator.";b.IsEnabled=false;return;}
   changed=true;if(ExercisePasswordChangeForm==null)w.DialogResult=true;
  }catch(ArgumentException ex){feedback.Text=ex.Message;}catch(Exception){feedback.Text="Password change not confirmed. Sign in again.";b.IsEnabled=false;}};
  try{if(ExercisePasswordChangeForm==null)w.ShowDialog();else ExercisePasswordChangeForm(w);}
  finally{next.Clear();confirm.Clear();Password.Clear();}
  LoginMessage.Text=changed?"Password changed. Sign in with your new password.":"Sign in with your current credentials to continue.";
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
 bool EditDialog(string title,(string Label,string Value)[] fields,Action<string[]> save)
 {
  var dialog=new Window{Owner=this,Title=title,Width=480,Height=Math.Min(710,150+fields.Length*64),WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,Background=System.Windows.Media.Brushes.White};
  var panel=new DockPanel{Margin=new Thickness(20)};var footer=new StackPanel();var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=System.Windows.Media.Brushes.Firebrick};footer.Children.Add(feedback);
  var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};var ok=new Button{Content="Save",IsDefault=true};buttons.Children.Add(ok);buttons.Children.Add(new Button{Content="Cancel",IsCancel=true});footer.Children.Add(buttons);DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);
  var stack=new StackPanel();var getters=new List<Func<string>>();var names=new List<TextBox>();bool client=fields.Any(x=>x.Label=="Company");
  foreach(var (label,value) in fields)
  {
   string[]? choices=label=="Client type"?PracticeManager.Core.Validation.ClientTypes.ToArray():label.StartsWith("Status (")?new[]{"Active","Inactive"}:label.StartsWith("Primary (")?new[]{"Yes","No"}:null;
   if(choices!=null){var combo=new ComboBox{ItemsSource=choices,SelectedItem=value,Margin=new Thickness(0,3,0,8),Padding=new Thickness(7)};getters.Add(()=>combo.SelectedItem as string??"");RequiredFields.Add(stack,label,combo);continue;}
   var isPhone=label=="Phone";var box=new TextBox{Text=isPhone?PracticeManager.Core.Validation.PhoneForDisplay(value):value};bool nameField=label is "Company" or "First name" or "Last name";
   if(nameField){if(names.Count==0){var heading=RequiredFields.Label(client?"Client name (at least one of the following)":"Contact name (at least one of the following)");heading.FontWeight=FontWeights.SemiBold;stack.Children.Add(heading);}names.Add(box);}
   RequiredFields.Add(stack,label,box,false);
   if(isPhone){box.MaxLength=40;box.ToolTip="10 digits, optional +1; format (XXX)XXX-XXXX";box.LostFocus+=(_,_)=>{box.Text=PracticeManager.Core.Validation.PhoneForDisplay(box.Text);};RequiredFields.Register(box,()=>{try{_=PracticeManager.Core.Validation.Phone(box.Text);return true;}catch(ArgumentException){return false;}},"Enter a valid phone number or leave it blank.");}
   getters.Add(()=>isPhone?PracticeManager.Core.Validation.Phone(box.Text):box.Text);
  }
  bool HasName()=>names.Any(n=>!string.IsNullOrWhiteSpace(n.Text));
  foreach(var n in names){RequiredFields.Register(n,HasName,client?"Enter a company or person name.":"Enter a first or last name.");n.TextChanged+=(_,_)=>{foreach(var other in names)RequiredFields.Recheck(other);};}
  panel.Children.Add(new ScrollViewer{Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});dialog.Content=panel;
  ok.Click+=(_,_)=>{try{if(!RequiredFields.CheckRegistered(feedback,stack))return;feedback.Text="";save(getters.Select(g=>g()).ToArray());dialog.DialogResult=true;}catch(ArgumentException ex){feedback.Text=ex.Message;}catch(UnauthorizedAccessException){feedback.Text="Permission denied.";}catch(Exception){feedback.Text="Operation failed; refresh the register before retrying.";ok.IsEnabled=false;}};
  return dialog.ShowDialog()==true;
 }
}
