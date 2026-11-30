using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;
// Keep a modal wrapper for callers outside the primary shell; the shell hosts the page directly.
internal sealed class EngagementWindow:Window
{
 public EngagementWindow(LocalPractice service)
 {
  Title="Projects & proposals";Width=1060;Height=650;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  Content=new EngagementPage(service,this);
 }
}
internal sealed class EngagementPage:UserControl
{
 readonly Window owner;
 public bool HasOpenProposalForm=>!ReferenceEquals(proposalBody.Content,proposals);
 public void RefreshPage(){if(!HasOpenProposalForm)Refresh();}
 readonly LocalPractice service;
 readonly Func<string?>? selectAcceptancePdf;
 readonly DataGrid proposals=new(){AutoGenerateColumns=false,IsReadOnly=true,CanUserAddRows=false,SelectionMode=DataGridSelectionMode.Single};
 readonly DataGrid projects=new(){AutoGenerateColumns=false,IsReadOnly=true,CanUserAddRows=false,SelectionMode=DataGridSelectionMode.Single};
 readonly TextBox search=new(){MaxLength=150,MinWidth=250,ToolTip="Search number, client, title or project address"};
 readonly ComboBox projectState=new(){ItemsSource=new[]{new KeyValuePair<string,string>("All","All projects"),new KeyValuePair<string,string>("Pending","Pending"),new KeyValuePair<string,string>("Active","Active"),new KeyValuePair<string,string>("OperationalClosed","Closed")},DisplayMemberPath="Value",SelectedValuePath="Key",SelectedIndex=0,MinWidth=150};
 readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap},nextStep=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,6),FontWeight=FontWeights.SemiBold};
 readonly TabControl tabs=new();
 readonly ContentControl proposalBody=new();
 readonly StackPanel proposalTools=new();
 TabItem? projectTab;
 readonly Button edit=new(){Content="Edit draft"},issue=new(){Content="Issue proposal"},accept=new(){Content="Accept proposal"},reject=new(){Content="Reject proposal"},snapshot=new(){Content="View issued proposal"};
 public EngagementPage(LocalPractice service,Window owner,Func<string?>? selectAcceptancePdf=null)
 {
  this.service=service;this.owner=owner;this.selectAcceptancePdf=selectAcceptancePdf;
  var root=new DockPanel{Margin=new Thickness(16)};var header=new StackPanel();
  header.Children.Add(new TextBlock{Text="Projects & proposals",FontSize=24,FontWeight=FontWeights.SemiBold});
  header.Children.Add(new TextBlock{Text="Track proposals prepared outside the application. Record issue and acceptance to create a pending project; review the agreement before starting work.",TextWrapping=TextWrapping.Wrap});
  var searchBar=new WrapPanel();searchBar.Children.Add(new TextBlock{Text="Search number, client, title or project address",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)});searchBar.Children.Add(search);WorkWindowFields.Button(searchBar,"Clear",()=>{search.Clear();projectState.SelectedIndex=0;});header.Children.Add(searchBar);header.Children.Add(status);DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);

  void Col(DataGrid g,string label,string prop)=>g.Columns.Add(new DataGridTextColumn{Header=label,Binding=new Binding(prop),Width=DataGridLength.Auto});
  foreach(var (label,prop) in new[]{("Number","Number"),("Client","ClientName"),("Title","Title"),("Project address","Site"),("Fee (USD)","Fee"),("Revision","Revision"),("Status","State")})Col(proposals,label,prop);
  foreach(var (label,prop) in new[]{("Project","Number"),("Proposal","ProposalNumber"),("Client","ClientName"),("Title","Title"),("Project address","Site"),("Status","State"),("Setup","SetupState"),("Conflict screening","ConflictStatus")})Col(projects,label,prop);
  var pp=new DockPanel();var buttons=new WrapPanel();
  var create=new Button{Content="New proposal",IsEnabled=service.Can("Engagements.Edit")&&service.Can("Engagements.View")&&service.Can("Clients.View")};
  var refresh=new Button{Content="Refresh"};create.Click+=(_,_)=>Run(()=>Edit(null));edit.Click+=(_,_)=>Run(()=>Edit(Selected()));issue.Click+=(_,_)=>Run(Issue);accept.Click+=(_,_)=>Run(()=>Decision(true));reject.Click+=(_,_)=>Run(()=>Decision(false));snapshot.Click+=(_,_)=>Run(()=>ShowSnapshot(Selected()));refresh.Click+=(_,_)=>Refresh();
  var compliance=new Button{Content="Conflict review",IsEnabled=service.Can("Compliance.View")};compliance.Click+=(_,_)=>Run(()=>{var d=Selected();if(d.State!="Draft")throw new ArgumentException("Select draft.");if(service.SupportsProposalIntake&&(string.IsNullOrWhiteSpace(d.Site)||!d.Fee.HasValue)){Edit(d,true);return;}ShowProposalTask(new ConflictReviewPanel(service,d.Id,d.Revision,ReturnToProposals,()=>Run(UpdateButtons)));});
  var reviewDoc=new Button{Content="Save review copy",IsEnabled=service.Can("Engagements.Export")};reviewDoc.Click+=(_,_)=>Run(()=>{var x=Selected();ReviewDocumentSave.Save(owner,"proposal-review.docx",()=>service.PrepareProposalReviewDocx(x.Id,x.Revision,x.SnapshotHash));});
  var history=new Button{Content="Review document history",IsEnabled=service.Can("Engagements.Export")};history.Click+=(_,_)=>Run(()=>{var x=Selected();new ReviewDocumentHistoryWindow(()=>service.ReadProposalReviewDocuments(x.Id),d=>service.RetrieveProposalReviewDocument(x.Id,d.Id,d.Sha256)){Owner=owner}.ShowDialog();});
  foreach(var b in new[]{create,edit,compliance,issue,accept,reject,refresh}){b.Margin=new Thickness(2);buttons.Children.Add(b);}
  var negotiate=new Button{Content="Revise proposal",IsEnabled=false};negotiate.Click+=(_,_)=>Run(BeginNegotiation);
  var revisions=new Button{Content="Issued revision history",IsEnabled=false};revisions.Click+=(_,_)=>Run(ShowNegotiationHistory);
  if(service.SupportsProposalIntake)buttons.Children.Add(negotiate);
  var proposalExtra=new WrapPanel();if(service.SupportsProposalIntake){proposalExtra.Children.Add(revisions);WorkWindowFields.Button(proposalExtra,"Register issued PDF",()=>Run(RegisterIssuedPdf));WorkWindowFields.Button(proposalExtra,"Registered proposal PDFs",()=>Run(ShowExternalProposalPdfs));}foreach(var b in new[]{reviewDoc,history,snapshot}){b.Margin=new Thickness(2);proposalExtra.Children.Add(b);}
  var proposalAdmin=new Button{Content="Open proposal folder",IsEnabled=false};proposalAdmin.Click+=(_,_)=>Run(()=>OpenAdministrativeFolder("Proposal",Selected().Id));
  if(service.IsProductionAcceptance&&service.Can("Administration.Manage")){proposalAdmin.Margin=new Thickness(2);buttons.Children.Add(proposalAdmin);}
  proposalTools.Children.Add(buttons);proposalTools.Children.Add(nextStep);proposalTools.Children.Add(new Expander{Header="Proposal copies and history",Content=proposalExtra,IsExpanded=false});
  void UpdateProposalTools(){negotiate.IsEnabled=service.SupportsProposalIntake&&proposals.SelectedItem is ProposalSummary {State:"Issued"}&&service.Can("Engagements.Edit");revisions.IsEnabled=service.SupportsProposalIntake&&proposals.SelectedItem is ProposalSummary&&service.Can("Engagements.View");compliance.IsEnabled=proposals.SelectedItem is ProposalSummary {State:"Draft"}&&service.Can("Compliance.View");reviewDoc.IsEnabled=history.IsEnabled=proposals.SelectedItem is ProposalSummary&&service.Can("Engagements.Export");proposalAdmin.IsEnabled=proposals.SelectedItem is ProposalSummary&&service.Can("Administration.Manage");}
  proposals.SelectionChanged+=(_,_)=>Run(UpdateProposalTools);UpdateProposalTools();
  DockPanel.SetDock(proposalTools,Dock.Top);pp.Children.Add(proposalTools);proposalBody.Content=proposals;pp.Children.Add(proposalBody);
  if(service.Can("Engagements.View")&&service.Can("Clients.View"))tabs.Items.Add(new TabItem{Header="Proposals",Content=pp});
  var projectPanel=new DockPanel();var projectBody=new ContentControl();var openProject=new Button{Content="Open project",Margin=new Thickness(2),IsEnabled=false};
  projects.SelectionChanged+=(_,_)=>openProject.IsEnabled=projects.SelectedItem is PendingProject;
  openProject.Click+=(_,_)=>Run(()=>{if(projects.SelectedItem is PendingProject p){new ProjectHandoffWindow(service,p.Id){Owner=owner}.ShowDialog();Refresh();}});
  var actions=new WrapPanel();var projectAdmin=new Button{Content="Open administrative folder",IsEnabled=false};projectAdmin.Click+=(_,_)=>Run(()=>{if(projects.SelectedItem is not PendingProject p)throw new ArgumentException("Select a project.");OpenAdministrativeFolder("Project",p.Id);});if(service.IsProductionAcceptance&&service.Can("Administration.Manage"))actions.Children.Add(projectAdmin);actions.Children.Add(new TextBlock{Text="Project status:",VerticalAlignment=VerticalAlignment.Center});actions.Children.Add(projectState);actions.Children.Add(openProject);
  var plan=new Button{Content="Tasks & schedule",Margin=new Thickness(2)};plan.IsEnabled=service.Can("Projects.Plan")&&service.Can("Employees.View");
  plan.Click+=(_,_)=>Run(()=>{if(projects.SelectedItem is not PendingProject p)throw new ArgumentException("Select a project.");var page=new DockPanel();var back=new Button{Content="Back to projects",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,0,0,8)};back.Click+=(_,_)=>Run(()=>{projectBody.Content=projects;actions.Visibility=Visibility.Visible;Refresh();});DockPanel.SetDock(back,Dock.Top);page.Children.Add(back);page.Children.Add(new ProjectPlanningPage(service,p.Id,owner));projectBody.Content=page;actions.Visibility=Visibility.Collapsed;});
  actions.Children.Add(plan);
  var timeAccess=new Button{Content="Project time & expense access",Margin=new Thickness(2),IsEnabled=false};
  var supportsAccess=service.SupportsDirectWork;
  if(supportsAccess&&service.Can("Projects.Plan")&&service.Can("Employees.View"))actions.Children.Add(timeAccess);
  timeAccess.Click+=(_,_)=>Run(()=>{if(projects.SelectedItem is not PendingProject p)throw new ArgumentException("Select a project.");ProjectPlanningPage.OpenTimeAccess(service,p.Id,owner);});
  var documents=new Button{Content="Document register (optional)",Margin=new Thickness(2),IsEnabled=false};
  documents.Click+=(_,_)=>Run(()=>{if(projects.SelectedItem is not PendingProject p)throw new ArgumentException("Select a project.");new ProjectDocumentsWindow(service,p.Id){Owner=owner}.ShowDialog();});
  var folderTemplate=new Button{Content="Preview folder template",Margin=new Thickness(2)};folderTemplate.Click+=(_,_)=>Run(()=>new ProjectFolderTemplateWindow(){Owner=owner}.ShowDialog());if(!service.IsProductionAcceptance)actions.Children.Add(folderTemplate);
  var folderPath=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(2,4,2,4)};
  var openFolder=new Button{Content="Open project folder",Margin=new Thickness(2),IsEnabled=false};
  var createFolder=new Button{Content="Folder settings",Margin=new Thickness(2),IsEnabled=false,Visibility=Visibility.Collapsed};
  if(service.IsProductionAcceptance)
  {
   actions.Children.Add(openFolder);
   if(service.Can("Projects.Setup"))actions.Children.Add(createFolder);
   openFolder.Click+=(_,_)=>Run(()=>{if(projects.SelectedItem is not PendingProject p)throw new ArgumentException("Select a project.");var path=service.ReadConfiguredProjectFolder(p.Id);if(path==null&&p.State=="Pending"&&service.SupportsPendingEngineeringFolders){service.ProvisionConfiguredFoldersAfterAcceptance(p.Id,automatic:false);path=service.ReadConfiguredProjectFolder(p.Id);UpdateFolder();}if(path==null)throw new ArgumentException("Project folders have not been created.");System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo{FileName=path,UseShellExecute=true});});
   createFolder.Click+=(_,_)=>Run(()=>{if(projects.SelectedItem is not PendingProject p)throw new ArgumentException("Select a project.");new ProjectFolderTemplateWindow(service,p.Id,p.ReportLabel){Owner=owner}.ShowDialog();UpdateFolder();});
  }
  void UpdateFolder()
  {
   openFolder.IsEnabled=createFolder.IsEnabled=false;openFolder.Content="Open project folder";createFolder.Visibility=Visibility.Collapsed;folderPath.Text="";
   if(!service.IsProductionAcceptance||projects.SelectedItem is not PendingProject p)return;
   try{
    var path=service.ReadConfiguredProjectFolder(p.Id);folderPath.Text=path==null?(p.State=="Pending"?(service.SupportsPendingEngineeringFolders?"Engineering folders not ready. Select Prepare project folders to create them.":"Engineering folder will be created after project start is authorized."):"Project folder not created."): "Project folder: "+path;
    var preparePending=path==null&&p.State=="Pending"&&service.SupportsPendingEngineeringFolders&&service.Can("Projects.Setup");openFolder.IsEnabled=path!=null||preparePending;openFolder.Content=preparePending?"Prepare project folders":"Open project folder";
    createFolder.IsEnabled=service.Can("Projects.Setup")&&p.State=="Active"&&p.ConflictStatus=="Clear";
    createFolder.Content=path==null?"Complete folder setup":"Folder settings";createFolder.Visibility=createFolder.IsEnabled?Visibility.Visible:Visibility.Collapsed;
   }catch(UnauthorizedAccessException){folderPath.Text="Project folder access denied.";}catch(ArgumentException ex){folderPath.Text="Project folder unavailable: "+ex.Message;}catch(Exception){folderPath.Text="Project folder unavailable; review storage configuration.";}
  }
  var quality=new Button{Content="QA/QC and scope",Margin=new Thickness(2),IsEnabled=service.Can("QA.View")};
  quality.Click+=(_,_)=>Run(()=>{if(projects.SelectedItem is not PendingProject p)throw new ArgumentException("Select a project.");new ProjectQualityWindow(service,p.Id){Owner=owner}.ShowDialog();});actions.Children.Add(quality);
  void UpdateProjectActions(){var selected=projects.SelectedItem is PendingProject;openProject.IsEnabled=selected;projectAdmin.IsEnabled=selected&&service.Can("Administration.Manage");plan.IsEnabled=selected&&service.Can("Projects.Plan")&&service.Can("Employees.View");timeAccess.IsEnabled=supportsAccess&&plan.IsEnabled;documents.IsEnabled=selected&&service.Can("Documents.View");quality.IsEnabled=selected&&service.Can("QA.View");}
  projects.SelectionChanged+=(_,_)=>Run(()=>{UpdateProjectActions();UpdateFolder();});UpdateProjectActions();UpdateFolder();
  var projectTools=new StackPanel();projectTools.Children.Add(actions);if(service.IsProductionAcceptance)projectTools.Children.Add(folderPath);
  if(service.Can("Documents.View")&&service.Can("Projects.View")&&service.Can("Clients.View")){var optional=new StackPanel();optional.Children.Add(new TextBlock{Text="Use only if a project needs formal file and revision tracking. Ordinary project files stay in your project folders.",TextWrapping=TextWrapping.Wrap});optional.Children.Add(documents);if(service.IsDocumentAcceptance&&service.Can("Administration.Manage")){var sendOuts=new WrapPanel();WorkWindowFields.Button(sendOuts,"Send Outs history (test)",()=>Run(()=>{if(projects.SelectedItem is not PendingProject p)throw new ArgumentException("Select a project.");new TransmittalAcceptanceWindow(service,p.Id){Owner=owner}.ShowDialog();}));optional.Children.Add(sendOuts);}projectTools.Children.Add(new Expander{Header="Optional document management",Content=optional,IsExpanded=false});}
  if(service.IsDocumentAcceptance&&service.Can("Administration.Manage")&&service.Can("Documents.View")){
   WorkWindowFields.Button(actions,"Create folders (test)",()=>Run(()=>{if(projects.SelectedItem is not PendingProject p)throw new ArgumentException("Select a project.");new ProjectFolderTemplateWindow(service,p.Id,p.ReportLabel){Owner=owner}.ShowDialog();}));
   var advanced=new WrapPanel();WorkWindowFields.Button(advanced,"Advanced folder settings (test)",()=>Run(()=>{if(projects.SelectedItem is not PendingProject p)throw new ArgumentException("Select a project.");new DocumentFolderAcceptanceWindow(service,p.Id){Owner=owner}.ShowDialog();}));projectTools.Children.Add(new Expander{Header="Advanced folder settings",Content=advanced,IsExpanded=false});
  }
  DockPanel.SetDock(projectTools,Dock.Top);projectPanel.Children.Add(projectTools);projectBody.Content=projects;projectPanel.Children.Add(projectBody);if(service.Can("Projects.View")&&service.Can("Clients.View")){projectTab=new TabItem{Header="Projects",Content=projectPanel};tabs.Items.Insert(0,projectTab);tabs.SelectedItem=projectTab;}
  root.Children.Add(tabs);Content=root;search.TextChanged+=(_,_)=>{projectBody.Content=projects;actions.Visibility=Visibility.Visible;Refresh(false);};projectState.SelectionChanged+=(_,_)=>{projectBody.Content=projects;actions.Visibility=Visibility.Visible;Refresh(false);};proposals.SelectionChanged+=(_,_)=>Run(UpdateButtons);Refresh(false);
 }
 void ShowProposalTask(UIElement content){proposalTools.Visibility=Visibility.Collapsed;proposalBody.Content=content;}
 void ReturnToProposals(){proposalBody.Content=proposals;proposalTools.Visibility=Visibility.Visible;Refresh();}
 ProposalSummary Selected()=>proposals.SelectedItem as ProposalSummary??throw new ArgumentException("Select a proposal.");
 void OpenAdministrativeFolder(string kind,long id)
 {
  var path=service.ReadAdministrativeFolder(kind,id);
  if(path==null)
  {
   if(MessageBox.Show(owner,"Create the administrative folder for this record? No existing documents will be copied.","Administrative folder",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
   path=service.ProvisionAdministrativeFolder(kind,id)??throw new ArgumentException("Administrative folder unavailable.");
  }
  System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo{FileName=path,UseShellExecute=true});
 }
 string AutomaticAdministrativeFolder(string kind,long id)
 {
  if(!service.IsProductionAcceptance||!service.Can("Administration.Manage"))return "";
  try{var settings=service.ReadConfiguredFolderPreferences();if(!settings.AutomaticAdministrativeFolders)return "";if(settings.AdministrativeRoot==null)return " Record saved; configure the administrative storage location in Company & backups.";return service.ProvisionAdministrativeFolder(kind,id,true)==null?" Record saved; administrative folder setup unavailable.":" Administrative folder ready.";}
  catch(ArgumentException ex){return " Record saved; administrative folder setup needs attention: "+ex.Message;}catch(UnauthorizedAccessException){return " Record saved; administrative folder access denied.";}catch(Exception){return " Record saved; administrative folder setup needs attention. Use Open administrative folder to retry.";}
 }
 void Run(Action action){try{action();}catch(UnauthorizedAccessException){status.Text="Access denied.";}catch(ArgumentException e){status.Text=e.Message;}catch(Exception){status.Text="Operation failed. Refresh before retrying.";}}
 void Refresh(bool preserveSelection=true)
 {
  var proposalId=preserveSelection?(proposals.SelectedItem as ProposalSummary)?.Id:null;
  var projectId=preserveSelection?(projects.SelectedItem as PendingProject)?.Id:null;
  proposals.ItemsSource=null;projects.ItemsSource=null;status.Text="";
  var messages=new List<string>();
  try{if(service.Can("Engagements.View")&&service.Can("Clients.View")){var rows=service.SearchProposals(search.Text);proposals.ItemsSource=rows;proposals.SelectedItem=rows.FirstOrDefault(x=>x.Id==proposalId);messages.Add($"{rows.Count} proposals");} }catch(ArgumentException e){messages.Add("Proposals: "+e.Message);}catch(UnauthorizedAccessException){messages.Add("Proposal access denied.");}catch(Exception){messages.Add("Proposals unavailable.");}
  try{if(service.Can("Projects.View")&&service.Can("Clients.View")){var rows=service.SearchPendingProjects(search.Text,projectState.SelectedValue as string??"All");projects.ItemsSource=rows;projects.SelectedItem=rows.FirstOrDefault(x=>x.Id==projectId);messages.Add($"{rows.Count} projects");} }catch(ArgumentException e){messages.Add("Projects: "+e.Message);}catch(UnauthorizedAccessException){messages.Add("Project access denied.");}catch(Exception){messages.Add("Projects unavailable.");}
  status.Text=string.Join(" • ",messages);Run(UpdateButtons);
 }
 void UpdateButtons()
 {
  var x=proposals.SelectedItem as ProposalSummary;
  edit.IsEnabled=x?.State=="Draft"&&service.Can("Engagements.Edit");issue.IsEnabled=false;
  accept.IsEnabled=x?.State=="Issued"&&service.Can("Engagements.Accept")&&service.Can("Projects.View")&&(!service.SupportsProposalIntake||(service.Can("Agreements.Record")&&service.Can("Agreements.View")));
  reject.IsEnabled=x?.State=="Issued"&&service.Can("Engagements.Accept");snapshot.IsEnabled=x!=null&&x.State!="Draft";
  nextStep.Text=x?.State switch
  {
   "Issued"=>accept.IsEnabled?"Next: record client acceptance to create a pending project, or record rejection.":"Await an authorized user to record the client's decision.",
   "Accepted"=>"Project created. Open the Projects tab and select the project to review its agreement and start requirements.",
   "Rejected"=>"Proposal rejected. No project was created.",
   "Draft"=>"Next: current conflict screening must be clear before recording issue.",
   _=>"Select a proposal or choose New proposal to begin."
  };
  if(x?.State=="Draft"&&service.Can("Compliance.View"))
  {
   if(service.SupportsProposalIntake&&(string.IsNullOrWhiteSpace(x.Site)||!x.Fee.HasValue)){nextStep.Text="Complete the project address and proposed fee before conflict screening or issue.";return;}
   var screening=service.ReadProposalConflictStatus(x.Id,x.Revision);
   issue.IsEnabled=screening=="Clear"&&service.Can("Engagements.Issue");
   nextStep.Text=screening=="Clear"?(issue.IsEnabled?"Conflict screening: Clear. Next: record issue of the separately prepared proposal.":"Conflict screening: Clear. Await an authorized user to record issue."):
    "Conflict screening: "+screening+". Select Conflict review to complete screening here; resolve any hold before recording issue.";
  }
 }
 void Edit(ProposalSummary? x,bool screeningRequired=false)
 {
  var panel=new StackPanel{Margin=new Thickness(16),MaxWidth=650,HorizontalAlignment=HorizontalAlignment.Left};
  panel.Children.Add(new TextBlock{Text=x==null?"New proposal":"Edit proposal",FontSize=22,FontWeight=FontWeights.SemiBold});
  var client=new ComboBox{ItemsSource=service.SearchClients("").Where(c=>c.Status=="Active").ToArray(),DisplayMemberPath="DisplayName",SelectedValuePath="Id",IsEnabled=x==null};if(x!=null)client.SelectedValue=x.ClientId;RequiredFields.Add(panel,"Client",client,true,()=>x!=null||client.SelectedItem is Client);
  TextBox Field(string label,string value,int max,bool multiline=false){var b=new TextBox{Text=value,MaxLength=max,AcceptsReturn=multiline,TextWrapping=multiline?TextWrapping.Wrap:TextWrapping.NoWrap,MinHeight=multiline?140:36,VerticalContentAlignment=multiline?VerticalAlignment.Top:VerticalAlignment.Center,VerticalScrollBarVisibility=multiline?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled};System.Windows.Automation.AutomationProperties.SetName(b,label);RequiredFields.Add(panel,label,b,label=="Project title"||label=="Project address"||label=="Proposed fee (USD)");return b;}
  bool optionalIntake=service.SupportsProposalIntake;
  var title=Field("Project title",x?.Title??"",200);var site=Field(optionalIntake&&!screeningRequired?"Project address (optional for draft)":"Project address",x?.Site??"",300);var fee=Field(optionalIntake&&!screeningRequired?"Proposed fee (USD, optional for draft)":"Proposed fee (USD)",x?.Fee?.ToString("0.00",CultureInfo.InvariantCulture)??"",30);
  panel.Children.Add(new TextBlock{Text="Prepare the detailed proposal and scope separately. This form records its basic project and fee information.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,6)});
  // Preserve historical scopes verbatim. Schema 47 requires a nonempty scope;
  // new tracking records use an honest fixed statement, not fabricated scope.
  const string externalScope="Detailed scope is not captured in this tracking record; refer to the separately prepared proposal and agreement.";
  long? savedId=x?.Id;
  var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};var save=new Button{Content="Save draft"};var bar=new WrapPanel();bar.Children.Add(save);WorkWindowFields.Button(bar,"Cancel",ReturnToProposals);panel.Children.Add(bar);panel.Children.Add(feedback);
  save.Click+=(_,_)=>{try{if(!RequiredFields.Check(feedback,(client,x!=null||client.SelectedItem is Client,"Select an active client."),(title,!string.IsNullOrWhiteSpace(title.Text),"Enter a project title."),(site,optionalIntake&&!screeningRequired||!string.IsNullOrWhiteSpace(site.Text),"Enter the project address."),(fee,optionalIntake&&!screeningRequired&&string.IsNullOrWhiteSpace(fee.Text)||decimal.TryParse(fee.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var validatedFee)&&validatedFee>=0,"Enter a valid proposed fee.")))return;var cid=x?.ClientId??(client.SelectedItem as Client)?.Id??throw new ArgumentException("Select an active client.");decimal? amount=null;if(!string.IsNullOrWhiteSpace(fee.Text)){if(!decimal.TryParse(fee.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var parsed))throw new ArgumentException("Enter fee as 1200.00.");amount=parsed;}if(optionalIntake){var input=new ProposalIntakeInput(cid,title.Text,site.Text,x?.Scope,amount);if(x==null)savedId=service.CreateProposalIntakeCandidate(input);else service.EditProposalIntakeCandidate(x.Id,x.Revision,input);}else{if(!amount.HasValue)throw new ArgumentException("Enter fee as 1200.00.");var input=new ProposalInput(cid,title.Text,site.Text,x?.Scope??externalScope,amount.Value);if(x==null)savedId=service.CreateProposal(input);else service.EditProposal(x.Id,x.Revision,input);}ReturnToProposals();proposals.SelectedItem=(proposals.ItemsSource as IEnumerable<ProposalSummary>)?.FirstOrDefault(row=>row.Id==savedId);if(x==null&&savedId.HasValue)status.Text+=AutomaticAdministrativeFolder("Proposal",savedId.Value);}catch(ArgumentException e){feedback.Text=e.Message;}catch(Exception){feedback.Text="Save failed; no success assumed.";}};
  ShowProposalTask(new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
  RequiredFields.Register(site,()=>optionalIntake&&!screeningRequired||!string.IsNullOrWhiteSpace(site.Text),"Enter project address.");RequiredFields.Register(fee,()=>optionalIntake&&!screeningRequired&&string.IsNullOrWhiteSpace(fee.Text)||decimal.TryParse(fee.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var amount)&&amount>=0,"Enter a valid proposed fee.");if(screeningRequired)RequiredFields.Check(feedback,(site,!string.IsNullOrWhiteSpace(site.Text),"Enter project address."),(fee,!string.IsNullOrWhiteSpace(fee.Text),"Enter proposed fee."));
 }
 void RegisterIssuedPdf()
 {
  var x=Selected();if(x.SnapshotHash==null||x.State=="Draft")throw new ArgumentException("Record issue before registering the issued PDF.");
  var picker=new Microsoft.Win32.OpenFileDialog{Filter="PDF documents (*.pdf)|*.pdf",CheckFileExists=true,Multiselect=false};if(picker.ShowDialog(owner)!=true)return;
  var path=LocalStoragePath.FilePath(picker.FileName,mustExist:true,rejectSidecars:true);using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
  if(stream.Length is <8 or >10485760)throw new ArgumentException("PDF must be no larger than 10 MiB.");
  if(MessageBox.Show(owner,$"Register an exact copy of {Path.GetFileName(path)} against issued revision {x.Revision}? Original files are not moved or changed.","Register issued proposal",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
  var bytes=new byte[(int)stream.Length];try{stream.ReadExactly(bytes);var doc=service.RegisterIssuedProposalPdf(x.Id,x.Revision,x.SnapshotHash,Path.GetFileName(path),bytes,true);status.Text="Issued PDF registered: "+doc.FileName;}finally{CryptographicOperations.ZeroMemory(bytes);}
 }
 void ShowExternalProposalPdfs()
 {
  var x=Selected();var rows=service.ReadExternalProposalDocuments(x.Id);
  var panel=new DockPanel{Margin=new Thickness(16)};var head=new StackPanel();head.Children.Add(new TextBlock{Text="Registered proposal PDFs — "+x.Number,FontSize=22,FontWeight=FontWeights.SemiBold});
  var grid=WorkWindowFields.Grid();WorkWindowFields.Columns(grid,("Revision","Revision"),("File","FileName"),("Registered UTC","RecordedUtc"),("SHA-256","Sha256"));grid.ItemsSource=rows;
  var bar=new WrapPanel();WorkWindowFields.Button(bar,"Save selected copy",()=>Run(()=>{if(grid.SelectedItem is not ExternalProposalDocument doc)throw new ArgumentException("Select a registered PDF.");var picker=new Microsoft.Win32.SaveFileDialog{FileName=doc.FileName,Filter="PDF documents (*.pdf)|*.pdf",DefaultExt=".pdf",AddExtension=true,OverwritePrompt=true};if(picker.ShowDialog(owner)!=true)return;_=LocalStoragePath.FilePath(picker.FileName,mustExist:false,mustBeNew:true,rejectSidecars:true);var bytes=service.RetrieveExternalProposalPdf(x.Id,doc.Id,doc.Sha256);try{VerifiedDocumentFile.Save(picker.FileName,".pdf",bytes,doc.Sha256);}finally{CryptographicOperations.ZeroMemory(bytes);}}));WorkWindowFields.Button(bar,"Return to proposals",ReturnToProposals);head.Children.Add(bar);DockPanel.SetDock(head,Dock.Top);panel.Children.Add(head);panel.Children.Add(grid);ShowProposalTask(panel);
 }
 void BeginNegotiation()
 {
  var x=Selected();if(x.State!="Issued"||x.SnapshotHash==null)throw new ArgumentException("Select the current issued proposal.");
  var note=WorkWindowFields.Note(owner,"Reason for proposal revision");if(note==null)return;
  if(MessageBox.Show(owner,"Retain the issued revision and reopen this proposal as a draft? The previous revision can no longer be accepted.","Revise proposal",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
  service.BeginProposalNegotiationCandidate(x.Id,x.Revision,x.SnapshotHash,note);Refresh();
  var draft=service.SearchProposals(x.Number).Single(row=>row.Id==x.Id);Edit(draft);
 }
 void ShowNegotiationHistory()
 {
  var x=Selected();var history=service.ReadProposalRevisionHistoryCandidate(x.Id);
  var panel=new StackPanel{Margin=new Thickness(16)};panel.Children.Add(new TextBlock{Text="Superseded issued revisions — "+x.Number,FontSize=20,FontWeight=FontWeights.SemiBold});
  foreach(var h in history){panel.Children.Add(new TextBlock{Text=$"Revision {h.Revision} | Issued {LocalTimestampConverter.Display(h.IssuedUtc)} | {h.Reason}",TextWrapping=TextWrapping.Wrap});panel.Children.Add(new TextBox{Text=h.Snapshot,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,MaxHeight=160,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});}
  if(history.Count==0)panel.Children.Add(new TextBlock{Text="No superseded issued revisions."});
  var close=new Button{Content="Return to proposals"};close.Click+=(_,_)=>ReturnToProposals();panel.Children.Add(close);
  ShowProposalTask(new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
 }
 void Issue(){var x=Selected();if(MessageBox.Show(owner,"Freeze this draft as issued? This only records the event; it does not send a proposal.","Record issue",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;service.RecordProposalIssued(x.Id,x.Revision);Refresh();}
 void ShowSnapshot(ProposalSummary x){var w=new Window{Owner=owner,Title="Frozen proposal data — not a signed agreement",Width=700,Height=420,Content=new TextBox{Text=service.ReadIssuedProposalSnapshot(x.Id),IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},WindowStartupLocation=WindowStartupLocation.CenterOwner};w.ShowDialog();}
 void Decision(bool accepted)
 {
  var x=Selected();var p=new StackPanel{Margin=new Thickness(16),MaxWidth=650,HorizontalAlignment=HorizontalAlignment.Left};
  p.Children.Add(new TextBlock{Text=accepted?"Record acceptance / create project":"Record rejection",FontSize=22,FontWeight=FontWeights.SemiBold});
  p.Children.Add(new TextBlock{Text="Record the source of the client's decision. Acceptance creates a pending project, not permission to start work.",TextWrapping=TextWrapping.Wrap});
  var requiresAgreement=accepted&&service.SupportsProposalIntake;
  var documentType=new ComboBox{ItemsSource=new[]{"Signed proposal","Executed professional services agreement"},SelectedIndex=0};
  var file=new TextBox{IsReadOnly=true};string? selectedFile=null;
  var reviewed=new CheckBox{Content="I reviewed signatures, parties and terms against the current issued revision."};
  if(requiresAgreement)
  {
   p.Children.Add(new TextBlock{Text="Attach one signed document (PDF). A signed proposal OR executed professional services agreement is sufficient.",TextWrapping=TextWrapping.Wrap});
   RequiredFields.Add(p,"Signed document type",documentType);RequiredFields.Add(p,"Signed PDF",file,true,()=>selectedFile!=null);
   var browse=new Button{Content="Select signed PDF",HorizontalAlignment=HorizontalAlignment.Left};
   browse.Click+=(_,_)=>{string? selected;if(selectAcceptancePdf!=null)selected=selectAcceptancePdf();else{var picker=new Microsoft.Win32.OpenFileDialog{Filter="PDF documents|*.pdf",CheckFileExists=true};selected=picker.ShowDialog(owner)==true?picker.FileName:null;}if(selected!=null){selectedFile=selected;file.Text=Path.GetFileName(selectedFile);reviewed.IsChecked=false;}};
   documentType.SelectionChanged+=(_,_)=>reviewed.IsChecked=false;
   p.Children.Add(browse);RequiredFields.Add(p,"Review confirmation",reviewed);
  }
  var note=new TextBox{AcceptsReturn=true,MaxLength=requiresAgreement?900:1000,Height=100,TextWrapping=TextWrapping.Wrap};RequiredFields.Add(p,"Decision / review comments",note);
  var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap};var bar=new WrapPanel();var button=new Button{Content=accepted?"Confirm acceptance and create project":"Confirm rejection"};bar.Children.Add(button);WorkWindowFields.Button(bar,"Cancel",ReturnToProposals);p.Children.Add(bar);p.Children.Add(feedback);
  button.Click+=(_,_)=>{try
  {
   if(!RequiredFields.CheckRegistered(feedback,p))return;
   ProposalDecision result;
   if(requiresAgreement)
   {
    if(selectedFile==null||reviewed.IsChecked!=true||documentType.SelectedItem is not string type)throw new ArgumentException("Select the signed PDF and confirm your review.");
    var source=LocalStoragePath.FilePath(selectedFile,mustExist:true);
    using var stream=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read);
    if(stream.Length is <8 or >10485760)throw new ArgumentException("Select a PDF up to 10 MB.");
    var bytes=new byte[(int)stream.Length];
    try{stream.ReadExactly(bytes);if(stream.ReadByte()!=-1)throw new ArgumentException("File changed. Review again.");result=service.AcceptProposalWithAgreement(x.Id,x.SnapshotHash??"",type,Path.GetFileName(source),bytes,note.Text,true);}
    finally{CryptographicOperations.ZeroMemory(bytes);}
   }
   else result=service.RecordProposalDecision(x.Id,x.SnapshotHash??"",accepted,note.Text);
   if(result.Outcome is not ("Accepted" or "AlreadyAccepted" or "Rejected")){feedback.Text=result.Outcome;return;}
   var folderOutcome="";
   if(accepted&&result.ProjectId.HasValue&&service.SupportsPendingEngineeringFolders){try{folderOutcome=" "+service.ProvisionConfiguredFoldersAfterAcceptance(result.ProjectId.Value);}catch(ArgumentException ex){folderOutcome=" Project record saved; engineering folder setup needs attention: "+ex.Message;}catch(Exception){folderOutcome=" Project record saved; engineering folder setup needs attention. Select Prepare project folders.";}}
   ReturnToProposals();
   if(accepted&&result.ProjectId.HasValue&&projectTab!=null){search.Clear();projectState.SelectedIndex=0;Refresh();projects.SelectedItem=(projects.ItemsSource as IEnumerable<PendingProject>)?.FirstOrDefault(row=>row.Id==result.ProjectId.Value);tabs.SelectedItem=projectTab;status.Text=(requiresAgreement?"Project created with reviewed signed agreement. Start authorization is separate from folder preparation. Select Open project when ready to start work.":"Project created. Select Open project to review agreement and start requirements.")+AutomaticAdministrativeFolder("Project",result.ProjectId.Value)+folderOutcome;}
  }catch(ArgumentException ex){feedback.Text=ex.Message;}catch(Exception){feedback.Text="Decision failed; return to list and refresh before retrying.";}};
  ShowProposalTask(new ScrollViewer{Content=p,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
 }
}
