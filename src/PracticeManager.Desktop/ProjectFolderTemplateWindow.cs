using System.Windows;
using System.Windows.Controls;
using PracticeManager.Core;
using PracticeManager.Persistence;
namespace PracticeManager.Desktop;

internal sealed class ProjectFolderTemplateWindow:Window
{
 readonly StackPanel rows=new();
 readonly TextBox custom=new(){MaxLength=100};
 readonly TextBlock preview=new(){TextWrapping=TextWrapping.Wrap};
 readonly List<CheckBox> choices=new();
 readonly LocalPractice? service;readonly long project;readonly string projectLabel;
 bool ready,settingsDirty;
 readonly CheckBox inherit=new(){Content="Use company folder defaults"};
 readonly CheckBox automatic=new(){Content="Automatically create folders when project starts"};
 FolderConfiguration? configuration;FolderRegisterEntry? reference;EffectiveProjectFolderPreferences? preferences;
 readonly Button create=new(){Content="Create selected folders (test)",IsEnabled=false};
 public ProjectFolderTemplateWindow(LocalPractice? service=null,long project=0,string? projectLabel=null)
 {
  this.service=service;this.project=project;this.projectLabel=projectLabel??"Selected project";
  if(service!=null&&!service.IsDocumentAcceptance&&!service.IsProductionAcceptance)throw new UnauthorizedAccessException();
  Title=service==null?"Project folder template — preview":service.IsProductionAcceptance?"Project folders":"Project folders — synthetic test";if(service?.IsProductionAcceptance==true)create.Content="Create selected folders";Width=650;Height=720;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  var root=new DockPanel{Margin=new Thickness(16)};var head=new StackPanel();
  head.Children.Add(new TextBlock{Text=service==null?"Choose folders for your project. Consultant MEP belongs in Reference Documents. Preview only.":service.IsProductionAcceptance?"Choose folders to create in the configured project workspace. Existing files are preserved.":"Choose project folders to create in the dedicated synthetic test workspace. Existing files are preserved.",TextWrapping=TextWrapping.Wrap});
  if(service!=null)head.Children.Add(new TextBlock{Text=this.projectLabel,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
  var bar=new WrapPanel();WorkWindowFields.Button(bar,"Reset selection",Reset);if(service!=null){WorkWindowFields.Button(bar,"Reload",()=>Load());create.Click+=(_,_)=>Create();bar.Children.Add(create);}
  head.Children.Add(bar);DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
  var body=new StackPanel();
  if(service?.IsProductionAcceptance==true){body.Children.Add(inherit);body.Children.Add(automatic);body.Children.Add(new TextBlock{Text="Save project preferences to override company defaults. Folder creation adds selected folders only; it never moves, renames or deletes existing files.",TextWrapping=TextWrapping.Wrap});inherit.Checked+=(_,_)=>PreferenceChanged();inherit.Unchecked+=(_,_)=>PreferenceChanged();automatic.Checked+=(_,_)=>PreferenceChanged();automatic.Unchecked+=(_,_)=>PreferenceChanged();}
  body.Children.Add(rows);
  if(service==null||service.IsProductionAcceptance){RequiredFields.Add(body,"Custom folder name (required only when adding)",custom,true);var actions=new WrapPanel();WorkWindowFields.Button(actions,"Add",AddCustom);if(service!=null)WorkWindowFields.Button(actions,"Save project preferences",SavePreferences);body.Children.Add(actions);}body.Children.Add(preview);
  root.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});Content=root;Load();
 }
 IReadOnlyList<ProjectFolderTemplateItem> Items()=>choices.Select(x=>new ProjectFolderTemplateItem((string)x.Content,x.IsChecked==true)).ToArray();
 void AddRow(ProjectFolderTemplateItem item)
 {
  var box=new CheckBox{Content=item.Name,IsChecked=item.IncludedByDefault,Margin=new Thickness(0,4,0,4)};
  box.Checked+=(_,_)=>Preview();box.Unchecked+=(_,_)=>Preview();choices.Add(box);rows.Children.Add(box);
 }
 void Reset(){if(service!=null&&!ready)return;ready=false;choices.Clear();rows.Children.Clear();custom.Clear();foreach(var item in preferences?.Template??configuration?.Template??ProjectFolderTemplate.Defaults)AddRow(item);if(preferences!=null){inherit.IsChecked=preferences.InheritsCompany;automatic.IsChecked=preferences.Automatic;automatic.IsEnabled=!preferences.InheritsCompany;}settingsDirty=false;ready=true;Preview();}
 void PreferenceChanged(){automatic.IsEnabled=inherit.IsChecked!=true;if(!ready)return;settingsDirty=true;Preview();}
 void SavePreferences()
 {
  if(service?.IsProductionAcceptance!=true||!ready||preferences==null)return;
  try{service.SaveProjectFolderPreferences(project,preferences.Revision,inherit.IsChecked==true,automatic.IsChecked==true,Items());if(Load())preview.Text="Project preferences saved. Existing folders remain unchanged.\n"+preview.Text;}
  catch(ArgumentException ex){preview.Text=ex.Message;ready=false;create.IsEnabled=false;}
  catch(Exception){preview.Text="Project preferences not confirmed. Reload before retrying.";ready=false;create.IsEnabled=false;}
 }
 bool Load()
 {
  ready=false;settingsDirty=false;create.IsEnabled=false;configuration=null;reference=null;preferences=null;choices.Clear();rows.Children.Clear();
  try{
   if(service?.IsProductionAcceptance==true){
    if(!service.Can("Projects.Setup")||!service.Can("Projects.View")||!service.Can("Clients.View"))throw new UnauthorizedAccessException();
    preferences=service.ReadProjectFolderPreferences(project);
   }else if(service!=null){
    var currentConfiguration=service.ReviewAcceptanceFolderConfigurations().LastOrDefault();
    var currentReference=service.ReviewAcceptanceProjectFolders(project).LastOrDefault();
    if(!service.CanRegisterProjectDocuments(project)||!service.Can("Administration.Manage"))throw new UnauthorizedAccessException();
    if(currentReference!=null&&(currentReference.State!="Registered"||currentReference.ConfigurationHash!=currentConfiguration?.Hash))throw new ArgumentException("Resolve the existing folder reference in advanced settings.");
    configuration=currentConfiguration;reference=currentReference;
   }
   ready=true;Reset();return true;
  }
  catch(UnauthorizedAccessException){preview.Text="Access denied.";}
  catch(ArgumentException e){preview.Text=e.Message;}
  catch(Exception){preview.Text="Folder setup unavailable. Reload before retrying.";}
  ready=false;settingsDirty=false;create.IsEnabled=false;configuration=null;reference=null;preferences=null;choices.Clear();rows.Children.Clear();return false;
 }
 void Create()
 {
  if(service==null||!ready||!create.IsEnabled)return;
  try{var selected=Items();var names=ProjectFolderTemplate.Preview(selected);if(MessageBox.Show(this,"Create the selected folders for "+projectLabel+(service.IsProductionAcceptance?" in the configured project workspace?":" in the synthetic project workspace?")+" Existing files remain unchanged.\n"+string.Join("\n",names),"Create project folders",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
   (string ProjectFolder,int Created,int Existing) result=service.IsProductionAcceptance?service.SetupProductionAcceptanceFolders(project,selected,preferences?.Revision):service.SetupAcceptanceProjectFolders(project,configuration?.Hash,reference?.Hash,selected,true);if(Load())preview.Text=$"{result.Created} created; {result.Existing} already present.\n{result.ProjectFolder}";else preview.Text="Folder setup recorded. Reload failed; do not repeat until reconciled. "+preview.Text;}
  catch(UnauthorizedAccessException){ready=false;settingsDirty=false;create.IsEnabled=false;configuration=null;reference=null;preferences=null;choices.Clear();rows.Children.Clear();preview.Text="Access denied. Reload before retrying.";}
  catch(ArgumentException e){ready=false;create.IsEnabled=false;preview.Text=e.Message+" Reload before retrying; earlier setup steps may remain.";}
  catch(Exception){ready=false;create.IsEnabled=false;preview.Text="Setup not confirmed. Some folders or records may exist. Reload and reconcile before retrying.";}
 }
 void AddCustom()
 {
  try{if(!RequiredFields.Check(preview,(custom,RequiredFields.Present(custom),"Enter a custom folder name to add.")))return;if(service?.IsProductionAcceptance==true&&(!ready||inherit.IsChecked==true))throw new ArgumentException("Disable company inheritance before adding a custom project folder.");var item=new ProjectFolderTemplateItem(custom.Text,true);_=ProjectFolderTemplate.Preview(Items().Append(item).ToArray());AddRow(item);custom.Clear();if(service?.IsProductionAcceptance==true)settingsDirty=true;Preview();}
  catch(ArgumentException e){preview.Text=e.Message;}
 }
 void Preview()
 {
  if(!ready)return;
  try{preview.Text="Selected project folders:\n"+string.Join("\n",ProjectFolderTemplate.Preview(Items()));create.IsEnabled=service!=null&&!settingsDirty;if(settingsDirty)preview.Text+="\nSave project preferences before creating folders.";}
  catch(ArgumentException e){create.IsEnabled=false;preview.Text=e.Message;}
 }
}
