using System.Globalization;
using System.Windows.Data;
using PracticeManager.Core;
namespace PracticeManager.Desktop;
internal sealed class LocalTimestampConverter:IValueConverter
{
 public static readonly LocalTimestampConverter Instance=new();
 public static string Display(object? value)=>LocalTimestamp.Display(value,TimeZoneInfo.Local);
 public static Binding Bind(string path)=>new(path){Converter=Instance,Mode=BindingMode.OneWay};
 public static bool IsTimestamp(string path)=>path.EndsWith("Utc",StringComparison.Ordinal);
 public static string Header(string title)=>title=="UTC"?"Recorded (local)":title.Replace(" (UTC)"," (local)",StringComparison.Ordinal).Replace(" UTC"," (local)",StringComparison.Ordinal);
 public object Convert(object value,Type targetType,object parameter,CultureInfo culture)=>Display(value);
 public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture)=>throw new NotSupportedException();
}
