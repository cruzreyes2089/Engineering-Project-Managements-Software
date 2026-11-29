using System.Globalization;
namespace PracticeManager.Core;

// Local input convenience only. Store and compare the resulting UTC instant.
// Explicit offsets distinguish repeated wall-clock times during DST fallback.
public static class AttendanceLocalTime
{
 public const string LocalFormat="yyyy-MM-dd HH:mm:ss";
 public const string OffsetFormat="yyyy-MM-dd HH:mm:ss zzz";
 public static string Format(DateTimeOffset value,TimeZoneInfo zone)=>TimeZoneInfo.ConvertTime(value,zone).ToString(OffsetFormat,CultureInfo.InvariantCulture);
 public static DateTimeOffset Parse(string text,TimeZoneInfo zone)
 {
  text=text.Trim();
  if(DateTimeOffset.TryParseExact(text,OffsetFormat,CultureInfo.InvariantCulture,DateTimeStyles.None,out var explicitTime))
  {
   var wall=explicitTime.DateTime;
   if(zone.IsInvalidTime(wall))throw new ArgumentException("This local time does not exist due to the clock change.");
   if(TimeZoneInfo.ConvertTime(explicitTime,zone).Offset!=explicitTime.Offset)
    throw new ArgumentException("The entered UTC offset does not match the selected local time zone.");
   return explicitTime.ToUniversalTime();
  }
  if(!DateTime.TryParseExact(text,LocalFormat,CultureInfo.InvariantCulture,DateTimeStyles.None,out var local))
   throw new ArgumentException("Enter local date and time as yyyy-MM-dd HH:mm:ss, with an offset if needed.");
  local=DateTime.SpecifyKind(local,DateTimeKind.Unspecified);
  if(zone.IsInvalidTime(local))throw new ArgumentException("This local time does not exist due to the clock change.");
  if(zone.IsAmbiguousTime(local))throw new ArgumentException("This local time occurs twice. Include the correct UTC offset: "+string.Join(" or ",zone.GetAmbiguousTimeOffsets(local).Select(x=>new DateTimeOffset(local,x).ToString("zzz",CultureInfo.InvariantCulture)))+".");
  return new DateTimeOffset(local,zone.GetUtcOffset(local)).ToUniversalTime();
 }
}
