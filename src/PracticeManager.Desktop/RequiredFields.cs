using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace PracticeManager.Desktop;
internal static class RequiredFields
{
 public static bool Check(TextBlock feedback,params (Control Field,bool Valid,string Message)[] fields)
 {
  foreach(var item in fields){if(item.Valid)item.Field.ClearValue(Control.BorderBrushProperty);else item.Field.BorderBrush=Brushes.Firebrick;}
  var failures=fields.Where(x=>!x.Valid).ToArray();if(failures.Length==0)return true;
  feedback.Text=string.Join("\n",failures.Select(x=>x.Message));failures[0].Field.BringIntoView();failures[0].Field.Focus();return false;
 }
}
