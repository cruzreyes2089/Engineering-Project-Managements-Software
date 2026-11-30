using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;
internal sealed class ProjectHandoffWindow:Window
{
 readonly LocalPractice service;readonly long project;
 readonly TextBlock summary=new(){TextWrapping=TextWrapping.Wrap};
 readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap},nextStep=new(){TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold},clientSummary=new(){TextWrapping=TextWrapping.Wrap};
 readonly StackPanel setupHome=new(),quickScreening=new();
 readonly Border quickBorder=new(){BorderBrush=System.Windows.Media.Brushes.SteelBlue,BorderThickness=new Thickness(2),Padding=new Thickness(12),Margin=new Thickness(0,8,0,8)};
 readonly Button billingTerms=new(){Content="Review billing terms",IsEnabled=false};
 readonly TextBlock billingStatus=new(){TextWrapping=TextWrapping.Wrap};
 readonly TextBlock folderReadiness=new(){TextWrapping=TextWrapping.Wrap};
 readonly Button prepareFolders=new(){Content="Complete folder setup",Visibility=Visibility.Collapsed};
 readonly ContentControl screeningBody=new();
 readonly CheckBox unchanged=new(){Content="I confirm the prior four No answers remain accurate and known participants introduce no new conflict."};
 readonly TextBlock priorReview=new(){TextWrapping=TextWrapping.Wrap};
 AcceptedScreeningConfirmation? initialScreening;
 readonly Expander agreementSection=new(){Header="Agreement",IsExpanded=true},checklistSection=new(){Header="Project setup checklist (additional details)",IsExpanded=false};
 readonly TextBox evidence=new(){MaxLength=1000,AcceptsReturn=true,Height=75,TextWrapping=TextWrapping.Wrap};
 readonly TextBox startNote=new(){MaxLength=1000,AcceptsReturn=true,Height=55,TextWrapping=TextWrapping.Wrap};
 readonly CheckBox reviewed=new(){Content="I reviewed the signatures, parties and terms against the accepted proposal."};
 readonly Button attach=new(){Content="Attach signed agreement"},authorize=new(){Content="Start project"},saveSetup=new(){Content="Save checklist",IsEnabled=false};
 readonly StackPanel checklist=new();
 ProjectHandoff? handoff;
 ProjectSetupReview? setupSnapshot;
 readonly List<(ProjectSetupItem Original,CheckBox Complete)> fields=new();
 readonly TextBox setupNote=new(){MaxLength=1000,AcceptsReturn=true,Height=55,TextWrapping=TextWrapping.Wrap};
 static string SetupLabel(string item)=>item switch{"ScopeReviewed"=>"Scope reviewed","ConflictReviewed"=>"Conflict review completed","ProjectContacts"=>"Project contacts reviewed","DeliveryPlan"=>"Delivery plan reviewed",_=>item};
 public ProjectHandoffWindow(LocalPractice service,long project)
 {
  this.service=service;this.project=project;Title="Project setup";Width=730;Height=720;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  var panel=setupHome;panel.Margin=new Thickness(18);
  panel.Children.Add(new TextBlock{Text="Project setup",FontSize=22,FontWeight=FontWeights.SemiBold});
  panel.Children.Add(new TextBlock{Text="Review the agreement and current conflict status before starting work. The software does not verify signatures or legal enforceability.",TextWrapping=TextWrapping.Wrap});
  panel.Children.Add(summary);panel.Children.Add(clientSummary);panel.Children.Add(nextStep);
  panel.Children.Add(status);
  if(service.IsProductionAcceptance){panel.Children.Add(folderReadiness);panel.Children.Add(prepareFolders);prepareFolders.Click+=(_,_)=>Run(()=>{if(handoff?.State=="Pending"&&service.SupportsPendingEngineeringFolders){status.Text=service.ProvisionConfiguredFoldersAfterAcceptance(project,automatic:false);RefreshFolders();}else{new ProjectFolderTemplateWindow(service,project,handoff?.ProjectNumber){Owner=this}.ShowDialog();RefreshFolders();}});}
  quickScreening.Children.Add(new TextBlock{Text="Conflict screening confirmation — required",FontSize=19,FontWeight=FontWeights.Bold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)});priorReview.Margin=new Thickness(0,0,0,8);quickScreening.Children.Add(priorReview);unchanged.Content=new TextBlock{Text=unchanged.Content.ToString(),TextWrapping=TextWrapping.Wrap,FontSize=16,FontWeight=FontWeights.SemiBold};unchanged.Margin=new Thickness(0,8,0,12);quickScreening.Children.Add(unchanged);
  var quickConfirm=new Button{Content="Confirm unchanged screening"};quickConfirm.Click+=(_,_)=>Run(()=>{var prior=initialScreening??throw new ArgumentException("Refresh project screening.");var result=service.ConfirmInitialProjectScreening(project,prior,unchanged.IsChecked==true);Refresh();status.Text=result=="Clear"?"Project screening confirmed.":"Screening recorded — hold. Review current participants and facts.";});quickScreening.Children.Add(quickConfirm);quickBorder.Child=quickScreening;panel.Children.Add(quickBorder);
  var conflict=new Button{Content="Detailed conflict review",IsEnabled=service.Can("Compliance.View")};
  conflict.Click+=(_,_)=>Run(()=>{screeningBody.Content=new ConflictReviewPanel(service,project,null,()=>{screeningBody.Content=new ScrollViewer{Content=null};screeningBody.Content=null;setupHome.Visibility=Visibility.Visible;startNote.Clear();Refresh();},()=>{});setupHome.Visibility=Visibility.Collapsed;});panel.Children.Add(conflict);
  var parties=new Button{Content="View client and project contacts",IsEnabled=service.Can("Contacts.View")};parties.Click+=(_,_)=>Run(()=>{new ProjectPartiesWindow(service,project){Owner=this}.ShowDialog();startNote.Clear();Refresh();});panel.Children.Add(parties);
  var agreement=new StackPanel{Margin=new Thickness(8)};RequiredFields.Add(agreement,"Agreement review note",evidence);RequiredFields.Add(agreement,"Agreement review confirmation",reviewed);agreement.Children.Add(attach);agreementSection.Content=agreement;panel.Children.Add(agreementSection);
  panel.Children.Add(new Expander{Header="Additional start note (optional)",Content=startNote,IsExpanded=false});panel.Children.Add(authorize);
  if(service.Can("Billing.Invoices.View")){panel.Children.Add(billingStatus);panel.Children.Add(billingTerms);billingTerms.Click+=(_,_)=>Run(()=>{if(InvoicePreparationPage.EditBillingPolicy(service,this,project))Refresh();});}
  var detail=new StackPanel{Margin=new Thickness(8)};detail.Children.Add(checklist);RequiredFields.Add(detail,"Review note for changed items",setupNote);detail.Children.Add(saveSetup);saveSetup.Click+=(_,_)=>Run(SaveChecklist);checklistSection.Content=detail;panel.Children.Add(checklistSection);
  var refresh=new Button{Content="Refresh"};refresh.Click+=(_,_)=>{if(!HasUnsavedChecklist()||MessageBox.Show(this,"Discard unsaved checklist edits and reload?","Reload checklist",MessageBoxButton.YesNo)==MessageBoxResult.Yes)Refresh(true);};panel.Children.Add(refresh);var root=new Grid();root.Children.Add(new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});root.Children.Add(screeningBody);Content=root;
  attach.Click+=(_,_)=>Run(Attach);authorize.Click+=(_,_)=>Run(Authorize);Refresh();
 }
 void Run(Action action){try{action();}catch(UnauthorizedAccessException){status.Text="Access denied.";}catch(ArgumentException e){status.Text=e.Message;}catch(Exception){status.Text="Operation failed; refresh before retrying.";}}
 void RefreshFolders()
 {
  folderReadiness.Text="";prepareFolders.Visibility=Visibility.Collapsed;if(!service.IsProductionAcceptance)return;
  try{var path=service.ReadConfiguredProjectFolder(project);if(path!=null){folderReadiness.Text="Engineering folders ready: "+path;return;}var settings=service.ReadProjectFolderPreferences(project);folderReadiness.Text=settings.Automatic?"Engineering folders are not yet prepared. Review the configured storage location.":"Automatic engineering folder creation is disabled.";
   if(service.Can("Projects.Setup")&&(handoff?.State=="Active"||handoff?.State=="Pending"&&service.SupportsPendingEngineeringFolders))prepareFolders.Visibility=Visibility.Visible;
  }catch(ArgumentException ex){folderReadiness.Text="Engineering folder needs attention: "+ex.Message;}catch(UnauthorizedAccessException){folderReadiness.Text="Engineering folder access restricted.";}catch(Exception){folderReadiness.Text="Engineering folder readiness unavailable. Review storage settings.";}
 }
 bool HasUnsavedChecklist()=>fields.Any(x=>(x.Complete.IsChecked==true)!=x.Original.Complete)||!string.IsNullOrWhiteSpace(setupNote.Text);
 void ClearChecklist(){setupSnapshot=null;fields.Clear();checklist.Children.Clear();setupNote.Clear();saveSetup.IsEnabled=setupNote.IsEnabled=false;}
 bool Refresh(bool discardSetup=false)
 {
  var previous=handoff;var dirty=!discardSetup&&HasUnsavedChecklist();var messages=new List<string>();bool success=true;
  handoff=null;initialScreening=null;unchanged.IsChecked=false;quickBorder.Visibility=Visibility.Collapsed;priorReview.Text="";nextStep.Text="Project requirements unavailable.";clientSummary.Text="";summary.Text="Agreement information restricted or unavailable.";attach.IsEnabled=authorize.IsEnabled=false;reviewed.IsChecked=false;
  try{if(service.Can("Agreements.View")){handoff=service.ReadProjectHandoff(project);var a=handoff.CurrentAgreement;
   summary.Text=$"{handoff.ProjectNumber} — {handoff.State}\n"+(a==null?"No reviewed signed PDF registered.":$"Signed agreement: {a.FileName}");
   var conflictState=service.ReadProjectConflictStatus(project);summary.Text+="\nConflict review: "+conflictState;attach.IsEnabled=handoff.State=="Pending"&&service.Can("Agreements.Record");authorize.IsEnabled=handoff.State=="Pending"&&a!=null&&conflictState=="Clear"&&service.Can("Projects.Authorize");agreementSection.IsExpanded=a==null;attach.Content=a==null?"Attach signed agreement":"Replace recorded agreement";nextStep.Text=handoff.State!="Pending"?"Project is "+handoff.State+".":conflictState!="Clear"?"Next: confirm project screening. Prior clear proposal screening is prefilled when available.":a==null?"Next: attach reviewed signed agreement.":authorize.IsEnabled?"Ready to start: select Start project.":"Await an authorized manager to start the project.";}}
  catch(Exception){handoff=null;attach.IsEnabled=authorize.IsEnabled=false;summary.Text="Agreement information unavailable.";messages.Add("Agreement refresh failed.");success=false;}
  if(handoff==null||previous?.CurrentAgreement?.Id!=handoff.CurrentAgreement?.Id||previous?.State!=handoff.State){evidence.Clear();startNote.Clear();}
  try{if(service.Can("Contacts.View")){var id=service.ReadEngagedClientId(project);var client=service.SearchClients("").SingleOrDefault(x=>x.Id==id);clientSummary.Text="Client: "+(client?.DisplayName??"Unavailable")+" | Contacts: "+string.Join(", ",service.Contacts(id).Select(x=>x.Name));}}catch(Exception){clientSummary.Text="Client contacts unavailable.";}
  try{if(handoff?.State=="Pending"&&service.Can("Compliance.View")&&service.Can("Compliance.Record")){
    initialScreening=service.ReadInitialScreeningConfirmation(project);
    if(initialScreening!=null){priorReview.Text="Prior screening: "+initialScreening.Jurisdiction+" — all four answers No. Evidence: "+initialScreening.Evidence;quickBorder.Visibility=Visibility.Visible;nextStep.Text="Next: confirm the previous screening if facts and participants are unchanged, or open detailed review.";}
   }}catch(Exception){initialScreening=null;quickBorder.Visibility=Visibility.Collapsed;}
  RefreshFolders();
  billingTerms.IsEnabled=false;billingStatus.Text="";
  if(service.Can("Billing.Invoices.View"))try{var policy=service.ReadBillingPolicy(project);billingStatus.Text=policy!=null?"Billing terms: "+policy.Mode+" — recorded.":handoff?.State=="Active"?"Next: review billing terms against the signed agreement.":"Billing terms can be recorded after project start is authorized.";billingTerms.IsEnabled=policy==null&&handoff?.State=="Active"&&service.Can("Billing.Invoices.Edit");}catch(Exception){billingStatus.Text="Billing terms unavailable.";}
  evidence.IsEnabled=reviewed.IsEnabled=attach.IsEnabled;startNote.IsEnabled=authorize.IsEnabled;
  try{var setup=service.ReadProjectSetup(project);var editable=service.Can("Projects.Setup");
   if(dirty&&editable&&setupSnapshot!=null){
    var current=setupSnapshot.Items.SequenceEqual(setup.Items);
    foreach(var field in fields)field.Complete.IsEnabled=current;
    saveSetup.IsEnabled=setupNote.IsEnabled=current;
    if(!current){messages.Add("Checklist changed elsewhere. Unsaved edits retained for reference; use Refresh to discard and reload.");success=false;}
   }else{
    ClearChecklist();setupSnapshot=setup;checklist.Children.Add(new TextBlock{Text="Setup: "+setup.State});
    foreach(var item in setup.Items){var row=new StackPanel{Margin=new Thickness(0,4,0,4)};var check=new CheckBox{Content=SetupLabel(item.Item),IsChecked=item.Complete,IsEnabled=editable};row.Children.Add(check);if(!string.IsNullOrWhiteSpace(item.Note))row.Children.Add(new Expander{Header="Previous review note",Content=new TextBlock{Text=item.Note,TextWrapping=TextWrapping.Wrap},IsExpanded=false});checklist.Children.Add(row);fields.Add((item,check));}
    saveSetup.IsEnabled=setupNote.IsEnabled=editable;
   }
  }catch(UnauthorizedAccessException){ClearChecklist();messages.Add("Checklist access denied.");success=false;}
  catch(Exception){foreach(var field in fields)field.Complete.IsEnabled=false;saveSetup.IsEnabled=setupNote.IsEnabled=false;messages.Add("Checklist unavailable. Refresh before saving.");success=false;}
  status.Text=string.Join(" ",messages);return success;
 }
 void SaveChecklist()
 {
  var snapshot=setupSnapshot??throw new ArgumentException("Refresh the checklist.");
  var desired=fields.Select(x=>(x.Complete.IsChecked==true)==x.Original.Complete?x.Original:new ProjectSetupItem(x.Original.Item,x.Complete.IsChecked==true,setupNote.Text)).ToArray();
  if(desired.SequenceEqual(snapshot.Items)){status.Text="No checklist changes.";return;}
  if(!RequiredFields.Check(status,(setupNote,!string.IsNullOrWhiteSpace(setupNote.Text),"Enter one review note for the changed items.")))return;
  service.SaveProjectSetupChecklist(project,snapshot.Items,desired);if(Refresh(true))status.Text="Checklist saved.";else status.Text="Checklist saved. "+status.Text;
 }
 void Attach()
 {
  var h=handoff??throw new ArgumentException("Refresh project.");
  if(!RequiredFields.Check(status,(reviewed,reviewed.IsChecked==true,"Confirm that the signed document was reviewed."),(evidence,!string.IsNullOrWhiteSpace(evidence.Text),"Enter agreement review note.")))return;
  var picker=new OpenFileDialog{Filter="PDF document (*.pdf)|*.pdf",CheckFileExists=true,Multiselect=false};
  if(picker.ShowDialog(this)!=true)return;
  // Copy only bounded bytes; do not execute or render the selected file.
  var source=LocalStoragePath.FilePath(picker.FileName,mustExist:true);using var stream=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read);
  if(stream.Length is <8 or >10485760)throw new ArgumentException("PDF must be 10 MiB or smaller.");
  var bytes=new byte[(int)stream.Length];try{stream.ReadExactly(bytes);if(stream.ReadByte()!=-1)throw new ArgumentException("File changed while reading.");service.RecordReviewedAgreement(project,h.IssuedHash,h.CurrentAgreement?.Id,Path.GetFileName(source),bytes,evidence.Text,true);}finally{CryptographicOperations.ZeroMemory(bytes);}evidence.Clear();startNote.Clear();if(Refresh())status.Text="Agreement recorded: "+Path.GetFileName(source)+". Follow the next step above.";else status.Text="Agreement recorded. "+status.Text;
 }
 void Authorize()
 {
  var h=handoff??throw new ArgumentException("Refresh project.");var a=h.CurrentAgreement??throw new ArgumentException("Register reviewed agreement.");
  if(MessageBox.Show(this,"Explicitly authorize engineering work for this project based on the registered agreement? This is a separate decision from recording execution.","Authorize project start",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
  var note=string.IsNullOrWhiteSpace(startNote.Text)?"Manager explicitly authorized project start using the recorded reviewed agreement and current conflict screening.":startNote.Text;var outcome=service.AuthorizeProjectStart(project,h.IssuedHash,a.Id,a.PdfHash,true,note);if(outcome is "Active" or "AlreadyActive")startNote.Clear();var refreshed=Refresh();status.Text=outcome+(refreshed?"":" — "+status.Text);
  if(outcome=="Active"&&service.IsProductionAcceptance){try{status.Text+=" — "+service.ProvisionConfiguredFoldersAfterStart(project);}catch(ArgumentException ex){status.Text+=" — Project started. Folder setup needs attention: "+ex.Message;}catch(Exception){status.Text+=" — Project started. Folder setup needs attention; review the storage location.";}RefreshFolders();}
 }
}
