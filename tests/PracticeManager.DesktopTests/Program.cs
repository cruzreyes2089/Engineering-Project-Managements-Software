using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Globalization;
using PracticeManager.Core;
using PracticeManager.Desktop;
using PracticeManager.Persistence;

internal static class Program
{
 static void Check(bool condition,string description)
 {
  if(!condition)throw new InvalidOperationException("FAIL: "+description);
  Console.WriteLine("PASS: "+description);
 }
 static IEnumerable<T> Descendants<T>(DependencyObject element) where T:DependencyObject
 {
  if(element is T typed)yield return typed;
  foreach(var child in LogicalTreeHelper.GetChildren(element))
   if(child is DependencyObject d)foreach(var result in Descendants<T>(d))yield return result;
 }
 static Button ButtonNamed(DependencyObject root,string text)=>Descendants<Button>(root).Single(b=>Equals(b.Content,text));
 static void Click(Button button)
 {
  Check(button.IsEnabled&&button.Visibility==Visibility.Visible,"action available: "+button.Content);
  button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));
 }
 static TextBox Field(DependencyObject root,string label)=>Descendants<TextBox>(root).Single(b=>AutomationProperties.GetName(b)==label);
 static void VerifyInputLayout(TextBox box,string sample,double fontSize)
 {
  box.FontFamily=new FontFamily("Segoe UI");box.FontSize=fontSize;box.Text=sample;
  box.Measure(new Size(500,200));
  box.Arrange(new Rect(0,0,500,box.DesiredSize.Height));
  var text=new FormattedText(sample,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
   new Typeface(box.FontFamily,box.FontStyle,box.FontWeight,box.FontStretch),box.FontSize,Brushes.Black,VisualTreeHelper.GetDpi(box).PixelsPerDip);
  var usable=box.ActualHeight-box.Padding.Top-box.Padding.Bottom-box.BorderThickness.Top-box.BorderThickness.Bottom;
  Check(usable+0.5>=text.Height,"proposal field fits text at font size "+fontSize+": "+AutomationProperties.GetName(box));
 }
 [STAThread]
 static int Main()
 {
  try
  {
   var app=new App();app.InitializeComponent();
   var requiredPanel=new StackPanel();var requiredInput=new TextBox();var feedback=new TextBlock();var requiredLabel=RequiredFields.Add(requiredPanel,"Test mandatory field",requiredInput);Check(requiredLabel.Inlines.OfType<System.Windows.Documents.Run>().Any(r=>r.Text==" *"),"required field label has a visible asterisk");Check(!RequiredFields.CheckRegistered(feedback,requiredPanel)&&Equals(requiredInput.BorderBrush,Brushes.Firebrick),"empty required field is highlighted on save");requiredInput.Text="corrected";Check(!Equals(requiredInput.BorderBrush,Brushes.Firebrick)&&RequiredFields.CheckRegistered(feedback,requiredPanel),"corrected required field clears red highlight immediately");
   var optionalPanel=new StackPanel();var optionalInput=new TextBox();var optionalLabel=RequiredFields.Add(optionalPanel,"Optional field",optionalInput,false);var conditional=new StackPanel{Visibility=Visibility.Collapsed};optionalPanel.Children.Add(conditional);var hiddenInput=new TextBox();RequiredFields.Add(conditional,"Conditional mandatory field",hiddenInput);Check(!optionalLabel.Inlines.OfType<System.Windows.Documents.Run>().Any(r=>r.Text==" *")&&RequiredFields.CheckRegistered(feedback,optionalPanel),"optional and collapsed conditional fields never block save");conditional.Visibility=Visibility.Visible;Check(!RequiredFields.CheckRegistered(feedback,optionalPanel)&&Equals(hiddenInput.BorderBrush,Brushes.Firebrick),"visible conditional required field blocks save and highlights");Check(conditional.Children.OfType<TextBlock>().Any(x=>x.Visibility==Visibility.Visible&&x.Text.StartsWith("Check Conditional")),"field-specific validation message appears next to invalid field");hiddenInput.Text="corrected";Check(conditional.Children.OfType<TextBlock>().All(x=>!x.Text.StartsWith("Check Conditional"))&&RequiredFields.CheckRegistered(feedback,optionalPanel),"inline validation clears after correction");
   var root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"crc-ui-"+Guid.NewGuid().ToString("N"))).FullName;
   const string pw="Synthetic-desktop-fixture-54";
   var startup=new MainWindow(new[]{"--configured-acceptance-new"},root);
   var panel=(StackPanel)startup.FindName("InitialAdminStoragePanel");
   var projectBox=(TextBox)startup.FindName("InitialProjectStorage");var adminBox=(TextBox)startup.FindName("InitialAdminStorage");var backupBox=(TextBox)startup.FindName("InitialBackupStorage");
   Check(panel.Visibility==Visibility.Visible&&new[]{projectBox,adminBox,backupBox}.All(b=>b.Visibility==Visibility.Visible&&!b.IsReadOnly&&!string.IsNullOrWhiteSpace(b.Text)),"actual configured startup displays three editable populated storage locations together");
   Check(Descendants<Button>(panel).Count(b=>Equals(b.Content,"Browse…"))==3,"actual configured startup offers three Browse controls");
   Check(new[]{"InitialAutoProject","InitialAutoAdmin","InitialOrganizeByYear"}.All(n=>((CheckBox)startup.FindName(n)).IsChecked==true),"initial automatic and annual organization defaults visible and selected");
   var sessionRoot=Path.GetDirectoryName(projectBox.Text)!;
   var sessionId=Path.GetFileName(sessionRoot);
   var engineering=Path.Combine(sessionRoot,"Engineering selected");var admin=Path.Combine(sessionRoot,"Administration selected");var backup=Path.Combine(sessionRoot,"Backup selected");
   ((TextBox)startup.FindName("Firm")).Text="Synthetic desktop regression";
   ((TextBox)startup.FindName("Username")).Text="owner";
   ((PasswordBox)startup.FindName("Password")).Password=pw;((PasswordBox)startup.FindName("Confirm")).Password=pw;
   ((ComboBox)startup.FindName("FirmComplianceChoice")).SelectedIndex=0;
   projectBox.Text=engineering;adminBox.Text=engineering;backupBox.Text=backup;
   Click((Button)startup.FindName("LoginButton"));
   var session=ProductionAcceptanceStartup.Open(root,new[]{"--configured-acceptance-session",sessionId});
   var service=session.Service;
   Check(!service.IsInitialized()&&!Directory.Exists(engineering)&&!Directory.Exists(backup),"actual Create company rejects overlapping roots before creation");
   adminBox.Text=admin;backupBox.Text=Path.Combine(root,"outside-session");
   ((PasswordBox)startup.FindName("Password")).Password=pw;((PasswordBox)startup.FindName("Confirm")).Password=pw;
   Click((Button)startup.FindName("LoginButton"));
   Check(!service.IsInitialized()&&!Directory.Exists(Path.Combine(root,"outside-session")),"actual Create company rejects storage outside synthetic session");
   backupBox.Text=backup;
   ((PasswordBox)startup.FindName("Password")).Password=pw;((PasswordBox)startup.FindName("Confirm")).Password=pw;
   Click((Button)startup.FindName("LoginButton"));
   Check(service.IsInitialized()&&service.Login("owner",pw)&&Directory.Exists(admin)&&Directory.Exists(engineering)&&Directory.Exists(backup),"actual Create company creates all three chosen directories");
   Check(service.ReadConfiguredProjectRoot()==engineering&&service.ReadConfiguredFolderPreferences().AdministrativeRoot==admin&&service.ReadBackupDestinationSettings().Root==backup,"actual startup saves exact selected roots");
   Check(service.ReadConfiguredFolderPreferences().Automatic&&service.ReadConfiguredFolderPreferences().AutomaticAdministrativeFolders&&service.ReadConfiguredFolderPreferences().OrganizeByYear,"actual startup saves default automation and annual organization");
   var client=service.SaveClient(new Client(0,"","Business / Company","Synthetic desktop client","","","","","","","","","","","Active"));
   var pdf=Path.Combine(root,"synthetic-agreement.pdf");
   File.WriteAllBytes(pdf,"%PDF-1.7\nSynthetic test-only agreement bytes\n%%EOF"u8.ToArray());
   var host=new Window{FontFamily=new FontFamily("Segoe UI"),FontSize=14,Width=1160,Height=780};
   var page=new EngagementPage(service,host,()=>pdf);host.Content=page;
   var tabs=Descendants<TabControl>(page).Single();tabs.SelectedItem=tabs.Items.Cast<TabItem>().Single(t=>Equals(t.Header,"Proposals"));
   Click(ButtonNamed(page,"New proposal"));
   var title=Field(page,"Project title");var address=Field(page,"Project address (optional for draft)");var fee=Field(page,"Proposed fee (USD, optional for draft)");
   foreach(var fontSize in new[]{14d,17.5d,21d})
   {
    VerifyInputLayout(title,"Single family addition",fontSize);
    VerifyInputLayout(address,"123 Synthetic street",fontSize);
    VerifyInputLayout(fee,"5000",fontSize);
   }
   var clients=Descendants<ComboBox>(page).Single(b=>b.SelectedValuePath=="Id");
   clients.SelectedValue=client;
   var initialTitle=title.Text;title.Clear();Click(ButtonNamed(page,"Save draft"));Check(service.SearchProposals("").Count==0&&Equals(title.BorderBrush,Brushes.Firebrick),"missing required title is highlighted and does not save");title.Text=initialTitle;
   Click(ButtonNamed(page,"Save draft"));
   var proposal=service.SearchProposals("").Single();
   Check(proposal.Fee==5000m&&proposal.Title=="Single family addition","actual proposal Save draft persists input");
   var adminFolder=service.ReadAdministrativeFolder("Proposal",proposal.Id);
   Check(adminFolder!=null&&Directory.Exists(adminFolder)&&AdministrativeFolderPolicy.ProjectSubfolders.All(n=>Directory.Exists(Path.Combine(adminFolder,n))),"actual proposal Save draft creates administrative subfolders");
   var adminButton=ButtonNamed(page,"Open proposal folder");
   Check(adminButton.IsEnabled&&adminButton.Parent is WrapPanel&&LogicalTreeHelper.GetParent(adminButton.Parent) is StackPanel,"proposal folder action is directly in main toolbar");
   Click(ButtonNamed(page,"Conflict review"));
   var screening=Descendants<ConflictReviewPanel>(page).Single();
   var policy=Descendants<Expander>(screening).Single(e=>e.Header?.ToString()?.StartsWith("Advanced: jurisdiction")==true);
   Check(!policy.IsExpanded,"Standard policy management is collapsed by default");
   var decision=Descendants<ComboBox>(screening).Single(c=>c.Items.Cast<object>().Any(i=>Equals(i,"No known conflict")));
   var city=Descendants<TextBox>(screening).Single(b=>b.MaxLength==300);
   city.Text="Synthetic unregistered city";
   decision.SelectedItem="No known conflict";
   var confirmation=Descendants<CheckBox>(screening).Single(c=>c.Content?.ToString()?.StartsWith("I reviewed the current facts")==true);
   confirmation.IsChecked=true;
   Click(ButtonNamed(screening,"Save for later"));
   Check(service.ReadProposalConflictStatus(proposal.Id,proposal.Revision)=="NotReviewed","save for later never grants clearance");
   Click(ButtonNamed(page,"Conflict review"));
   screening=Descendants<ConflictReviewPanel>(page).Single();
   policy=Descendants<Expander>(screening).Single(e=>e.Header?.ToString()?.StartsWith("Advanced: jurisdiction")==true);
   decision=Descendants<ComboBox>(screening).Single(c=>c.Items.Cast<object>().Any(i=>Equals(i,"No known conflict")));
   Check(Equals(decision.SelectedItem,"No known conflict"),"screening draft decision restored");
   confirmation=Descendants<CheckBox>(screening).Single(c=>c.Content?.ToString()?.StartsWith("I reviewed the current facts")==true);
   Check(confirmation.IsChecked!=true,"restored draft requires fresh attestation");
   confirmation.IsChecked=true;
   var done=ButtonNamed(screening,"Done");
   policy.IsExpanded=true;
   Click(ButtonNamed(screening,"Save jurisdiction policy"));
   Check(done.IsEnabled,"optional policy validation does not disable completion");
   Click(done);
   Check(service.ReadProposalConflictStatus(proposal.Id,proposal.Revision)=="Clear"&&service.ReadJurisdictionPolicy().Count==0,"actual Done records Standard review and returns to proposal");
   Check(ButtonNamed(page,"Issue proposal").IsEnabled,"clear screening enables issue action");
   // Only native confirmation dialog is bypassed here; use the same checked service operation.
   var hash=service.RecordProposalIssued(proposal.Id,proposal.Revision);page.RefreshPage();
   var proposalGrid=Descendants<DataGrid>(page).Single(g=>g.ItemsSource is IEnumerable<ProposalSummary>);
   proposalGrid.SelectedItem=service.SearchProposals("").Single();
   // Grid items must use the current collection object; selection by record equality is supported.
   if(proposalGrid.SelectedItem==null)proposalGrid.SelectedIndex=0;
   Click(ButtonNamed(page,"Accept proposal"));
   var accept=ButtonNamed(page,"Confirm acceptance and create project");
   Click(accept);
   Check(service.SearchPendingProjects().Count==0,"actual acceptance action refuses missing signed evidence");
   Click(ButtonNamed(page,"Select signed PDF"));
   Descendants<CheckBox>(page).Single(c=>c.Content?.ToString()?.StartsWith("I reviewed signatures")==true).IsChecked=true;
   Descendants<TextBox>(page).Single(b=>b.MaxLength==900).Text="Synthetic agreement review";
   Click(accept);
   var pending=service.SearchPendingProjects().Single();
   var projectFolder=service.ReadConfiguredProjectFolder(pending.Id);
   Check(projectFolder!=null&&Directory.Exists(projectFolder)&&ProjectFolderTemplate.Defaults.Where(n=>n.IncludedByDefault).All(n=>Directory.Exists(Path.Combine(projectFolder,n.Name))),"actual signed acceptance button automatically creates engineering folders");
   Check(ButtonNamed(page,"Open project folder").IsEnabled,"pending project has usable Open project folder action");
   Check(ButtonNamed(page,"Project time & expense access").IsEnabled,"project register exposes direct access without opening optional planning");
   Check(service.ReadAdministrativeFolder("Project",pending.Id)==adminFolder,"project shares proposal-owned administrative folder");
   var handoff=service.ReadProjectHandoff(pending.Id);
   Check(handoff.State=="Pending"&&!handoff.HasAuthorization&&handoff.CurrentAgreement!=null,"folder creation does not authorize work");
   var setup=new ProjectHandoffWindow(service,pending.Id);
   Check(!ButtonNamed(setup,"Start project").IsEnabled,"start remains disabled before current project screening");
   Descendants<CheckBox>(setup).Single(c=>c.Content is TextBlock label&&label.Text.StartsWith("I confirm the prior four No answers")).IsChecked=true;
   Click(ButtonNamed(setup,"Confirm unchanged screening"));
   Check(ButtonNamed(setup,"Start project").IsEnabled&&service.ReadProjectConflictStatus(pending.Id)=="Clear","actual project quick-screening action enables start");
   var a=handoff.CurrentAgreement!;
   Check(service.AuthorizeProjectStart(pending.Id,hash,a.Id,a.PdfHash,true,"Synthetic explicit start")=="Active","start service retains separate explicit authorization");
   service.ProvisionConfiguredFoldersAfterStart(pending.Id);
   Check(service.ReadConfiguredProjectFolder(pending.Id)==projectFolder,"start reuses accepted project folder");
   // Record time and expense before any planned phase/task exists.
   var today=DateOnly.FromDateTime(DateTime.Today);
   var staffRole=service.ReadStaffRoles().Single(x=>x.Name=="Engineer");
   Check(service.ReadStaffGrants(staffRole.Id).Where(x=>x.Allowed).Select(x=>x.Permission).SequenceEqual(new[]{"Work.Own"}),"new schema54 Engineer has safe default own-work permission without manual setup");
   var employee=service.CreateEmployeeWithAccount(new("Synthetic","Worker","","",true),"desktop-worker",staffRole.Id,"Synthetic-desktop-temp-54");
   var account=service.ReadStaffAccounts().Single(a=>a.Username=="desktop-worker");
   Check(account.PasswordChangeRequired&&service.ReadEmployees().Single(e=>e.Id==employee).UserId==account.Id,"combined employee/account operation links new account and requires password change");
   var worker=ProductionAcceptanceStartup.Open(root,new[]{"--configured-acceptance-session",session.SessionId}).Service;
   Check(worker.InteractiveSignIn("desktop-worker","wrong-password")==SignInResult.Denied,"wrong temporary credentials do not expose password-change state");
   Check(worker.InteractiveSignIn("desktop-worker","Synthetic-desktop-temp-54")==SignInResult.PasswordChangeRequired&&!worker.Can("Work.Own"),"valid temporary credentials do not create a session");
   bool prompted=false;startup.ExercisePasswordChangeForm=form=>{
    prompted=true;var fields=Descendants<PasswordBox>(form).ToArray();
    fields[0].Password="Synthetic-desktop-worker-54";fields[1].Password="Synthetic-desktop-worker-54";
    Click(ButtonNamed(form,"Change password"));
   };
   ((TextBox)startup.FindName("Username")).Text="desktop-worker";
   ((PasswordBox)startup.FindName("Password")).Password="Synthetic-desktop-temp-54";
   Click((Button)startup.FindName("LoginButton"));
   Check(prompted&&!service.ReadStaffAccounts().Single(a=>a.Username=="desktop-worker").PasswordChangeRequired,"actual sign-in action automatically changes verified temporary credentials");
   Check(worker.Login("desktop-worker","Synthetic-desktop-worker-54")&&worker.ReadOwnIdentity().EmployeeName=="Synthetic Worker","ordinary employee signs in with permanent password and linked identity");
   ((PasswordBox)startup.FindName("Password")).Password="Synthetic-desktop-worker-54";Click((Button)startup.FindName("LoginButton"));
   var dashboardWork=(Border)startup.FindName("AttendancePanel");Check(dashboardWork.Visibility==Visibility.Visible&&ButtonNamed(dashboardWork,"Record expense").IsEnabled&&ButtonNamed(dashboardWork,"Request time off").IsEnabled,"actual permanent login shows expense and time-off dashboard actions");
   Check(((StackPanel)startup.FindName("DashboardClocks")).Visibility==Visibility.Collapsed,"default dashboard hides optional clock controls");
   var personalRequests=new EmployeeRequestsWindow(worker,openTimeOff:true);var requestTabs=Descendants<TabControl>(personalRequests).Single();Check(Equals((requestTabs.SelectedItem as TabItem)?.Header,"Time off")&&ButtonNamed((TabItem)requestTabs.SelectedItem,"Request time off").IsEnabled,"personal time-off shortcut target opens directly on request tab");personalRequests.Close();
   var access=service.GrantDirectWorkCandidate(pending.Id,employee,null,today,null,"Synthetic project access");
   Check(!Descendants<Button>(dashboardWork).Any(b=>Equals(b.Content,"Record office time")||Equals(b.Content,"Record project time")),"dashboard has one combined time entry rather than separate shortcuts");
   bool combinedTimeFormReached=false;Exception? combinedTimeFormFailure=null;
   startup.ExerciseWeeklyTimeForm=form=>{try{
    combinedTimeFormReached=true;
    var type=Descendants<ComboBox>(form).Single(x=>x.Items.Cast<object>().Contains("Project")&&x.Items.Cast<object>().Contains("Office"));
    Check(type.Items.Count==2&&ButtonNamed(form,"Add to draft").IsEnabled,"combined weekly form offers both project and office time");
    type.SelectedItem="Office";
    Check(Descendants<ComboBox>(form).Any(x=>x.Items.Cast<object>().OfType<string>().Intersect(LocalPractice.OverheadCategories).Any()),"office categories available inside combined form");
    form.Close();
   }catch(Exception ex){combinedTimeFormFailure=ex;}};
   Click(ButtonNamed(dashboardWork,"Record time"));
   startup.ExerciseWeeklyTimeForm=null;
   if(combinedTimeFormFailure!=null)throw new InvalidOperationException("Combined time form exercise failed.",combinedTimeFormFailure);
   Check(combinedTimeFormReached&&((StackPanel)startup.FindName("DashboardPanel")).Visibility==Visibility.Visible,"Record time directly opens combined weekly form and returns to dashboard");

   var time=worker.SubmitDirectTimeCandidate(new(Guid.NewGuid(),access,"Structural design",today,WorkWindowFields.DecimalMinutes("2.5"),"Synthetic work"));
   bool expenseFormReached=false;Exception? expenseFormFailure=null;
   var expensePage=new WorkEntriesPage(worker,host,form=>{expenseFormReached=true;try{
    var projectChoice=Descendants<ComboBox>(form).Single(x=>x.ItemsSource is IEnumerable<DirectWorkChoice>);
    Check(projectChoice.Items.Count==1&&projectChoice.SelectedItem is DirectWorkChoice,"actual expense form offers authorized project without task");
    Descendants<ComboBox>(form).Single(x=>x.Items.Cast<object>().Contains("Travel")).SelectedItem="Travel";
    Descendants<TextBox>(form).Single(x=>x.MaxLength==20).Text="150";
    Descendants<TextBox>(form).Single(x=>x.MaxLength==1000).Text="Synthetic receipt";
    Click(ButtonNamed(form,"Save expense"));
   }catch(Exception ex){expenseFormFailure=ex;}});host.Content=expensePage;
   Click(ButtonNamed(expensePage,"Add expense"));
   if(expenseFormFailure!=null)throw new InvalidOperationException("Expense form exercise failed.",expenseFormFailure);
   Check(expenseFormReached,"actual expense form constructed");
   Check(worker.ReadMySubmissions(today,today).Count(x=>x.Kind=="Expense")==1,"actual Save expense action commits one record");
   var expense=worker.ReadMySubmissions(today,today).Single(x=>x.Kind=="Expense").Id;
   Check(service.ReadProjectPhases(pending.Id).Count==0&&worker.ReadMySubmissions(today,today).Any(x=>x.Id==expense&&x.Amount==150m),"task-free expense and time persist before optional planning");
   Check(!worker.ReadAttendancePreference().Enabled,"optional attendance disabled by default; manual work entry still works");
   var attendancePreference=service.ReadAttendancePreference();service.SaveAttendancePreference(attendancePreference.Revision,true);
   Check(worker.ReadAttendancePreference().Enabled,"employee sees enabled company attendance preference");
   Click(ButtonNamed(startup,"Dashboard"));
   Check(((StackPanel)startup.FindName("DashboardClocks")).Visibility==Visibility.Visible&&((Button)startup.FindName("ClockInButton")).IsEnabled,"enabled attendance exposes dashboard clock in");
   service.SaveAttendancePreference(service.ReadAttendancePreference().Revision,false);
   Check(!worker.ReadAttendancePreference().Enabled,"optional attendance can be disabled again");
   Click(ButtonNamed(startup,"Dashboard"));
   Check(((StackPanel)startup.FindName("DashboardClocks")).Visibility==Visibility.Collapsed,"disabling attendance hides dashboard clocks again");
   service.AddMileageRate(0,today,0.60m);
   Exception? mileageFailure=null;
   var mileagePage=new WorkEntriesPage(worker,host,form=>{try{
    var projectChoice=Descendants<ComboBox>(form).Single(x=>x.ItemsSource is IEnumerable<DirectWorkChoice>);
    Check(projectChoice.SelectedItem is DirectWorkChoice,"mileage form uses authorized project");
    Descendants<ComboBox>(form).Single(x=>x.Items.Cast<object>().Contains("Mileage")).SelectedItem="Mileage";
    Descendants<TextBox>(form).Single(x=>x.MaxLength==20).Text="10";
    Descendants<TextBox>(form).Single(x=>x.MaxLength==1000).Text="Synthetic site trip";
    Click(ButtonNamed(form,"Save expense"));
   }catch(Exception ex){mileageFailure=ex;}});
   host.Content=mileagePage;Click(ButtonNamed(mileagePage,"Add expense"));
   if(mileageFailure!=null)throw new InvalidOperationException("Mileage form failed.",mileageFailure);
   var mileage=worker.ReadMySubmissions(today,today).Single(x=>x.Kind=="Expense"&&x.Id!=expense);
   var ownGrid=Descendants<DataGrid>(mileagePage).Single(g=>g.ItemsSource is IEnumerable<OwnWorkSubmission>);Check(ownGrid.Columns.Any(c=>Equals(c.Header,"Business miles"))&&ownGrid.Items.OfType<OwnWorkSubmission>().Single(x=>x.Id==mileage.Id).MileageMiles==10m,"ordinary employee table displays submitted business miles directly");
   Check(mileage.MileageMiles==10m&&mileage.Amount==null&&worker.ReadMyMileageDetails(mileage.Id)?.Miles==10m&&!worker.Can("Billing.Rates"),"ordinary employee mileage record retains miles but not calculated amount or financial-rate permission");
   Check(service.ReadMileageFinancialDetails(mileage.Id)?.Reimbursement==6m,"authorized financial reviewer sees correct mileage reimbursement");
   var review=new WorkReviewPage(service,host,_=>"Synthetic reviewed evidence",_=>true);host.Content=review;
   var reviewGrid=Descendants<DataGrid>(review).Single(g=>g.ItemsSource is IEnumerable<WorkReviewRow>);
   var reviewTabs=Descendants<TabControl>(review).Single();
   var projectReviewTab=reviewTabs.Items.Cast<TabItem>().Single(x=>Equals(x.Header,"Review project work"));
   Check(Equals(reviewGrid.Columns[0].Header,"Client billable")&&reviewGrid.Columns[0] is DataGridTemplateColumn,"review table exposes leading three-state client billing checkbox");
   var legend=Descendants<CheckBox>(projectReviewTab).Where(x=>!x.IsHitTestVisible&&x.IsThreeState).ToArray();Check(legend.Length==3&&legend.Any(x=>Equals(x.Content,"Billable")&&x.IsChecked==true)&&legend.Any(x=>Equals(x.Content,"Nonbillable")&&x.IsChecked==false)&&legend.Any(x=>Equals(x.Content,"Not classified")&&x.IsChecked==null),"review table legend shows three actual noninteractive checkbox states");
   foreach(var id in new[]{time,expense})
   {
    reviewTabs.SelectedItem=projectReviewTab;
    var row=reviewGrid.Items.OfType<WorkReviewRow>().Single(x=>x.Id==id);Check(row.ClientBillable==null&&row.CanSelectBilling,"submitted row defaults to unclassified");
    row.ClientBillable=true;reviewGrid.SelectedItem=row;
    Check(reviewGrid.SelectedItem is WorkReviewRow selectedRow&&selectedRow.Id==id,"selected review row matches intended record "+id);
    Click(ButtonNamed(projectReviewTab,"Approve"));
    var saved=service.ReadBillingWork(today,today,false).SingleOrDefault(x=>x.Id==id);
    Check(saved?.Classification=="Billable"&&ReferenceEquals(reviewTabs.SelectedItem,projectReviewTab),"actual Approve saves selected billing classification without switching screens, record "+id+"; UI status: "+review.DecisionStatus);
   }
   var reportsPage=new ProjectReportsPage(service,host);host.Content=reportsPage;
   Check(ButtonNamed(reportsPage,"Pay period hours summary").IsEnabled&&ButtonNamed(reportsPage,"Employee time detail").IsEnabled,"employee reporting controls directly available on Reports");
   var payPolicy=new PayPeriodPolicy("Biweekly",today.AddDays(-3));service.SavePayPeriodSettings(service.ReadPayPeriodSettings().Revision,payPolicy);
   var reportWindow=new EmployeeTimeReportWindow(service,true);
   var dates=Descendants<DatePicker>(reportWindow).ToArray();var period=payPolicy.PeriodContaining(today);
   Check(dates.Length==2&&DateOnly.FromDateTime(dates[0].SelectedDate!.Value)==period.Start&&DateOnly.FromDateTime(dates[1].SelectedDate!.Value)==period.End,"pay period summary opens on correct current biweekly range");
   Click(ButtonNamed(reportWindow,"Previous period"));Check(DateOnly.FromDateTime(dates[0].SelectedDate!.Value)==period.Start.AddDays(-14)&&DateOnly.FromDateTime(dates[1].SelectedDate!.Value)==period.End.AddDays(-14),"previous pay period selects exact prior dates");
   Click(ButtonNamed(reportWindow,"Next period"));Click(ButtonNamed(reportWindow,"Generate"));
   var summaries=Descendants<DataGrid>(reportWindow).Single(g=>g.ItemsSource is IEnumerable<EmployeeHoursSummary>).Items.OfType<EmployeeHoursSummary>().ToArray();
   Check(summaries.Single(r=>r.EmployeeId==employee).ApprovedHours==2.5m,"actual Generate reports correct approved employee hours");
   dates[0].SelectedDate=period.End.AddDays(1).ToDateTime(TimeOnly.MinValue);dates[1].SelectedDate=period.Start.ToDateTime(TimeOnly.MinValue);Click(ButtonNamed(reportWindow,"Generate"));Check(!Descendants<DataGrid>(reportWindow).Any(g=>g.ItemsSource is IEnumerable<EmployeeHoursSummary>),"reversed employee report date range does not retain prior summary");
   reportWindow.Close();
   service.RecordBillingPolicy(new(pending.Id,"FixedFee",5000m,5000m,false,"Synthetic reviewed fixed-fee agreement"));
   var invoicePage=new InvoicePreparationPage(service,host,exerciseDraftForm:form=>{
    var desc=Descendants<TextBox>(form).Single(b=>b.MaxLength==1000);var amount=Descendants<TextBox>(form).Single(b=>b.MaxLength==20);
    Click(ButtonNamed(form,"Save worksheet"));Check(service.ReadInvoiceDrafts(pending.Id).Count==0&&Equals(desc.BorderBrush,Brushes.Firebrick)&&Equals(amount.BorderBrush,Brushes.Firebrick),"fixed-fee draft cannot save missing description and amount");
    desc.Text="Synthetic design milestone";amount.Text="2500";
    Check(!Equals(desc.BorderBrush,Brushes.Firebrick)&&!Equals(amount.BorderBrush,Brushes.Firebrick),"fixed-fee draft errors clear when corrected");
    Click(ButtonNamed(form,"Save worksheet"));
   });host.Content=invoicePage;
   var projectPicker=Descendants<ComboBox>(invoicePage).Single(c=>c.ItemsSource is IEnumerable<PendingProject>);projectPicker.SelectedItem=projectPicker.Items.OfType<PendingProject>().Single(p=>p.Id==pending.Id);
   Click(ButtonNamed(invoicePage,"New worksheet"));
   var savedDraft=service.ReadInvoiceDrafts(pending.Id).Single();
   Check(savedDraft.State=="Draft"&&savedDraft.Total==2500m&&service.ReadInvoiceDraft(pending.Id,savedDraft.Id).Lines.Count==1,"actual fixed-fee draft action saves 2500 USD without adding time or expense charges");
   worker.Logout();
   var phase=service.CreateProjectPhase(pending.Id,"Design",today,today.AddDays(2));
   var task=service.CreateProjectTask(pending.Id,new ProjectTaskPlan(phase,employee,"Calculations",today,today.AddDays(1),480));
   var planning=new ProjectPlanningPage(service,pending.Id,host);host.Content=planning;
   planning.Measure(new Size(560,480));planning.Arrange(new Rect(0,0,560,480));
   var phaseGrid=Descendants<DataGrid>(planning).Single(g=>g.ItemsSource is IEnumerable<ProjectPhase>);
   var taskGrid=Descendants<DataGrid>(planning).Single(g=>g.ItemsSource is IEnumerable<ProjectTask>);
   Check(phaseGrid.Items.Count==1&&taskGrid.Items.Count==1,"optional planning lists actual phase and task");
   phaseGrid.SelectedIndex=0;taskGrid.SelectedIndex=0;
   Check(ButtonNamed(planning,"Edit phase").IsEnabled&&ButtonNamed(planning,"Edit planned task").IsEnabled,"selected phase and task can be edited");
   Check(Descendants<GroupBox>(planning).Where(g=>Equals(g.Header,"Phases")||Equals(g.Header,"Tasks")).All(g=>g.ActualHeight>=70),"compact planning layout preserves both list viewports");
   planning.Measure(new Size(560,250));planning.Arrange(new Rect(0,0,560,250));planning.UpdateLayout();
   var planningViewport=(ScrollViewer)planning.Content;
   Check(planningViewport.VerticalScrollBarVisibility==ScrollBarVisibility.Auto&&planningViewport.ExtentHeight>planningViewport.ViewportHeight,"short planning viewport scrolls rather than clipping task rows");
   service.Logout();
   var reopened=ProductionAcceptanceStartup.Open(root,new[]{"--configured-acceptance-session",session.SessionId}).Service;
   Check(reopened.Login("owner",pw)&&reopened.ReadConfiguredProjectFolder(pending.Id)==projectFolder&&reopened.ReadAdministrativeFolder("Proposal",proposal.Id)==adminFolder,"same session reopens with both folder bindings");
   reopened.Logout();
   VerifyInstalledReportTabOrder(root,pw,host);
   Console.WriteLine("CRC WPF DESKTOP WORKFLOW REGRESSION: PASS");
   return 0;
  }
  catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
 }
 static void VerifyInstalledReportTabOrder(string root,string pw,Window host)
 {
  var profile=Directory.CreateDirectory(Path.Combine(root,"report54")).FullName;
  var projects=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(profile,"Projects"));
  var backups=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(profile,"Backups"));
  var admin=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(profile,"Admin"));
  var binding=new InstalledReleaseAuthorization.Binding(new string('a',40),new string('b',64),new string('c',64),"unsigned",new string('d',64),"unsigned");
  var opened=ProductionWorkspaceStartupCandidate.CreateNew(profile,projects,backups,binding);
  var service=opened.Service;
  service.BootstrapConfiguredFirm("Synthetic installed report","owner",pw,"CL","Standard",automaticProjectFolders:true,administrativeRoot:admin,initialProjectRoot:projects,initialBackupRoot:backups);
  Check(service.Login("owner",pw)&&service.CanReadProjectAccounting(),"release-bound report fixture has actual installed read-only permission");
  var client=service.SaveClient(new Client(0,"","Business / Company","Synthetic report client","","","","","","","","","","","Active"));
  var proposal=service.CreateProposal(new(client,"Synthetic report project","123 Synthetic street","Synthetic scope",1000m));
  var review=new ConflictReviewInput("Synthetic jurisdiction","No","No","No","No","Synthetic review");
  service.RecordProposalConflictReview(proposal,1,null,review,true);
  var hash=service.RecordProposalIssued(proposal,1);
  var project=service.AcceptProposalWithAgreement(proposal,hash,"Signed proposal","test.pdf","%PDF-1.7\nSynthetic agreement\n%%EOF"u8.ToArray(),"Reviewed",true).ProjectId!.Value;
  var agreement=service.ReadProjectHandoff(project).CurrentAgreement!;
  service.RecordConflictReview(project,null,review,true);
  Check(service.AuthorizeProjectStart(project,hash,agreement.Id,agreement.PdfHash,true,"Synthetic start")=="Active","installed report fixture project active");
  var page=new ProjectReportsPage(service,host);host.Content=page;
  var picker=Descendants<ComboBox>(page).Single(c=>c.ItemsSource is IEnumerable<PendingProject>);
  picker.SelectedItem=picker.Items.OfType<PendingProject>().Single(p=>p.Id==project);
  var tabs=Descendants<TabControl>(page).Single();
  var operations=tabs.Items.OfType<TabItem>().Single(t=>Equals(t.Header,"Operations"));
  var costs=tabs.Items.OfType<TabItem>().Single(t=>Equals(t.Header,"Project costs"));
  var finance=(TextBlock)((ScrollViewer)costs.Content).Content;
  tabs.SelectedItem=operations;
  Click(ButtonNamed(page,"View report"));
  tabs.SelectedItem=costs;
  Check(finance.Text.Contains("MANAGER.IO — READ ONLY")&&finance.Text.Contains("Accounting status: NotConfigured")&&finance.Text.Contains("Tagged invoices issued in period: Unavailable"),"operations-first report retrieves accounting status without second click or false zero");
  Click(ButtonNamed(page,"View report"));
  Check(finance.Text.Contains("Accounting status: NotConfigured"),"costs-first report retrieves same accounting status");
  Descendants<DatePicker>(page).First().SelectedDate=DateTime.Today.AddDays(-10);
  Check(finance.Text.Length==0,"changed date clears previous accounting result");
  tabs.SelectedItem=tabs.Items.OfType<TabItem>().Single(t=>Equals(t.Header,"Closeout review (all dates)"));
  Click(ButtonNamed(page,"View report"));
  Check(finance.Text.Length==0,"all-dates closeout does not retrieve dated accounting");
  service.Logout();
 }

}
