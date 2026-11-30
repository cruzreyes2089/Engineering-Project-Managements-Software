using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace PracticeManager.Desktop;
internal static class RequiredFields
{
 sealed class Rule
 {
  public Func<bool>? Valid;
  public string Message="";
  public bool Failed;
  public TextBlock? InlineError;
 }
 static readonly ConditionalWeakTable<Control,Rule> Rules=new();
 static Rule State(Control field)=>Rules.GetValue(field,f=>{
  var state=new Rule();
  void Recheck(){if(state.Failed&&state.Valid!=null&&state.Valid())Paint(f,state,false);}
  if(f is TextBox text)text.TextChanged+=(_,_)=>Recheck();
  else if(f is PasswordBox password)password.PasswordChanged+=(_,_)=>Recheck();
  else if(f is ComboBox combo){combo.SelectionChanged+=(_,_)=>Recheck();combo.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((_,_)=>Recheck()));}
  else if(f is DatePicker date)date.SelectedDateChanged+=(_,_)=>Recheck();
  else if(f is CheckBox check){check.Checked+=(_,_)=>Recheck();check.Unchecked+=(_,_)=>Recheck();}
  return state;
 });
 static void Paint(Control field,Rule state,bool failed)
 {
  if(failed){field.BorderBrush=Brushes.Firebrick;field.BorderThickness=new Thickness(2);}
  else if(state.Failed){field.ClearValue(Control.BorderBrushProperty);field.ClearValue(Control.BorderThicknessProperty);}
  state.Failed=failed;
  if(state.InlineError!=null){state.InlineError.Text=failed?state.Message:"";state.InlineError.Visibility=failed?Visibility.Visible:Visibility.Collapsed;}
 }
 public static TextBlock Label(string label,bool required=true)
 {
  var heading=new TextBlock();heading.Inlines.Add(new System.Windows.Documents.Run(label));if(required)heading.Inlines.Add(new System.Windows.Documents.Run(" *"){Foreground=Brushes.Firebrick,FontWeight=FontWeights.Bold});return heading;
 }
 public static TextBlock Add(Panel panel,string label,Control field,bool required=true,Func<bool>? valid=null)
 {
  var heading=Label(label,required);panel.Children.Add(heading);panel.Children.Add(field);
  var error=new TextBlock{Foreground=Brushes.Firebrick,TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed};panel.Children.Add(error);State(field).InlineError=error;
  if(required||valid!=null)Register(field,valid??(()=>Present(field)),"Check "+label+".");
  return heading;
 }
 public static void MarkRequired(TextBlock label,string text,bool required){label.Inlines.Clear();label.Inlines.Add(new System.Windows.Documents.Run(text));if(required)label.Inlines.Add(new System.Windows.Documents.Run(" *"){Foreground=Brushes.Firebrick,FontWeight=FontWeights.Bold});}
 public static bool Present(Control field)=>field switch
 {
  TextBox b=>!string.IsNullOrWhiteSpace(b.Text),
  PasswordBox b=>!string.IsNullOrEmpty(b.Password),
  ComboBox b=>b.IsEditable?!string.IsNullOrWhiteSpace(b.Text):b.SelectedItem!=null,
  DatePicker b=>b.SelectedDate.HasValue,
  CheckBox b=>b.IsChecked==true,
  _=>true
 };
 public static void Register(Control field,Func<bool> valid,string message){var rule=State(field);rule.Valid=valid;rule.Message=message;}
 public static void Recheck(Control field){if(Rules.TryGetValue(field,out var rule)&&rule.Failed&&rule.Valid?.Invoke()==true)Paint(field,rule,false);}
 public static bool CheckRegistered(TextBlock feedback,DependencyObject root)
 {
  var checks=new List<(Control Field,bool Valid,string Message)>();
  void Walk(DependencyObject element){if(element is UIElement e&&e.Visibility!=Visibility.Visible)return;if(element is Control field&&Rules.TryGetValue(field,out var rule)&&rule.Valid!=null){checks.Add((field,rule.Valid(),rule.Message));return;}foreach(var child in LogicalTreeHelper.GetChildren(element))if(child is DependencyObject d)Walk(d);}
  Walk(root);return Check(feedback,checks.ToArray());
 }
 public static bool Check(TextBlock feedback,params (Control Field,bool Valid,string Message)[] fields)
 {
  foreach(var item in fields){var state=State(item.Field);state.Message=item.Message;Paint(item.Field,state,!item.Valid);}
  var failures=fields.Where(x=>!x.Valid).ToArray();if(failures.Length==0)return true;
  feedback.Text=string.Join("\n",failures.Select(x=>x.Message));failures[0].Field.BringIntoView();failures[0].Field.Focus();return false;
 }
}
