using System.Windows;
using System.Windows.Controls;
using PracticeManager.Persistence;
using PracticeManager.Core;
namespace PracticeManager.Desktop;
internal static class ProjectPickerFilters
{
 public static UIElement Build(LocalPractice service,ComboBox projects,bool invoiceOnly,Action<string> showStatus)
 {
  var bar=new WrapPanel();var query=new TextBox{Width=240,MaxLength=150};var state=new ComboBox{ItemsSource=invoiceOnly?new[]{"Active","OperationalClosed","All"}:new[]{"Active","Pending","OperationalClosed","All"},SelectedIndex=0};
  bar.Children.Add(new TextBlock{Text="Search project, client or address",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(2)});bar.Children.Add(query);bar.Children.Add(state);
  void Reload(){try{var selected=(projects.SelectedItem as PendingProject)?.Id;var rows=service.SearchPendingProjects(query.Text,(string)state.SelectedItem).Where(p=>!invoiceOnly||p.State is "Active" or "OperationalClosed").ToArray();projects.ItemsSource=rows;projects.SelectedItem=rows.FirstOrDefault(p=>p.Id==selected);showStatus(rows.Length+" matching project(s).");}catch(UnauthorizedAccessException){projects.ItemsSource=null;showStatus("Project access denied.");}catch(ArgumentException ex){projects.ItemsSource=null;showStatus(ex.Message);}catch(Exception){projects.ItemsSource=null;showStatus("Projects unavailable. Refresh search.");}}
  WorkWindowFields.Button(bar,"Search / refresh",Reload);state.SelectionChanged+=(_,_)=>Reload();query.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter)Reload();};Reload();return bar;
 }
}
