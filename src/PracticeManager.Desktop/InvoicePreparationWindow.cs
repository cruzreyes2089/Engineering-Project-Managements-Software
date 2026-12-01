using System.Globalization;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;
internal sealed class InvoicePreparationWindow:Window
{
 public InvoicePreparationWindow(LocalPractice service)
 {
  Title="Project billing";Width=1120;Height=700;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  Content=new InvoicePreparationPage(service,this);
 }
}
internal sealed class InvoicePreparationPage:UserControl
{
 readonly Window owner;
 readonly LocalPractice service;readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
 readonly ComboBox projects=new(){DisplayMemberPath="ReportLabel"},employees=new(){DisplayMemberPath="Name"};
 readonly DataGrid candidates=WorkWindowFields.Grid(),drafts=WorkWindowFields.Grid(),rates=WorkWindowFields.Grid();
 readonly DatePicker issue=new(){SelectedDate=DateTime.Today},due=new(){SelectedDate=DateTime.Today.AddDays(30)};
 readonly TextBlock policyText=new(){TextWrapping=TextWrapping.Wrap};
 readonly RowDefinition sourceRow=new();readonly DockPanel sourcePanel=new();
 readonly Dictionary<string,Button> actions=new();bool hasPolicy,canEdit,canApprove,canExport,canCompare;BillingPolicy? loadedPolicy;
 readonly Action<Window>? exerciseDraftForm;
 public InvoicePreparationPage(LocalPractice service,Window owner,bool ratesOnly=false,Action<Window>? exerciseDraftForm=null)
 {
  this.service=service;this.owner=owner;this.exerciseDraftForm=exerciseDraftForm;
  var root=new DockPanel{Margin=new Thickness(16)};var h=new StackPanel();h.Children.Add(new TextBlock{Text="Project billing",FontSize=24,FontWeight=FontWeights.SemiBold});h.Children.Add(new TextBlock{Text="Prepare internal billing worksheets here. Create and issue official invoices and record payments in Manager.io. Worksheets are not invoices or accounting entries.",TextWrapping=TextWrapping.Wrap});h.Children.Add(status);DockPanel.SetDock(h,Dock.Top);root.Children.Add(h);var tabs=new TabControl();
  if(ratesOnly){if(!service.Can("Billing.Rates"))throw new UnauthorizedAccessException();h.Children.Clear();h.Children.Add(new TextBlock{Text="Restricted employee billing and labor cost rates",FontSize=20,FontWeight=FontWeights.SemiBold});h.Children.Add(status);root.Children.Add(BuildRates());Content=root;return;}
  if(service.Can("Billing.Invoices.View"))tabs.Items.Add(new TabItem{Header="Billing worksheets",Content=BuildInvoices()});

  root.Children.Add(tabs);Content=root;
 }
 void Run(Action a){try{a();}catch(UnauthorizedAccessException){hasPolicy=false;loadedPolicy=null;policyText.Text="";status.Text="Access denied.";candidates.ItemsSource=drafts.ItemsSource=rates.ItemsSource=null;}catch(ArgumentException e){status.Text=e.Message;}catch(Exception){hasPolicy=false;loadedPolicy=null;policyText.Text="";candidates.ItemsSource=drafts.ItemsSource=rates.ItemsSource=null;status.Text="Operation failed. Refresh before retrying.";}finally{UpdateActions();}}
 long Project()=>projects.SelectedItem is PendingProject p?p.Id:throw new ArgumentException("Select an authorized project.");
 long Employee()=>employees.SelectedItem is EmployeeRecord e?e.Id:throw new ArgumentException("Select employee.");
 UIElement BuildInvoices()
 {
  var p=new DockPanel();var head=new StackPanel();head.Children.Add(ProjectPickerFilters.Build(service,projects,true,message=>status.Text=message));canEdit=service.Can("Billing.Invoices.Edit");canApprove=service.Can("Billing.Invoices.Approve");canExport=service.Can("Billing.Invoices.Export");canCompare=service.CanCompareInvoiceCandidate();head.Children.Add(new TextBlock{Text="Project"});head.Children.Add(projects);head.Children.Add(policyText);var bar=new WrapPanel();bar.Children.Add(new TextBlock{Text="Draft date"});bar.Children.Add(issue);bar.Children.Add(new TextBlock{Text="Due date"});bar.Children.Add(due);
  void Add(WrapPanel panel,string key,string label,Action action){var b=new Button{Content=label,Margin=new Thickness(2),IsEnabled=false};b.Click+=(_,_)=>Run(action);panel.Children.Add(b);actions.Add(key,b);}
  Add(bar,"policy","Set billing terms",Policy);WorkWindowFields.Button(bar,"Refresh",()=>Run(RefreshInvoices));Add(bar,"create","New worksheet",Create);Add(bar,"view","View worksheet",ViewDraft);Add(bar,"approve","Approve",()=>Decide(true));Add(bar,"export","Export CSV",Export);head.Children.Add(bar);
  if(service.CanReadProjectAccounting())Add(bar,"accounting","Manager invoices",()=>new ProjectAccountingWindow(service,Project()){Owner=owner}.ShowDialog());
  var extra=new WrapPanel();Add(extra,"cancel","Cancel unsent draft",()=>Decide(false));Add(extra,"hold","Place on hold",Hold);Add(extra,"history","Hold history",HoldEvidence);Add(extra,"release","Release hold",ReleaseHold);
  if(canCompare)Add(extra,"compare","Compare Manager candidate",()=>{var d=Selected();new InvoiceCandidateWindow(service,Project(),d){Owner=owner}.ShowDialog();});
  Add(extra,"word","Save review copy (Word)",()=>{var d=Selected();var project=Project();ReviewDocumentSave.Save(owner,"invoice-review.docx",()=>service.PrepareInvoiceReviewDocx(project,d.Id,d.PayloadHash));});
  Add(extra,"documents","Review copy history",()=>{var d=Selected();var project=Project();new ReviewDocumentHistoryWindow(()=>service.ReadInvoiceReviewDocuments(project,d.Id),r=>service.RetrieveInvoiceReviewDocument(project,d.Id,r.Id,r.Sha256)){Owner=owner}.ShowDialog();});
  head.Children.Add(new Expander{Header="Other worksheet actions",Content=extra,IsExpanded=false});
  DockPanel.SetDock(head,Dock.Top);p.Children.Add(head);
  candidates.SelectionMode=DataGridSelectionMode.Extended;WorkWindowFields.Columns(candidates,("Source","SourceId"),("Date","Date"),("Employee","Employee"),("Kind","Kind"),("Description","Description"),("Hours","Hours"),("Bill rate USD/h","BillingRate"),("Line USD","Amount"),("Status","Status"));candidates.Columns[0].Visibility=Visibility.Collapsed;
  WorkWindowFields.Columns(drafts,("Draft","Number"),("Date","InvoiceDate"),("Due","DueDate"),("Total USD","Total"),("State","State"),("Reconciliation hold","ReconciliationHold"));
  var split=new Grid();split.RowDefinitions.Add(sourceRow);split.RowDefinitions.Add(new RowDefinition());var sourceLabel=new TextBlock{Text="Eligible time and expense charges",FontWeight=FontWeights.SemiBold,Margin=new Thickness(4)};DockPanel.SetDock(sourceLabel,Dock.Top);sourcePanel.Children.Add(sourceLabel);sourcePanel.Children.Add(candidates);var draftPanel=new DockPanel();var draftLabel=new TextBlock{Text="Billing worksheets",FontWeight=FontWeights.SemiBold,Margin=new Thickness(4)};DockPanel.SetDock(draftLabel,Dock.Top);draftPanel.Children.Add(draftLabel);draftPanel.Children.Add(drafts);Grid.SetRow(sourcePanel,0);Grid.SetRow(draftPanel,1);split.Children.Add(sourcePanel);split.Children.Add(draftPanel);p.Children.Add(split);projects.SelectionChanged+=(_,_)=>Run(RefreshInvoices);drafts.SelectionChanged+=(_,_)=>UpdateActions();candidates.SelectionChanged+=(_,_)=>UpdateActions();issue.SelectedDateChanged+=(_,_)=>{candidates.ItemsSource=null;hasPolicy=false;UpdateActions();status.Text="Refresh for the new draft date.";};due.SelectedDateChanged+=(_,_)=>UpdateActions();UpdateActions();return p;
 }
 void UpdateActions(){if(actions.Count==0)return;var d=drafts.SelectedItem as InvoiceDraftSummary;var selected=projects.SelectedItem is PendingProject;var dated=issue.SelectedDate is DateTime a&&due.SelectedDate is DateTime b&&b>=a;void Set(string key,bool value){if(actions.TryGetValue(key,out var button))button.IsEnabled=value;}
  Set("policy",selected&&canEdit&&!hasPolicy&&policyText.Text=="No reviewed billing policy.");Set("create",selected&&canEdit&&hasPolicy&&dated&&loadedPolicy!=null&&(loadedPolicy.Mode!="Hourly"||candidates.SelectedItems.Count>0)&&candidates.SelectedItems.Cast<InvoiceCandidate>().All(x=>x.Status=="Eligible"));Set("view",d!=null);Set("approve",canApprove&&d?.State=="Draft");Set("cancel",canEdit&&d?.State=="Draft");Set("hold",canEdit&&canApprove&&d is {State:"Approved",ReconciliationHold:false});Set("release",canEdit&&canApprove&&d is {State:"Approved",ReconciliationHold:true});Set("history",d!=null);Set("export",canExport&&d is {State:"Approved",ReconciliationHold:false});Set("word",canExport&&d is {State:"Approved",ReconciliationHold:false});Set("documents",canExport&&d?.State=="Approved");Set("compare",canCompare&&d!=null);Set("accounting",selected);}
 void RefreshInvoices()
 {
  hasPolicy=false;loadedPolicy=null;policyText.Text="";candidates.ItemsSource=drafts.ItemsSource=null;UpdateActions();var project=Project();var policy=service.ReadBillingPolicy(project);
  policyText.Text=policy==null?"No reviewed billing policy.":$"{(policy.Mode=="FixedFee"?"Fixed fee":policy.Mode)} • fixed limit {policy.FixedLimit:C2} • total cap {(policy.TotalLimit.HasValue?policy.TotalLimit.Value.ToString("C2"):"not set")} • separate expenses {(policy.Expenses?"allowed":"not allowed")}";
  var showSources=policy!=null&&(policy.Mode!="FixedFee"||policy.Expenses);sourcePanel.Visibility=showSources?Visibility.Visible:Visibility.Collapsed;sourceRow.Height=showSources?new GridLength(1,GridUnitType.Star):new GridLength(0);drafts.ItemsSource=service.ReadInvoiceDrafts(project);if(policy!=null){if(policy.Mode!="FixedFee"||policy.Expenses)candidates.ItemsSource=service.ReadInvoiceCandidates(project,WorkWindowFields.Day(issue));loadedPolicy=policy;hasPolicy=true;}UpdateActions();status.Text=policy?.Mode=="FixedFee"&&!policy.Expenses?"Use New worksheet to enter a fixed-fee milestone. Time and expenses are not charged separately.":"";
 }
 static TextBox Field(StackPanel panel,string label,string value=""){var x=new TextBox{Text=value,MaxLength=1000};RequiredFields.Add(panel,label,x);return x;}
 static decimal Money(TextBox box)=>decimal.TryParse(box.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var d)?d:throw new ArgumentException("Enter USD amount as 1200.00.");
 bool Dialog(string title,StackPanel panel,Action save)=>ShowEditor(owner,title,panel,save);
 static bool ShowEditor(Window owner,string title,StackPanel panel,Action save)
 {
  var w=new Window{Owner=owner,Title=title,Width=540,Height=540,WindowStartupLocation=WindowStartupLocation.CenterOwner};var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};panel.Children.Add(feedback);var b=new Button{Content="Confirm"};panel.Children.Add(b);w.Content=new ScrollViewer{Content=panel};b.Click+=(_,_)=>{try{if(!RequiredFields.CheckRegistered(feedback,panel))return;save();w.DialogResult=true;}catch(ArgumentException e){feedback.Text=e.Message;}catch(UnauthorizedAccessException){feedback.Text="Access denied.";}catch(Exception){feedback.Text="Operation failed; verify history before retrying.";b.IsEnabled=false;}};return w.ShowDialog()==true;
 }
 void AfterInvoiceSave(string message){try{RefreshInvoices();status.Text=message;}catch(Exception){hasPolicy=false;loadedPolicy=null;policyText.Text="";candidates.ItemsSource=drafts.ItemsSource=null;status.Text=message+" Refresh failed; reload before another action.";}}
 void Policy()
 {
  if(EditBillingPolicy(service,owner,Project()))AfterInvoiceSave("Billing terms recorded.");
 }
 internal static bool EditBillingPolicy(LocalPractice service,Window owner,long project)
 {
  if(service.ReadBillingPolicy(project)!=null)throw new ArgumentException("Policy already recorded.");
  var accepted=service.ReadAcceptedBillingFee(project);var acceptedText=accepted.ToString("0.00",CultureInfo.InvariantCulture);
  var p=new StackPanel{Margin=new Thickness(16)};p.Children.Add(new TextBlock{Text=$"Accepted proposal: {accepted:C2}. Confirm terms against the signed agreement. This does not amend it.",TextWrapping=TextWrapping.Wrap});
  var mode=new ComboBox{ItemsSource=new[]{new KeyValuePair<string,string>("FixedFee","Fixed fee"),new KeyValuePair<string,string>("Hourly","Hourly"),new KeyValuePair<string,string>("Hybrid","Hybrid")},DisplayMemberPath="Value",SelectedValuePath="Key",SelectedIndex=0};RequiredFields.Add(p,"Billing method",mode);
  var fixedLimit=Field(p,"Fixed-fee component (USD)",acceptedText);var total=new TextBox{MaxLength=20};var uncapped=new CheckBox{Content="Agreement has no separate total cap"};var capLabel=RequiredFields.Add(p,"Total contract cap (USD)",total,true,()=>uncapped.IsChecked==true||decimal.TryParse(total.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var cap)&&cap>=0);p.Children.Add(uncapped);RequiredFields.Register(fixedLimit,()=>decimal.TryParse(fixedLimit.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var fee)&&fee>=0,"Enter a valid fixed-fee component.");
  var expense=new CheckBox{Content="Agreement permits separate expense charges"};p.Children.Add(expense);var note=Field(p,"Signed agreement reference / review note");
  void UpdateMode(){var key=(string)mode.SelectedValue;fixedLimit.IsReadOnly=key!="Hybrid";fixedLimit.Text=key=="Hourly"?"0":key=="FixedFee"?acceptedText:"";}mode.SelectionChanged+=(_,_)=>UpdateMode();UpdateMode();
  void UpdateCap(){total.IsEnabled=uncapped.IsChecked!=true;if(!total.IsEnabled)total.Clear();capLabel.Inlines.Clear();capLabel.Inlines.Add(new System.Windows.Documents.Run("Total contract cap (USD)"));if(total.IsEnabled)capLabel.Inlines.Add(new System.Windows.Documents.Run(" *"){Foreground=System.Windows.Media.Brushes.Firebrick});RequiredFields.Recheck(total);}uncapped.Checked+=(_,_)=>UpdateCap();uncapped.Unchecked+=(_,_)=>UpdateCap();
  return ShowEditor(owner,"Set billing terms",p,()=>{var key=(string)mode.SelectedValue;decimal? cap=uncapped.IsChecked==true?null:Money(total);service.RecordBillingPolicy(new(project,key,Money(fixedLimit),cap,expense.IsChecked==true,note.Text));});
 }
 void Create()
 {
  var project=Project();var date=WorkWindowFields.Day(issue);var deadline=WorkWindowFields.Day(due);var policy=service.ReadBillingPolicy(project)??throw new ArgumentException("Set billing terms first.");
  var ids=candidates.SelectedItems.Cast<InvoiceCandidate>().Select(x=>x.SourceId).ToArray();var p=new StackPanel{Margin=new Thickness(16)};
  var fixedOnly=policy.Mode=="FixedFee"&&!policy.Expenses;var needFee=policy.Mode!="Hourly"&&ids.Length==0;
  p.Children.Add(new TextBlock{Text=((PendingProject)projects.SelectedItem).ReportLabel,FontSize=18,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
  if(fixedOnly){var reserved=service.ReadInvoiceDrafts(project).Where(d=>d.State!="Cancelled").Sum(d=>d.Total);p.Children.Add(new TextBlock{Text=$"Fixed-fee limit: {policy.FixedLimit:C2}\nNoncancelled internal drafts: {reserved:C2}\nRemaining internal draft capacity: {Math.Max(0,Math.Min(policy.FixedLimit,policy.TotalLimit??policy.FixedLimit)-reserved):C2}",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)});}
  else p.Children.Add(new TextBlock{Text=$"{ids.Length} selected eligible time / expense charges. Add a fixed-fee milestone only if permitted by the agreement.",TextWrapping=TextWrapping.Wrap});
  var description=new TextBox{MaxLength=1000};var amount=new TextBox{MaxLength=20};
  if(policy.Mode!="Hourly"){RequiredFields.Add(p,needFee?"Invoice description":"Fixed-fee description (if adding a milestone)",description,needFee,()=>!needFee&&string.IsNullOrWhiteSpace(amount.Text)||!string.IsNullOrWhiteSpace(description.Text));RequiredFields.Add(p,needFee?"Invoice amount (USD)":"Fixed-fee amount (USD, if adding a milestone)",amount,needFee,()=>!needFee&&string.IsNullOrWhiteSpace(description.Text)&&string.IsNullOrWhiteSpace(amount.Text)||decimal.TryParse(amount.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var v)&&v>0);}
  var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};p.Children.Add(feedback);var key=Guid.NewGuid();
  var win=new Window{Owner=exerciseDraftForm==null?owner:null,Title="New billing worksheet",Width=540,Height=480,WindowStartupLocation=WindowStartupLocation.CenterOwner};var save=new Button{Content="Save worksheet"};p.Children.Add(save);p.Children.Add(new Button{Content="Cancel",IsCancel=true});win.Content=new ScrollViewer{Content=p};
  bool created=false;
  save.Click+=(_,_)=>{try{if(created)return;var addFee=policy.Mode!="Hourly"&&(needFee||!string.IsNullOrWhiteSpace(description.Text)||!string.IsNullOrWhiteSpace(amount.Text));if(addFee&&!RequiredFields.Check(feedback,(description,!string.IsNullOrWhiteSpace(description.Text),"Enter invoice description."),(amount,decimal.TryParse(amount.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value)&&value>0,"Enter positive invoice amount.")))return;
   IReadOnlyList<FixedFeeInput> fees=addFee?new[]{new FixedFeeInput(description.Text,Money(amount))}:Array.Empty<FixedFeeInput>();service.CreateInvoiceDraft(new(key,project,date,deadline,fees,ids));created=true;if(exerciseDraftForm==null)win.DialogResult=true;
  }catch(ArgumentException ex){feedback.Text=ex.Message;}catch(UnauthorizedAccessException){feedback.Text="Access denied.";}catch(Exception){feedback.Text="Save not confirmed. Refresh draft history before retrying.";save.IsEnabled=false;}};
  if(exerciseDraftForm==null)win.ShowDialog();else exerciseDraftForm(win);if(created)AfterInvoiceSave("Internal draft saved.");
 }
 InvoiceDraftSummary Selected()=>drafts.SelectedItem as InvoiceDraftSummary??throw new ArgumentException("Select draft.");
 void ViewDraft(){var d=Selected();var detail=service.ReadInvoiceDraft(Project(),d.Id);var g=WorkWindowFields.Grid();WorkWindowFields.Columns(g,("Kind","Kind"),("Description","Description"),("Hours","Hours"),("Rate","BillingRate"),("Amount","Amount"));g.ItemsSource=detail.Lines;new Window{Owner=owner,Title=$"{d.Number} — {d.State}{(detail.Summary.ReconciliationHold?" — HOLD":"")} — {d.Total:C2}",Width=820,Height=440,Content=g,WindowStartupLocation=WindowStartupLocation.CenterOwner}.ShowDialog();}
 void Decide(bool yes){var d=Selected();var project=Project();var own=yes&&service.InvoiceApprovalRequiresOwnerConfirmation(project,d.Id,d.PayloadHash);var note=WorkWindowFields.Note(owner,own?"Owner self-approval justification (no posting)":yes?"Approve internal draft (no posting)":"Cancel unsent draft");if(note==null)return;if(own&&MessageBox.Show(owner,"You created this draft. Explicitly approve it under the enabled single-owner exception? This is not external invoice issuance.","Owner exception",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;var result=service.DecideInvoiceDraft(project,d.Id,d.PayloadHash,yes,note,own);AfterInvoiceSave(result+".");}
 void Hold()
 {
  var d=Selected();var project=Project();
  if(d.State!="Approved"||d.ReconciliationHold)throw new ArgumentException("Select approved draft not already on hold.");
  if(MessageBox.Show(owner,"Protect this approved draft from further exports while investigating a discrepancy. Existing external invoices, exported files, source allocations and contractual caps are unchanged. An independent reviewer may release only a verified correct, externally unissued draft. Continue?","Place reconciliation hold",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
  var note=WorkWindowFields.Note(owner,"Document discrepancy and required accounting investigation");if(note==null)return;
  service.HoldApprovedInvoice(project,d.Id,d.PayloadHash,note,true);AfterInvoiceSave("Hold recorded; no accounting transaction created.");
 }
 void HoldEvidence()
 {
  var d=Selected();var history=service.ReadInvoiceHoldHistory(Project(),d.Id);var grid=WorkWindowFields.Grid();
  WorkWindowFields.Columns(grid,("Event","EventId"),("Kind","Kind"),("Prior","PriorEventId"),("Reason","Reason"),("Evidence reference","EvidenceReference"),("Actor","ActorId"),("Recorded UTC","RecordedUtc"),("Payload SHA256","PayloadHash"));grid.ItemsSource=history;
  new Window{Owner=owner,Title="Immutable invoice hold history — "+d.Number,Width=1000,Height=460,Content=grid,WindowStartupLocation=WindowStartupLocation.CenterOwner}.ShowDialog();
 }
 void ReleaseHold()
 {
  var d=Selected();var project=Project();var hold=service.ReadApprovedInvoiceHold(project,d.Id)??throw new ArgumentException("Select a currently held draft.");
  var p=new StackPanel{Margin=new Thickness(16)};p.Children.Add(new TextBlock{Text="Independent reviewer only. Release restores internal preparation, not an issued invoice. Do not release an erroneous, issued, paid or uncertain draft. Review authoritative external accounting and off-system evidence; an absent API match alone is insufficient.",TextWrapping=TextWrapping.Wrap});
  var evidence=Field(p,"Independent accounting evidence reference");var reason=Field(p,"Reason the discrepancy is resolved");var correct=new CheckBox{Content="Original draft independently verified correct."};var unissued=new CheckBox{Content=new TextBlock{Text="Complete independent review confirms no external issuance, settlement or unresolved accounting action.",TextWrapping=TextWrapping.Wrap}};p.Children.Add(correct);p.Children.Add(unissued);
  if(Dialog("Independent release of hold #"+hold.EventId,p,()=>service.ReleaseApprovedInvoiceHold(project,d.Id,hold.EventId,d.PayloadHash,evidence.Text,reason.Text,correct.IsChecked==true,unissued.IsChecked==true)))AfterInvoiceSave("Hold release recorded.");
 }
 void Export()
 {
  var d=Selected();var project=Project();var picker=new SaveFileDialog{FileName=d.Number+".csv",Filter="CSV file (*.csv)|*.csv",DefaultExt=".csv",OverwritePrompt=true};if(picker.ShowDialog(owner)!=true)return;
  if(!string.Equals(Path.GetExtension(picker.FileName),".csv",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Use .csv extension.");
  _=LocalStoragePath.FilePath(picker.FileName,mustExist:false,mustBeNew:true,rejectSidecars:true);if(Project()!=project)throw new ArgumentException("Project selection changed.");var data=service.ExportInvoiceDraftCsv(project,d.Id,d.PayloadHash);var bytes=Encoding.UTF8.GetBytes("\uFEFF"+data);try{VerifiedDocumentFile.Save(picker.FileName,".csv",bytes,Convert.ToHexString(SHA256.HashData(bytes)));}finally{CryptographicOperations.ZeroMemory(bytes);}status.Text="Approved internal draft export saved. Not an issued invoice or posting.";
 }
 UIElement BuildRates()
 {
  var p=new DockPanel();var head=new WrapPanel();employees.ItemsSource=service.ReadEmployees().Where(e=>e.Active).ToArray();head.Children.Add(employees);WorkWindowFields.Button(head,"Refresh",()=>Run(RefreshRates));WorkWindowFields.Button(head,"Record effective rate",()=>Run(RecordRate));DockPanel.SetDock(head,Dock.Top);p.Children.Add(head);WorkWindowFields.Columns(rates,("Effective","EffectiveOn"),("Billing USD/h","BillingRate"),("Restricted cost USD/h","CostRate"));p.Children.Add(rates);employees.SelectionChanged+=(_,_)=>Run(RefreshRates);return p;
 }
 void RefreshRates(){rates.ItemsSource=null;rates.ItemsSource=service.ReadEmployeeRates(Employee());}
 void RecordRate(){var employee=Employee();var p=new StackPanel{Margin=new Thickness(16)};var date=new DatePicker{SelectedDate=DateTime.Today};RequiredFields.Add(p,"Effective date",date);var bill=Field(p,"Billing USD/hour");var cost=Field(p,"Cost USD/hour");foreach(var field in new[]{bill,cost})RequiredFields.Register(field,()=>decimal.TryParse(field.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var amount)&&amount>=0,"Enter a valid nonnegative rate.");if(Dialog("Record effective rates",p,()=>service.RecordEmployeeRate(new(employee,WorkWindowFields.Day(date),Money(bill),Money(cost))))){try{RefreshRates();status.Text="Rate recorded.";}catch(Exception){rates.ItemsSource=null;status.Text="Rate recorded. Refresh failed; reload before retrying.";}}}
}
