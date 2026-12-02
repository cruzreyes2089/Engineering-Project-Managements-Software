using Microsoft.Data.Sqlite;
using PracticeManager.Core;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
namespace PracticeManager.Persistence;

public sealed record AccountingProfile(string Endpoint,string LastSuccessUtc);
public sealed partial class LocalPractice
{
 // In-process synthetic fixture dependency only. Never exposed to desktop settings,
 // command-line switches, persisted data, or network responses. Normal startup
 // always uses Windows package and connected-peer verification.
 internal Func<ManagerDesktopEndpoint.Resolution>? SyntheticAccountingEndpointForFixture { private get; set; }
 private Task<ManagerDesktopEndpoint.Resolution> ResolveInstalledManagerAsync(StoredProfile profile,string key,Guid? marker,CancellationToken ct)
 {
  if(SyntheticAccountingEndpointForFixture!=null)return Task.FromResult(SyntheticAccountingEndpointForFixture());
  return ManagerDesktopEndpoint.ResolveBusinessAsync(ManagerDesktopEndpoint.DiscoverCandidates(),profile.Endpoint,marker,
   (endpoint,token)=>CreateAccountingProbe().FindMarkerAsync(endpoint,key,BusinessMarker.TestName,token),ct);
 }
 private ManagerDesktopProbe CreateAccountingProbe()=>new(UsesInstalledReadOnlyAccounting&&SyntheticAccountingEndpointForFixture==null);
 private sealed record StoredProfile(string Endpoint,byte[] ProtectedValue,string LastSuccessUtc,string Revision);
 private static StoredProfile? ReadProfile(SqliteConnection c,SqliteTransaction t,long actor)
 {
  using var q=Command(c,t,"SELECT endpoint,protected_value,last_success_utc,revision FROM accounting_profiles WHERE user_id=$id",("$id",actor));
  using var r=q.ExecuteReader();
  return r.Read()?new(r.GetString(0),(byte[])r.GetValue(1),r.GetString(2),r.GetString(3)):null;
 }
 public AccountingProfile? ReadAccountingProfile()
 {
  using var c=Open();using var t=c.BeginTransaction();
  var actor=Require(c,t,"Accounting.Connection.Test");
  var p=ReadProfile(c,t,actor);
  return p==null?null:new(p.Endpoint,p.LastSuccessUtc);
 }
 private static byte[] Context(long actor,string endpoint)=>Encoding.UTF8.GetBytes("CRC.PracticeManager.ManagerDesktop.v1|"+actor.ToString(CultureInfo.InvariantCulture)+"|"+endpoint);
 private static string UtcNow()=>DateTimeOffset.UtcNow.ToString("O",CultureInfo.InvariantCulture);
 private long CheckProfileSession(SqliteConnection c,SqliteTransaction t,long generation,long actor,bool manage)
 {
  if(sessionGeneration!=generation||Require(c,t,"Accounting.Connection.Test")!=actor)throw new UnauthorizedAccessException();
  if(manage)Require(c,t,"Accounting.Connection.Manage");
  return actor;
 }
 public async Task<AccountingProbeResult> SaveAccountingProfileAsync(string endpoint,string key,CancellationToken ct=default)
 {
  long actor;string? previous;Guid? marker;var generation=sessionGeneration;
  using(var c=Open())using(var t=c.BeginTransaction()){
   actor=Require(c,t,"Accounting.Connection.Test");Require(c,t,"Accounting.Connection.Manage");previous=ReadProfile(c,t,actor)?.Revision;marker=ReadMarker(c,t);
  }
  if(!OperatingSystem.IsWindows())return new("CredentialUnavailable");
  endpoint=endpoint.Trim();
  var probe=CreateAccountingProbe();
  var result=marker.HasValue?await probe.QualifySyntheticConnectionAsync(endpoint,key,marker.Value,ct):await probe.TestAsync(endpoint,key,ct);
  if(!result.Success)return result;
  if(ct.IsCancellationRequested)return new("Cancelled");
  byte[] encrypted;
  var input=Encoding.UTF8.GetBytes(key);
  try{encrypted=ProtectedData.Protect(input,Context(actor,endpoint),DataProtectionScope.CurrentUser);}
  catch(CryptographicException){return new("CredentialUnavailable");}
  finally{CryptographicOperations.ZeroMemory(input);}
  using var write=Open();using var tx=write.BeginTransaction(deferred:false);
  CheckProfileSession(write,tx,generation,actor,true);
  if(ct.IsCancellationRequested)return new("Cancelled");
  if(ReadProfile(write,tx,actor)?.Revision!=previous)return new("ProfileChanged");
  if(ReadMarker(write,tx)!=marker)return new("MarkerChanged");
  Exec(write,tx,"INSERT INTO accounting_profiles(user_id,endpoint,protected_value,last_success_utc,revision) VALUES($id,$e,$v,$s,$r) ON CONFLICT(user_id) DO UPDATE SET endpoint=excluded.endpoint,protected_value=excluded.protected_value,last_success_utc=excluded.last_success_utc,revision=excluded.revision",("$id",actor),("$e",endpoint),("$v",encrypted),("$s",UtcNow()),("$r",Guid.NewGuid().ToString("N")));
  Audit(write,tx,actor,"Save","AccountingProfile",actor);tx.Commit();return result;
 }
 public Task<AccountingProbeResult> TestSavedAccountingProfileAsync(CancellationToken ct=default)=>UseSavedAccountingProfileAsync(false,ct);
 public Task<AccountingProbeResult> InspectSavedCustomersAsync(CancellationToken ct=default)=>UseSavedAccountingProfileAsync(true,ct);
 public Task<AccountingProbeResult> ReadSavedCustomersAsync(int skip,CancellationToken ct=default)=>UseSavedAccountingProfileAsync(false,ct,skip);
 public Task<AccountingProbeResult> InspectSavedResourceAsync(AccountingDiscoveryResource resource,CancellationToken ct=default)=>UseSavedAccountingProfileAsync(true,ct,resource:resource);
 public Task<AccountingProbeResult> ReadSavedAccountsAsync(CancellationToken ct=default)=>UseSavedAccountingProfileAsync(false,ct,readAccounts:true);
 private Task<AccountingProbeResult> ReadStableMappedAccountsAsync(CancellationToken ct)=>UseSavedAccountingProfileAsync(false,ct,readAccounts:true,requireStableMarker:true);
 private Task<AccountingProbeResult> ReadMappedCustomersAsync(int skip,CancellationToken ct)=>UseSavedAccountingProfileAsync(false,ct,skip,verifyMarkerAfterRead:true);
 private async Task<AccountingProbeResult> UseSavedAccountingProfileAsync(bool inspect,CancellationToken ct,int? customerSkip=null,AccountingDiscoveryResource? resource=null,bool readAccounts=false,bool requireStableMarker=false,bool verifyMarkerAfterRead=false)
 {
  long actor;StoredProfile? profile;Guid? marker;var generation=sessionGeneration;
  using(var c=Open())using(var t=c.BeginTransaction()){
   actor=Require(c,t,"Accounting.Connection.Test");profile=ReadProfile(c,t,actor);marker=ReadMarker(c,t);
  }
  if(profile==null)return new("NotConfigured");
  // Installed customers and account data require an enrolled marker, not just a successful connection test.
  var installedDataRead=UsesInstalledReadOnlyAccounting&&(customerSkip.HasValue||resource.HasValue||readAccounts||inspect);
  if((requireStableMarker||installedDataRead)&&!marker.HasValue)return new("MarkerNotEnrolled");
  if(UsesInstalledReadOnlyAccounting&&(resource.HasValue||readAccounts||inspect))return new("DiagnosticNotAvailable");
  if(!OperatingSystem.IsWindows())return new("CredentialUnavailable");
  byte[] clear;
  try{clear=ProtectedData.Unprotect(profile.ProtectedValue,Context(actor,profile.Endpoint),DataProtectionScope.CurrentUser);}
  catch(CryptographicException){return new("CredentialUnavailable");}
  AccountingProbeResult result;
  try{
   var probe=CreateAccountingProbe();
   var endpoint=profile.Endpoint;
   var key=Encoding.UTF8.GetString(clear);
   if(UsesInstalledReadOnlyAccounting){
    var resolved=await ResolveInstalledManagerAsync(profile,key,marker,ct);
    if(resolved.Endpoint==null)return new(resolved.Outcome);
    endpoint=resolved.Endpoint;
   }
   // The original endpoint remains the DPAPI entropy context and the profile
   // revision remains unchanged. Discovery is a transport choice, not a new credential.
   if(marker.HasValue){var verified=await VerifyMarkerAtAsync(endpoint,key,marker.Value,ct,probe);if(!verified.Success)return verified;}
   result=readAccounts?await probe.ReadAccountsAsync(endpoint,key,ct):resource is AccountingDiscoveryResource target?await probe.InspectResourceAsync(endpoint,key,target,ct):customerSkip is int offset?await probe.ReadCustomerPageAsync(endpoint,key,offset,ct):inspect?await probe.InspectCustomersAsync(endpoint,key,ct):await probe.TestAsync(endpoint,key,ct);
   if((requireStableMarker||verifyMarkerAfterRead||installedDataRead||UsesInstalledReadOnlyAccounting)&&marker.HasValue&&result.Success){var after=await VerifyMarkerAtAsync(endpoint,key,marker.Value,ct,probe);if(!after.Success)return after;}
  }
  finally{CryptographicOperations.ZeroMemory(clear);}
  using var write=Open();using var tx=write.BeginTransaction(deferred:false);
  CheckProfileSession(write,tx,generation,actor,false);
  if(ct.IsCancellationRequested)return new("Cancelled");
  if(ReadProfile(write,tx,actor)?.Revision!=profile.Revision)return new("ProfileChanged");
  if(ReadMarker(write,tx)!=marker)return new("MarkerChanged");
  if(result.Success){
   Exec(write,tx,"UPDATE accounting_profiles SET last_success_utc=$s WHERE user_id=$id AND revision=$r",("$s",UtcNow()),("$id",actor),("$r",profile.Revision));
   tx.Commit();
  }
  return result.Success&&(customerSkip.HasValue||resource.HasValue||readAccounts)?result with {ProfileRevision=profile.Revision}:result;
 }
 public void RemoveAccountingProfile()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);
  var actor=Require(c,t,"Accounting.Connection.Test");Require(c,t,"Accounting.Connection.Manage");
  if(Exec(c,t,"DELETE FROM accounting_profiles WHERE user_id=$id",("$id",actor))>0)Audit(c,t,actor,"Remove","AccountingProfile",actor);
  t.Commit();
 }
}
