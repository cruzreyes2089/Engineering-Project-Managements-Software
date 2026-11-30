using System.Text.Json;
using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed record BackupScheduleSettings(int Revision,BackupSchedule Schedule,DateTimeOffset EffectiveUtc);
public sealed partial class LocalPractice
{
 const string BackupSchedulePrefix="BackupSchedule:";
 BackupScheduleSettings ReadBackupSchedule(SqliteConnection c,SqliteTransaction t)
 {
  var current=new BackupScheduleSettings(0,BackupSchedule.Suggested,DateTimeOffset.MinValue);
  using var q=Command(c,t,"SELECT action FROM audit_events WHERE entity='Firm' AND entity_id=1 AND action LIKE 'BackupSchedule:%' ORDER BY id");
  using var rows=q.ExecuteReader();
  while(rows.Read())
  {
   var action=rows.GetString(0);
   if(action.Length>1024||current.Revision>=1000)throw new ArgumentException("Backup settings history requires review.");
   var next=JsonSerializer.Deserialize<BackupScheduleSettings>(action[BackupSchedulePrefix.Length..])??throw new ArgumentException("Invalid backup settings history.");
   if(next.Schedule==null||next.Revision!=current.Revision+1||next.EffectiveUtc.Offset!=TimeSpan.Zero||next.EffectiveUtc<current.EffectiveUtc)
    throw new ArgumentException("Backup settings revision invalid.");
   next.Schedule.Validate();current=next;
  }
  return current;
 }
 public BackupScheduleSettings ReadManagedBackupSchedule()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);Require(c,t,"Administration.RecoveryCopy");
  if(productionFixtureLayout==null)throw new UnauthorizedAccessException("Configured workspace required.");
  return ReadBackupSchedule(c,t);
 }
 public BackupScheduleSettings SaveManagedBackupSchedule(int expectedRevision,BackupSchedule schedule)
 {
  ArgumentNullException.ThrowIfNull(schedule);schedule.Validate();
  if(!Can("Administration.Manage"))throw new UnauthorizedAccessException();
  using var lease=AcquireManagedBackupOperation();
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);Require(c,t,"Administration.RecoveryCopy");
  if(productionFixtureLayout==null)throw new UnauthorizedAccessException("Configured workspace required.");
  var current=ReadBackupSchedule(c,t);
  if(current.Revision!=expectedRevision||current.Revision>=1000)throw new ArgumentException("Backup settings changed. Reload.");
  var now=DateTimeOffset.UtcNow;
  if(now<current.EffectiveUtc)throw new ArgumentException("Computer clock requires review.");
  var next=new BackupScheduleSettings(current.Revision+1,schedule,now);
  Audit(c,t,actor,BackupSchedulePrefix+JsonSerializer.Serialize(next),"Firm",1);t.Commit();return next;
 }
}
