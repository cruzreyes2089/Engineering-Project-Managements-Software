using System.Text.Json;
using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;
public sealed record AttendancePreference(long Revision,bool Enabled);
public sealed record PayPeriodSettings(long Revision,PayPeriodPolicy? Policy);
public sealed partial class LocalPractice
{
 const string PayPeriodPrefix="PayPeriodSettings:";
 static PayPeriodSettings ReadPayPeriodCore(SqliteConnection c,SqliteTransaction t)
 {
  using var q=Command(c,t,"SELECT id,action FROM audit_events WHERE entity='Firm' AND entity_id=1 AND action LIKE 'PayPeriodSettings:%' ORDER BY id DESC LIMIT 1");using var r=q.ExecuteReader();
  if(!r.Read())return new(0,null);var action=r.GetString(1);if(action.Length>512)throw new ArgumentException("Pay period settings require review.");
  var policy=JsonSerializer.Deserialize<PayPeriodPolicy>(action[PayPeriodPrefix.Length..])??throw new ArgumentException("Invalid pay period settings.");policy.Validate();return new(r.GetInt64(0),policy);
 }
 public PayPeriodSettings ReadPayPeriodSettings()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireAuthenticatedSession(c,t);return ReadPayPeriodCore(c,t);
 }
 public PayPeriodSettings SavePayPeriodSettings(long expected,PayPeriodPolicy policy)
 {
  policy.Validate();using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);if(ReadPayPeriodCore(c,t).Revision!=expected)throw new ArgumentException("Pay period settings changed. Reload.");Audit(c,t,actor,PayPeriodPrefix+JsonSerializer.Serialize(policy),"Firm",1);var saved=ReadPayPeriodCore(c,t);t.Commit();return saved;
 }
 public AttendancePreference ReadAttendancePreference()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireAuthenticatedSession(c,t);return ReadAttendancePreferenceCore(c,t);
 }
 static AttendancePreference ReadAttendancePreferenceCore(SqliteConnection c,SqliteTransaction t)
 {
  using var q=Command(c,t,"SELECT id,action FROM audit_events WHERE entity='Firm' AND entity_id=1 AND action IN ('AttendancePreference:Enabled','AttendancePreference:Disabled') ORDER BY id DESC LIMIT 1");using var r=q.ExecuteReader();return r.Read()?new(r.GetInt64(0),r.GetString(1)=="AttendancePreference:Enabled"):new(0,false);
 }
 public AttendancePreference SaveAttendancePreference(long expected,bool enabled)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);var current=ReadAttendancePreferenceCore(c,t);if(current.Revision!=expected)throw new ArgumentException("Attendance setting changed. Reload.");
  if(current.Enabled!=enabled)Audit(c,t,actor,enabled?"AttendancePreference:Enabled":"AttendancePreference:Disabled","Firm",1);
  var result=ReadAttendancePreferenceCore(c,t);t.Commit();return result;
 }
}
