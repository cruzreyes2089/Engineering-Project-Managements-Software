using System.Globalization;
namespace PracticeManager.Core;

// Display boundary only. Never change persisted timestamps, signed evidence,
// external wire formats, elapsed-time comparisons, or calendar-only dates.
public static class LocalTimestamp
{
 public static string Display(object? value,TimeZoneInfo zone)
 {
  if(value==null)return "";
  DateTimeOffset instant;
  if(value is DateTimeOffset dto)instant=dto;
  else if(value is DateTime dt)
   instant=dt.Kind==DateTimeKind.Local?new DateTimeOffset(dt):new DateTimeOffset(DateTime.SpecifyKind(dt,DateTimeKind.Utc));
  else if(value is string text)
  {
   if(string.IsNullOrWhiteSpace(text))return "";
   // UTC-named persisted fields may use ISO-8601 or SQLite's UTC date-time text.
   // Reject date-only or unrecognized inputs instead of inventing a time.
   if(text.Length<19||text[4]!='-'||text[7]!='-'||(text[10]!='T'&&text[10]!=' ')||text[13]!=':'||text[16]!=':'||
    !DateTimeOffset.TryParse(text,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out instant))
    return "Timestamp unavailable";
  }
  else return "Timestamp unavailable";
  return AttendanceLocalTime.Format(instant,zone);
 }
}
