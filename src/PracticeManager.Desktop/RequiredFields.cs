using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace PracticeManager.Desktop;
internal static class RequiredFields
{
 public static void Add(Panel panel,string label,Control field,bool required=true)
 {
  var heading=new TextBlock();heading.Inlines.Add(new System.Windows.Documents.Run(label));if(required)heading.Inlines.Add(new System.Windows.Documents.Run(" *"){Foreground=Brushes.Firebrick,FontWeight=FontWeights.Bold});panel.Children.Add(heading);panel.Children.Add(field);
 }
 public static bool Check(TextBlock feedback,params (Control Field,bool Valid,string Message)[] fields)
 {
  foreach(var item in fields){if(item.Valid){item.Field.ClearValue(Control.BorderBrushProperty);item.Field.ClearValue(Control.BorderThicknessProperty);}else{item.Field.BorderBrush=Brushes.Firebrick;item.Field.BorderThickness=new Thickness(2);}}
  var failures=fields.Where(x=>!x.Valid).ToArray();if(failures.Length==0)return true;
  feedback.Text=string.Join("\n",failures.Select(x=>x.Message));failures[0].Field.BringIntoView();failures[0].Field.Focus();return false;
 }
}
