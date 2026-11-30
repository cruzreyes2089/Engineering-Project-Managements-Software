namespace PracticeManager.Core;

// Calendar schedule in the chosen local zone, UTC instants for comparisons.
// The default is a suggestion only, never a retroactive change of retention.
public sealed record BackupSchedule(bool Enabled,int DaysMask,int MinuteOfDay,int KeepCount,bool CatchUp)
{
 public static BackupSchedule Suggested=>new(true,(1<<(int)DayOfWeek.Monday)|(1<<(int)DayOfWeek.Wednesday)|(1<<(int)DayOfWeek.Sunday),1439,7,true);
 public void Validate()
 {
  if(DaysMask<0||DaysMask>127||(Enabled&&DaysMask==0)||MinuteOfDay is <0 or >=1440||KeepCount is <1 or >100)
   throw new ArgumentException("Select backup days, a valid local time and 1–100 automatic backups to keep.");
 }
 public bool Includes(DayOfWeek day)=>(DaysMask&(1<<(int)day))!=0;
 DateTimeOffset Slot(DateOnly date,TimeZoneInfo zone)
 {
  var wall=date.ToDateTime(TimeOnly.MinValue).AddMinutes(MinuteOfDay);
  // During a spring-forward gap, use the first valid wall minute.
  for(var i=0;zone.IsInvalidTime(wall)&&i<1440;i++)wall=wall.AddMinutes(1);
  if(zone.IsInvalidTime(wall))throw new ArgumentException("Backup time zone requires review.");
  // During a fall-back overlap, the earlier instant is the single scheduled slot.
  var offset=zone.IsAmbiguousTime(wall)?zone.GetAmbiguousTimeOffsets(wall).Max():zone.GetUtcOffset(wall);
  return new DateTimeOffset(wall,offset).ToUniversalTime();
 }
 public DateTimeOffset? LatestDue(DateTimeOffset now,DateTimeOffset effective,TimeZoneInfo zone)
 {
  Validate();if(!Enabled||now<effective)return null;
  var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now,zone).DateTime);
  for(var i=0;i<=7;i++)
  {
   var date=today.AddDays(-i);if(!Includes(date.DayOfWeek))continue;
   var slot=Slot(date,zone);
   if(slot>now)continue;
   if(slot<effective)return null;
   // Without catch-up, allow a 30-minute window for the in-app periodic check.
   return CatchUp||now-slot<TimeSpan.FromMinutes(30)?slot:null;
  }
  return null;
 }
 public DateTimeOffset? NextSlot(DateTimeOffset now,TimeZoneInfo zone)
 {
  Validate();if(!Enabled)return null;
  var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now,zone).DateTime);
  for(var i=0;i<=7;i++)
  {
   var date=today.AddDays(i);if(!Includes(date.DayOfWeek))continue;
   var slot=Slot(date,zone);if(slot>now)return slot;
  }
  return null;
 }
}
