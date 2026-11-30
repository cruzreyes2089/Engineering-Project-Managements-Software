using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;
internal sealed class StaffWindow:Window
{
 public StaffWindow(LocalPractice service)
 {
  Title="Staff";Width=1050;Height=680;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  Content=new StaffPage(service,this);
 }
}
internal sealed class StaffPage:UserControl
{
 readonly Window owner;
 readonly LocalPractice service;
 readonly DataGrid accounts=Grid(),grants=Grid(),employees=Grid(),licenses=Grid();
 readonly ComboBox roles=new(){DisplayMemberPath="Name"};
 readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
 readonly TabControl tabs=new();
 readonly TextBlock policyStatus=new(){TextWrapping=TextWrapping.Wrap};
 static DataGrid Grid()=>new(){AutoGenerateColumns=false,IsReadOnly=true,CanUserAddRows=false,SelectionMode=DataGridSelectionMode.Single};
 static void Col(DataGrid g,string title,string property)=>g.Columns.Add(new DataGridTextColumn{Header=title,Binding=new Binding(property),Width=DataGridLength.Auto});
 public StaffPage(LocalPractice service,Window owner)
 {
  this.service=service;this.owner=owner;
  var root=new DockPanel{Margin=new Thickness(16)};var head=new StackPanel();head.Children.Add(new TextBlock{Text="Staff",FontSize=24,FontWeight=FontWeights.SemiBold});head.Children.Add(new TextBlock{Text="Manage employees, licenses and sign-in access.",TextWrapping=TextWrapping.Wrap});head.Children.Add(status);DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);root.Children.Add(tabs);Content=root;
  if(service.Can("Employees.View"))BuildEmployees();
  if(service.Can("Billing.Rates")&&service.Can("Employees.View"))tabs.Items.Add(new TabItem{Header="Restricted employee rates",Content=new InvoicePreparationPage(service,owner,true)});
  if(service.Can("Administration.Manage"))BuildAdmin();
 }
 void ClearRestricted(){accounts.ItemsSource=grants.ItemsSource=employees.ItemsSource=licenses.ItemsSource=null;policyStatus.Text="";}
 void Run(Action a){try{a();}catch(UnauthorizedAccessException){ClearRestricted();status.Text="Access denied. Close and reopen Staff to reload authorized information.";}catch(ArgumentException ex){status.Text=ex.Message;}catch(Exception){ClearRestricted();status.Text="Operation failed. Refresh before retrying.";}}
 void AfterSave(Action refresh,string message){try{refresh();status.Text=message;}catch(Exception){ClearRestricted();status.Text=message+" Refresh failed; reopen Staff before retrying.";}}
 Button Btn(string label,Action action){var b=new Button{Content=label,Margin=new Thickness(2)};b.Click+=(_,_)=>Run(action);return b;}
 DockPanel Page(DataGrid data,params UIElement[] controls){var p=new DockPanel();var bar=new WrapPanel();foreach(var x in controls)bar.Children.Add(x);DockPanel.SetDock(bar,Dock.Top);p.Children.Add(bar);p.Children.Add(data);return p;}
 void BuildAdmin()
 {
  foreach(var (label,prop) in new[]{("Username","Username"),("Role","Role"),("Active","Active"),("Must change password","PasswordChangeRequired")})Col(accounts,label,prop);
  Col(grants,"Permission","Permission");Col(grants,"Allowed","Allowed");
  tabs.Items.Add(new TabItem{Header="Accounts",Content=Page(accounts,Btn("Create account",()=>AccountEditor(null)),Btn("Edit account",()=>AccountEditor(accounts.SelectedItem as StaffAccount??throw new ArgumentException("Select an account."))),Btn("Reset temporary password",Reset),Btn("Refresh",RefreshAccounts))});
  tabs.Items.Add(new TabItem{Header="Role permissions",Content=Page(grants,roles,Btn("Apply suggested permissions",ApplySuggested),Btn("Grant selected",()=>SetGrant(true)),Btn("Revoke selected",()=>SetGrant(false)))});
  var policyPanel=new StackPanel{Margin=new Thickness(16)};policyPanel.Children.Add(new TextBlock{Text="Single-owner approval exception. Explicit opt-in only; automatically suspended when another active account receives an approval grant. Every owner self-approval requires a separate confirmation and justification.",TextWrapping=TextWrapping.Wrap});policyPanel.Children.Add(policyStatus);void RefreshPolicy(){policyStatus.Text="";var p=service.ReadOwnerApprovalPolicy();policyStatus.Text=$"Enabled: {p.Enabled} • Eligible: {p.Eligible}\n{p.Reason}";}void ChangePolicy(bool enable){var p=service.ReadOwnerApprovalPolicy();var note=WorkWindowFields.Note(owner,enable?"Enable single-owner exception":"Disable single-owner exception");if(note==null)return;service.SetOwnerApprovalPolicy(enable,p.EventId,note);AfterSave(RefreshPolicy,"Owner policy recorded.");}policyPanel.Children.Add(Btn("Enable exception",()=>ChangePolicy(true)));policyPanel.Children.Add(Btn("Disable exception",()=>ChangePolicy(false)));policyPanel.Children.Add(Btn("Refresh policy",RefreshPolicy));policyPanel.Children.Add(Btn("View approval audit",()=>new OwnerApprovalHistoryWindow(service){Owner=owner}.ShowDialog()));tabs.Items.Add(new TabItem{Header="Owner approval policy",Content=policyPanel});Run(RefreshPolicy);
  if(service.Can("Compliance.View"))tabs.Items.Add(new TabItem{Header="Jurisdiction policy",Content=Btn("Open jurisdiction register",()=>new JurisdictionPolicyWindow(service){Owner=owner}.ShowDialog())});
  roles.ItemsSource=service.ReadStaffRoles();roles.SelectionChanged+=(_,_)=>Run(RefreshGrants);RefreshAccounts();
 }
 void RefreshAccounts(){accounts.ItemsSource=null;accounts.ItemsSource=service.ReadStaffAccounts();}
 void RefreshGrants(){grants.ItemsSource=null;if(roles.SelectedItem is StaffRole r)grants.ItemsSource=service.ReadStaffGrants(r.Id);}
 void ApplySuggested(){if(roles.SelectedItem is not StaffRole role)throw new ArgumentException("Select role.");var additions=service.ReadSuggestedRoleGrants(role.Id);if(additions.Count==0){status.Text="All suggested permissions already granted.";return;}if(MessageBox.Show(owner,"Add the following permissions to "+role.Name+"?\n\n"+string.Join("\n",additions)+"\n\nExisting grants will remain unchanged. Previously denied permissions listed above will become allowed for every account in this role.","Review suggested permissions",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;var count=service.ApplySuggestedRoleGrants(role.Id,additions);AfterSave(RefreshGrants,$"{count} suggested permissions granted. Individual grants remain customizable.");}
 void SetGrant(bool value){if(roles.SelectedItem is not StaffRole role||grants.SelectedItem is not StaffGrant grant)throw new ArgumentException("Select role and grant.");if(MessageBox.Show(owner,$"{(value?"Grant":"Revoke")} {grant.Permission} for {role.Name}?","Permission change",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;service.SetStaffGrant(role.Id,grant.Permission,value,grant.Allowed);policyStatus.Text="";AfterSave(RefreshGrants,"Permission change recorded. Refresh policy to review current eligibility.");}
 Window Editor(string title,StackPanel panel)=>new(){Owner=owner,Title=title,Width=520,Height=470,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=new ScrollViewer{Content=panel}};
 TextBox Field(StackPanel p,string label,string value=""){var b=new TextBox{Text=value,MaxLength=200};RequiredFields.Add(p,label,b);return b;}
 void SaveButton(Window w,StackPanel p,Action save){var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};p.Children.Add(feedback);var b=new Button{Content="Save"};p.Children.Add(b);b.Click+=(_,_)=>{try{if(!RequiredFields.CheckRegistered(feedback,p))return;save();w.DialogResult=true;}catch(ArgumentException ex){feedback.Text=ex.Message;}catch(UnauthorizedAccessException){feedback.Text="Access denied.";}catch(Exception){feedback.Text="Save failed; refresh before retrying.";b.IsEnabled=false;}};}
 void AccountEditor(StaffAccount? a)
 {
  var p=new StackPanel{Margin=new Thickness(18)};var w=Editor("Staff account",p);var username=Field(p,"Username",a?.Username??"");username.IsReadOnly=a!=null;
  var role=new ComboBox{ItemsSource=service.ReadStaffRoles().Where(r=>r.Name!="Administrator").ToArray(),DisplayMemberPath="Name"};RequiredFields.Add(p,"Role",role);if(a!=null)role.SelectedItem=((IEnumerable<StaffRole>)role.ItemsSource).FirstOrDefault(r=>r.Name==a.Role);
  var active=new CheckBox{Content="Active",IsChecked=a?.Active??true,IsEnabled=a!=null};p.Children.Add(active);var secret=new PasswordBox{MaxLength=256};
  if(a==null)RequiredFields.Add(p,"Temporary password (14–256 characters)",secret,true,()=>secret.Password.Length>=14);
  SaveButton(w,p,()=>{if(role.SelectedItem is not StaffRole r)throw new ArgumentException("Select a non-administrator role.");if(a==null)service.CreateStaffAccount(username.Text,r.Id,secret.Password);else service.SetStaffAccount(a.Id,a.Revision,r.Id,active.IsChecked==true);});try{if(w.ShowDialog()==true){policyStatus.Text="";AfterSave(RefreshAccounts,"Account saved.");}}finally{secret.Clear();}
 }
 void Reset(){var a=accounts.SelectedItem as StaffAccount??throw new ArgumentException("Select an account.");var p=new StackPanel{Margin=new Thickness(18)};var w=Editor("Reset temporary password",p);p.Children.Add(new TextBlock{Text="Reset "+a.Username+"; existing sessions will be invalidated."});var secret=new PasswordBox{MaxLength=256};RequiredFields.Add(p,"New temporary password (14–256 characters)",secret,true,()=>secret.Password.Length>=14);SaveButton(w,p,()=>service.ResetStaffPassword(a.Id,a.Revision,secret.Password));try{if(w.ShowDialog()==true)AfterSave(RefreshAccounts,"Temporary password reset recorded.");}finally{secret.Clear();}}
 void BuildEmployees()
 {
  foreach(var (label,prop) in new[]{("Number","Number"),("Name","Name"),("Email","Email"),("Title","Title"),("Active","Active")})Col(employees,label,prop);
  foreach(var (label,prop) in new[]{("Jurisdiction","Jurisdiction"),("Type","Type"),("Number","Number"),("Expires","Expires"),("Status","Status")})Col(licenses,label,prop);
  var p=new DockPanel();var top=new WrapPanel();if(service.Can("Employees.Edit")){top.Children.Add(Btn("New employee",()=>EmployeeEditor(null)));top.Children.Add(Btn("Edit employee",()=>EmployeeEditor(SelectedEmployee())));top.Children.Add(Btn("New license",()=>LicenseEditor(null)));top.Children.Add(Btn("Renew selected license",()=>LicenseEditor((licenses.SelectedItem as LicenseDisplay)?.License??throw new ArgumentException("Select a license."))));}if(service.Can("Administration.Manage")&&service.Can("Employees.Edit"))top.Children.Add(Btn("Work schedule",()=>new EmployeeScheduleWindow(service,SelectedEmployee()){Owner=owner}.ShowDialog()));if(service.Can("Administration.Manage")&&service.Can("Employees.Edit"))top.Children.Add(Btn("Employee requests",()=>new EmployeeRequestsWindow(service,SelectedEmployee()){Owner=owner}.ShowDialog()));top.Children.Add(Btn("Refresh",RefreshEmployees));top.Children.Add(Btn("License expiry review",()=>new LicenseExpiryWindow(service){Owner=owner}.ShowDialog()));DockPanel.SetDock(top,Dock.Top);p.Children.Add(top);
  var split=new System.Windows.Controls.Grid();split.RowDefinitions.Add(new RowDefinition());split.RowDefinitions.Add(new RowDefinition());System.Windows.Controls.Grid.SetRow(employees,0);System.Windows.Controls.Grid.SetRow(licenses,1);split.Children.Add(employees);split.Children.Add(licenses);p.Children.Add(split);tabs.Items.Add(new TabItem{Header="Employees & licenses",Content=p});employees.SelectionChanged+=(_,_)=>Run(RefreshLicenses);RefreshEmployees();
 }
 EmployeeRecord SelectedEmployee()=>employees.SelectedItem as EmployeeRecord??throw new ArgumentException("Select an employee.");
 void RefreshEmployees(){licenses.ItemsSource=employees.ItemsSource=null;employees.ItemsSource=service.ReadEmployees();}
 private sealed record LicenseDisplay(EmployeeLicense License,string Jurisdiction,string Type,string Number,string Expires,string Status);
 void RefreshLicenses(){licenses.ItemsSource=null;if(employees.SelectedItem is EmployeeRecord e)licenses.ItemsSource=service.ReadEmployeeLicenses(e.Id).Select(l=>new LicenseDisplay(l,l.Jurisdiction,l.Type,l.Number,l.Expires.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),l.ExpiryStatus(DateOnly.FromDateTime(DateTime.Today)))).ToArray();}
 void EmployeeEditor(EmployeeRecord? e)
 {
  var p=new StackPanel{Margin=new Thickness(18)};var w=Editor(e==null?"New employee":"Edit employee",p);w.Height=650;
  var first=new TextBox{Text=e?.First??"",MaxLength=60};var last=new TextBox{Text=e?.Last??"",MaxLength=60};var email=new TextBox{Text=e?.Email??"",MaxLength=150};var title=new TextBox{Text=e?.Title??"",MaxLength=100};
  RequiredFields.Add(p,"First name",first);RequiredFields.Add(p,"Last name",last);RequiredFields.Add(p,"Email (optional)",email,false);RequiredFields.Add(p,"Job title (optional)",title,false);
  var active=new CheckBox{Content="Active employee",IsChecked=e?.Active??true};p.Children.Add(active);
  var mode=new ComboBox{ItemsSource=new[]{"Create login account","Employee only","Link existing account"},SelectedIndex=0};
  var linked=new ComboBox{DisplayMemberPath="Username"};var username=new TextBox{MaxLength=60};var role=new ComboBox{DisplayMemberPath="Name"};var secret=new PasswordBox{MaxLength=256};var confirm=new PasswordBox{MaxLength=256};
  var newLogin=new StackPanel();var existing=new StackPanel();bool manage=e==null&&service.Can("Administration.Manage");
  if(manage)
  {
   p.Children.Add(new TextBlock{Text="Application access",FontSize=18,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,12,0,4)});
   RequiredFields.Add(p,"Account option",mode);role.ItemsSource=service.ReadStaffRoles().Where(r=>r.Name!="Administrator").ToArray();
   linked.ItemsSource=service.ReadStaffAccounts().Where(a=>a.Active&&!service.ReadEmployees().Any(x=>x.UserId==a.Id)).ToArray();
   RequiredFields.Add(newLogin,"Username",username);RequiredFields.Add(newLogin,"Role",role);RequiredFields.Add(newLogin,"Temporary password (14–256 characters)",secret,true,()=>secret.Password.Length>=14);RequiredFields.Add(newLogin,"Confirm temporary password",confirm,true,()=>confirm.Password.Length>0&&confirm.Password==secret.Password);secret.PasswordChanged+=(_,_)=>RequiredFields.Recheck(confirm);
   newLogin.Children.Add(new TextBlock{Text="Employee sets a new password on first sign-in.",TextWrapping=TextWrapping.Wrap});
   RequiredFields.Add(existing,"Existing account",linked);p.Children.Add(newLogin);p.Children.Add(existing);
   void Update(){newLogin.Visibility=mode.SelectedIndex==0?Visibility.Visible:Visibility.Collapsed;existing.Visibility=mode.SelectedIndex==2?Visibility.Visible:Visibility.Collapsed;if(mode.SelectedIndex!=0){secret.Clear();confirm.Clear();}}
   mode.SelectionChanged+=(_,_)=>Update();Update();
  }
  var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};p.Children.Add(feedback);var save=new Button{Content="Save employee"};p.Children.Add(save);p.Children.Add(new Button{Content="Cancel",IsCancel=true});
  save.Click+=(_,_)=>{try{
   var checks=new List<(Control Field,bool Valid,string Message)>{(first,!string.IsNullOrWhiteSpace(first.Text),"Enter first name."),(last,!string.IsNullOrWhiteSpace(last.Text),"Enter last name.")};
   if(manage&&mode.SelectedIndex==0){checks.Add((username,!string.IsNullOrWhiteSpace(username.Text),"Enter username."));checks.Add((role,role.SelectedItem is StaffRole,"Select a role."));checks.Add((secret,secret.Password.Length>=14,"Enter a temporary password of at least 14 characters."));checks.Add((confirm,confirm.Password.Length>0&&confirm.Password==secret.Password,"Confirm temporary password."));checks.Add((active,active.IsChecked==true,"A new account requires an active employee."));}
   if(manage&&mode.SelectedIndex==2)checks.Add((linked,linked.SelectedItem is StaffAccount,"Select an existing account."));
   if(!RequiredFields.Check(feedback,checks.ToArray()))return;
   var v=new EmployeeInput(first.Text,last.Text,email.Text,title.Text,active.IsChecked==true);
   if(e!=null)service.EditEmployee(e.Id,e.Revision,v);
   else if(manage&&mode.SelectedIndex==0&&role.SelectedItem is StaffRole selected)service.CreateEmployeeWithAccount(v,username.Text,selected.Id,secret.Password);
   else service.CreateEmployee(v,manage&&mode.SelectedIndex==2?(linked.SelectedItem as StaffAccount)?.Id:null);
   w.DialogResult=true;
  }catch(ArgumentException ex){feedback.Text=ex.Message;}catch(UnauthorizedAccessException){feedback.Text="Access denied.";}catch(Exception){feedback.Text="Save not confirmed. Close and refresh before retrying.";save.IsEnabled=false;}};
  try{if(w.ShowDialog()==true)AfterSave(()=>{RefreshEmployees();if(service.Can("Administration.Manage"))RefreshAccounts();},"Employee saved.");}finally{secret.Clear();confirm.Clear();}
 }
 void LicenseEditor(EmployeeLicense? l)
 {
  var e=SelectedEmployee();var p=new StackPanel{Margin=new Thickness(18)};var w=Editor("Employee license",p);var j=Field(p,"Jurisdiction",l?.Jurisdiction??"");var k=Field(p,"Type",l?.Type??"");var n=Field(p,"License number",l?.Number??"");j.IsReadOnly=k.IsReadOnly=n.IsReadOnly=l!=null;var d=Field(p,"Expiration yyyy-MM-dd",l?.Expires.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)??"");RequiredFields.Register(d,()=>DateOnly.TryParseExact(d.Text,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _),"Enter a valid expiration date (yyyy-MM-dd).");SaveButton(w,p,()=>{if(!DateOnly.TryParseExact(d.Text,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var day))throw new ArgumentException("Enter a valid ISO date.");if(l==null)service.CreateEmployeeLicense(e.Id,j.Text,k.Text,n.Text,day);else service.RenewEmployeeLicense(e.Id,l.Id,l.Revision,day);});if(w.ShowDialog()==true)AfterSave(RefreshLicenses,"License saved.");
 }
}
