using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;

// Shared inline view. The optional standalone host remains for existing callers.
internal sealed class ConflictReviewWindow:Window
{
 public ConflictReviewWindow(LocalPractice service,long project,int? proposalRevision=null)
 {
  Title=proposalRevision.HasValue?"Proposal conflict screening":"Project conflict screening";Width=880;Height=730;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  Content=new ConflictReviewPanel(service,project,proposalRevision,()=>Close(),()=>{});
 }
}
internal sealed class ConflictReviewPanel:UserControl
{
 readonly LocalPractice service;readonly long project;readonly int? proposalRevision;readonly Action done,changed;
 readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold},feedback=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,6)},policyStatus=new(){TextWrapping=TextWrapping.Wrap},policyFeedback=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,4)};
 readonly DataGrid grid=WorkWindowFields.Grid();
 readonly TextBox jurisdiction=new(){MaxLength=300},evidence=new(){MaxLength=4000,AcceptsReturn=true,Height=70,TextWrapping=TextWrapping.Wrap},policyEvidence=new(){MaxLength=4000,AcceptsReturn=true,Height=60,TextWrapping=TextWrapping.Wrap};
 readonly ComboBox[] answers=Enumerable.Range(0,4).Select(_=>new ComboBox{ItemsSource=new[]{"Unknown","Yes","No"},SelectedIndex=0}).ToArray();
 readonly ComboBox policyDecision=new(){ItemsSource=new[]{"Unverified","Restricted","EligibleForScreening"},SelectedIndex=0};
 readonly CheckBox confirm=new(){Content="I reviewed the current project facts and supporting evidence."},policyConfirm=new(){Content="I reviewed the applicable firm and employer restrictions for this jurisdiction."};
 readonly Expander policyEditor=new(){Header="Jurisdiction policy (authorized manager)",IsExpanded=false};
 readonly Button continueButton=new(){Content="Done",ToolTip="Save the screening and return to the proposal or project",IsEnabled=false};
 long? expected,partyRevision;
 JurisdictionPolicyEvent? currentPolicy;
 string? reviewedPolicyLabel;
 bool policyLoaded;
 readonly bool standard;
 readonly ComboBox standardDecision=new(){ItemsSource=new[]{"Undetermined","No known conflict","Potential conflict — hold"},SelectedIndex=0};
 public ConflictReviewPanel(LocalPractice service,long project,int? proposalRevision,Action done,Action changed)
 {
  this.service=service;this.project=project;this.proposalRevision=proposalRevision;this.done=done;this.changed=changed;standard=service.ReadFirmComplianceMode()=="Standard";
  var p=new StackPanel{Margin=new Thickness(16)};
  p.Children.Add(new TextBlock{Text=proposalRevision.HasValue?"Conflict screening — proposal":"Conflict screening — project",FontSize=21,FontWeight=FontWeights.SemiBold});
  p.Children.Add(status);
  var jurisdictionLabel=RequiredFields.Add(p,"1. Enter the permitting jurisdiction",jurisdiction);jurisdictionLabel.FontWeight=FontWeights.SemiBold;jurisdictionLabel.Margin=new Thickness(0,8,0,3);p.Children.Add(policyStatus);
  var advanced=new StackPanel{Margin=new Thickness(8)};
  advanced.Children.Add(new TextBlock{Text="Only record a new policy if you have independently reviewed the jurisdiction. Changing policy invalidates earlier reviews. Eligible for screening is not legal clearance.",TextWrapping=TextWrapping.Wrap});
  RequiredFields.Add(advanced,"Policy classification",policyDecision);RequiredFields.Add(advanced,"Policy evidence",policyEvidence);RequiredFields.Add(advanced,"Review confirmation",policyConfirm);
  var policyBar=new WrapPanel();WorkWindowFields.Button(policyBar,"Save jurisdiction policy",()=>RunPolicy(SavePolicy));advanced.Children.Add(policyBar);advanced.Children.Add(policyFeedback);policyEditor.Content=advanced;
  policyEditor.Visibility=service.Can("Administration.Manage")&&service.Can("Compliance.Policy")?Visibility.Visible:Visibility.Collapsed;
  if(standard)policyEditor.Header="Advanced: jurisdiction restrictions (optional policy management)";else p.Children.Add(policyEditor);
  p.Children.Add(new TextBlock{Text="2. Review project facts",FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,8,0,3)});
  p.Children.Add(new TextBlock{Text=standard?"Select No known conflict only after checking applicable restrictions, public-employer involvement or resources, and other potential conflicts. Any uncertainty or concern must be held.":"If any answer is Yes or Unknown, record the review and resolve the hold. Do not enter confidential public-employer information.",TextWrapping=TextWrapping.Wrap});
  var labels=new[]{"Restricted public-employer jurisdiction?","Public duty, review, decision or employer involvement?","Use of public resources, time or nonpublic information?","Other unresolved actual or potential conflict?"};
  var quick=new Button{Content="All four answers are No — I have checked each question",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,4,0,4)};
  quick.Click+=(_,_)=>{foreach(var a in answers)a.SelectedItem="No";confirm.IsChecked=false;};
  if(standard){
   RequiredFields.Add(p,"Screening outcome",standardDecision);standardDecision.SelectionChanged+=(_,_)=>{
    var decision=standardDecision.SelectedIndex;
    foreach(var a in answers)a.SelectedItem=decision==1?"No":"Unknown";
    if(decision==2)answers[3].SelectedItem="Yes";
    confirm.IsChecked=false;continueButton.IsEnabled=service.Can("Compliance.Record");
   };
   confirm.Content="I reviewed the current facts, applicable restrictions and known participants.";
  }else{
   p.Children.Add(quick);
   for(int i=0;i<answers.Length;i++){RequiredFields.Add(p,labels[i],answers[i]).TextWrapping=TextWrapping.Wrap;answers[i].SelectionChanged+=(_,_)=>confirm.IsChecked=false;}
  }
  var evidenceLabel=RequiredFields.Add(p,standard?"Notes (optional if no known conflict; required for a hold)":"Review evidence / reason",evidence,!standard||standardDecision.SelectedIndex!=1,()=>standard&&standardDecision.SelectedIndex==1||!string.IsNullOrWhiteSpace(evidence.Text));void UpdateEvidence(){evidenceLabel.Inlines.Clear();evidenceLabel.Inlines.Add(new System.Windows.Documents.Run(standard?"Notes (optional if no known conflict; required for a hold)":"Review evidence / reason"));if(!standard||standardDecision.SelectedIndex!=1)evidenceLabel.Inlines.Add(new System.Windows.Documents.Run(" *"){Foreground=System.Windows.Media.Brushes.Firebrick});RequiredFields.Recheck(evidence);}standardDecision.SelectionChanged+=(_,_)=>UpdateEvidence();UpdateEvidence();RequiredFields.Add(p,"Review confirmation",confirm);
  var bar=new WrapPanel();var canRecord=service.Can("Compliance.Record");if(canRecord)WorkWindowFields.Button(bar,"Save for later",()=>Run(()=>{service.SaveConflictScreeningDraft(project,proposalRevision,expected,partyRevision,Input());done();}));continueButton.Click+=(_,_)=>Run(()=>{Save();done();});bar.Children.Add(continueButton);WorkWindowFields.Button(bar,"Cancel",()=>done());p.Children.Add(bar);p.Children.Add(feedback);
  if(standard)p.Children.Add(policyEditor);
  grid.Height=180;WorkWindowFields.Columns(grid,("Review","Id"),("Jurisdiction","Jurisdiction"),("Restricted","RestrictedJurisdiction"),("Duty overlap","PublicDutyOverlap"),("Resources","PublicResources"),("Other","OtherConflict"),("Historical screening only","Disposition"),("Policy event","JurisdictionPolicyEventId"),("Reviewer ID","ReviewerId"),("Party revision","PartyEvidenceRevision"),("Evidence","Evidence"),("UTC","ReviewedUtc"));
  p.Children.Add(new Expander{Header="Review history (optional)",Content=grid,IsExpanded=false});
  Content=new ScrollViewer{Content=p,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
  jurisdiction.TextChanged+=(_,_)=>{policyConfirm.IsChecked=false;confirm.IsChecked=false;policyLoaded=false;currentPolicy=null;reviewedPolicyLabel=null;policyDecision.SelectedIndex=0;policyEvidence.Clear();policyStatus.Text=standard?"Enter the jurisdiction; no separate registration is required unless applicable restrictions exist.":"Check jurisdiction policy before saving screening.";policyFeedback.Text="";continueButton.IsEnabled=service.Can("Compliance.Record");};
  jurisdiction.LostFocus+=(_,_)=>Run(LoadPolicy);
  Run(()=>{Refresh();if(grid.ItemsSource is IEnumerable<ConflictReview> history&&history.FirstOrDefault() is ConflictReview latest)jurisdiction.Text=latest.Jurisdiction;
   else if(!proposalRevision.HasValue&&service.ReadAcceptedProposalScreening(project) is ConflictReviewInput prior){
    jurisdiction.Text=prior.Jurisdiction;var values=new[]{prior.RestrictedJurisdiction,prior.PublicDutyOverlap,prior.PublicResources,prior.OtherConflict};for(int i=0;i<answers.Length;i++)answers[i].SelectedItem=values[i];if(standard)standardDecision.SelectedIndex=values.All(v=>v=="No")?1:values.Any(v=>v=="Yes")?2:0;
    feedback.Text="Previous proposal screening prefilled. Confirm current project facts and participants; add a brief note, then Save screening.";
   }if(canRecord&&service.ReadConflictScreeningDraft(project,proposalRevision) is ConflictReviewInput draft){jurisdiction.Text=draft.Jurisdiction;var values=new[]{draft.RestrictedJurisdiction,draft.PublicDutyOverlap,draft.PublicResources,draft.OtherConflict};if(standard)standardDecision.SelectedIndex=values.All(v=>v=="No")?1:values.Any(v=>v=="Yes")?2:0;else for(var i=0;i<answers.Length;i++)answers[i].SelectedItem=values[i];evidence.Text=draft.Evidence;confirm.IsChecked=false;feedback.Text="Saved draft restored. Review current facts before completing.";}LoadPolicy();});
 }
 void Run(Action a){try{a();}catch(UnauthorizedAccessException){feedback.Text="Access denied. Ask an authorized manager.";continueButton.IsEnabled=service.Can("Compliance.Record");}catch(ArgumentException e){feedback.Text=e.Message;continueButton.IsEnabled=service.Can("Compliance.Record");}catch(Exception){feedback.Text="Review unavailable. Return to the list and reopen before retrying.";continueButton.IsEnabled=service.Can("Compliance.Record");}}
 void RunPolicy(Action a){try{policyFeedback.Text="";a();}catch(UnauthorizedAccessException){policyFeedback.Text="Access denied. Ask an authorized manager.";}catch(ArgumentException e){policyFeedback.Text=e.Message;}catch(Exception){policyFeedback.Text="Policy change not confirmed. Reopen before retrying.";}}
 void LoadPolicy()
 {
  var name=jurisdiction.Text.Trim();if(policyLoaded&&string.Equals(reviewedPolicyLabel,name,StringComparison.Ordinal))return;
  if(name.Length==0){policyStatus.Text="Enter the permitting jurisdiction.";return;}
  currentPolicy=service.ReadJurisdictionPolicy().SingleOrDefault(x=>string.Equals(x.Jurisdiction,name,StringComparison.OrdinalIgnoreCase));
  reviewedPolicyLabel=name;policyLoaded=true;
  policyStatus.Text=currentPolicy==null?(standard?"No separate jurisdiction registration required under Standard policy.":"No firm policy for this jurisdiction. Authorized managers can record one below."):currentPolicy.Decision=="EligibleForScreening"?"Jurisdiction policy: eligible for screening.":"Jurisdiction policy: "+currentPolicy.Decision+". Screening cannot clear while held.";
  if(!standard&&currentPolicy==null&&policyEditor.Visibility==Visibility.Visible)policyEditor.IsExpanded=true;
 }
 string Refresh()
 {
  var history=proposalRevision.HasValue?service.ReadProposalConflictHistory(project):service.ReadConflictHistory(project);grid.ItemsSource=history;expected=history.FirstOrDefault()?.Id;partyRevision=proposalRevision.HasValue?null:service.ReadPartyEvidenceRevision(project);
  var effective=proposalRevision.HasValue?service.ReadProposalConflictStatus(project,proposalRevision.Value):service.ReadProjectConflictStatus(project);
  status.Text="Current screening: "+effective;continueButton.IsEnabled=service.Can("Compliance.Record");return effective;
 }
 void SavePolicy()
 {
  LoadPolicy();if(!policyLoaded||string.IsNullOrWhiteSpace(reviewedPolicyLabel))throw new ArgumentException("Enter a permitting jurisdiction first.");
  if(!service.Can("Administration.Manage")||!service.Can("Compliance.Policy"))throw new UnauthorizedAccessException();
  if(!RequiredFields.Check(policyFeedback,(policyEvidence,!string.IsNullOrWhiteSpace(policyEvidence.Text),"Enter policy evidence."),(policyConfirm,policyConfirm.IsChecked==true,"Confirm policy review.")))return;
  if(currentPolicy!=null&&MessageBox.Show(Window.GetWindow(this),"Change the jurisdiction policy? Earlier reviews for this jurisdiction become outdated.","Policy change",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
  service.RecordJurisdictionPolicy(reviewedPolicyLabel,currentPolicy?.Id,(string)policyDecision.SelectedItem,policyEvidence.Text,true);
  policyLoaded=false;LoadPolicy();Refresh();policyConfirm.IsChecked=false;confirm.IsChecked=false;policyEditor.IsExpanded=false;policyFeedback.Text="";feedback.Text="Jurisdiction policy saved. Review the project facts and save screening.";changed();
 }
 ConflictReviewInput Input()=>new(jurisdiction.Text,(string)answers[0].SelectedItem,(string)answers[1].SelectedItem,(string)answers[2].SelectedItem,(string)answers[3].SelectedItem,evidence.Text);
 void Save()
 {
  feedback.Text="";
  if(!service.Can("Compliance.Record"))throw new UnauthorizedAccessException();
  if(!RequiredFields.Check(feedback,(jurisdiction,!string.IsNullOrWhiteSpace(jurisdiction.Text),"Enter the permitting jurisdiction."),(evidence,standard&&standardDecision.SelectedIndex==1||!string.IsNullOrWhiteSpace(evidence.Text),"Enter the review evidence or reason."),(confirm,confirm.IsChecked==true,"Confirm that you reviewed the current facts.")))return;
  LoadPolicy();
  var input=new ConflictReviewInput(jurisdiction.Text,(string)answers[0].SelectedItem,(string)answers[1].SelectedItem,(string)answers[2].SelectedItem,(string)answers[3].SelectedItem,string.IsNullOrWhiteSpace(evidence.Text)&&standard?"Manager explicitly confirmed no known conflict after reviewing current facts, restrictions and known participants.":evidence.Text);
  if(proposalRevision.HasValue)service.RecordProposalConflictReview(project,proposalRevision.Value,expected,input,true);else service.RecordConflictReview(project,expected,input,true,partyRevision);
  var effective=Refresh();confirm.IsChecked=false;changed();
  if(effective=="Clear"){feedback.Text="Screening saved — Clear.";return;}
  var reasons=new List<string>();if(answers.Any(a=>(string?)a.SelectedItem!="No"))reasons.Add("One or more questions are Yes or Unknown.");
  if(currentPolicy==null&&!standard)reasons.Add("No matching jurisdiction policy.");else if(currentPolicy!=null&&currentPolicy.Decision!="EligibleForScreening")reasons.Add("Jurisdiction policy is "+currentPolicy.Decision+".");
  if(!proposalRevision.HasValue)reasons.Add("Check current participant declarations and project facts.");
  feedback.Text="Screening saved — HOLD. "+(reasons.Count==0?"Refresh and review current policy and facts.":string.Join(" ",reasons));
 }
}
