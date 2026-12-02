using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed partial class LocalPractice
{
 public bool CanReadProjectAccounting()=>UsesInstalledReadOnlyAccounting&&CanManageCustomerLinks()&&CanManageBusinessMarker()&&Can("Projects.View")&&Can("Reports.Financial");
 private long RequireProjectAccounting(SqliteConnection c,SqliteTransaction t)
 {
  if(!UsesInstalledReadOnlyAccounting)throw new UnauthorizedAccessException("Installed read-only workspace required.");
  var actor=RequireMapping(c,t);RequireMarker(c,t);RequireReport(c,t,"Reports.Financial");return actor;
 }
 private Guid? LinkedProjectCustomer(SqliteConnection c,SqliteTransaction t,long actor,string revision,long client)
 {
  var value=Scalar(c,t,"SELECT customer_key FROM accounting_customer_links WHERE user_id=$a AND revision=$r AND client_id=$i",("$a",actor),("$r",revision),("$i",client));
  return value is string raw&&Guid.TryParseExact(raw,"D",out var key)&&key!=Guid.Empty?key:null;
 }
 public async Task<ProjectFinancialOverview> ReadProjectFinancialOverviewAsync(long project,DateOnly start,DateOnly end,CancellationToken ct=default)
 {
  var generation=sessionGeneration;long actor;
  using(var c=Open())using(var t=c.BeginTransaction()){
   actor=RequireProjectAccounting(c,t);Require(c,t,"Billing.Invoices.View");Require(c,t,"Billing.Rates");ProjectRow(c,t,project);DateRange(start,end,366);
  }
  var observed=await ReadProjectAccountingAsync(project,ct);
  using var read=Open();using var tx=read.BeginTransaction(deferred:true);
  if(sessionGeneration!=generation||RequireProjectAccounting(read,tx)!=actor)throw new UnauthorizedAccessException();
  Require(read,tx,"Billing.Invoices.View");Require(read,tx,"Billing.Rates");
  ct.ThrowIfCancellationRequested();
  return ProjectFinancialOverview.Combine(ReadProjectFinancialCore(read,tx,project,start,end),observed);
 }
 public async Task<ProjectAccountingSummary> ReadProjectAccountingAsync(long project,CancellationToken ct=default)
 {
  long actor,client;string number;StoredProfile? profile;Guid? marker,customer;string? business;var generation=sessionGeneration;
  using(var c=Open())using(var t=c.BeginTransaction()){
   actor=RequireProjectAccounting(c,t);var p=ProjectRow(c,t,project);client=p.Client;number=p.Number;
   profile=ReadProfile(c,t,actor);marker=ReadMarker(c,t);
   if(profile==null)return new("NotConfigured");
   if(marker==null)return new("MarkerNotEnrolled");
   business=ScopeBusiness(c,t,actor,profile.Revision);
   customer=LinkedProjectCustomer(c,t,actor,profile.Revision,client);
   if(customer==null||string.IsNullOrWhiteSpace(business))return new("CustomerLinkRequired");
  }
  if(!OperatingSystem.IsWindows())return new("CredentialUnavailable");
  byte[] clear;
  try{clear=ProtectedData.Unprotect(profile.ProtectedValue,Context(actor,profile.Endpoint),DataProtectionScope.CurrentUser);}
  catch(CryptographicException){return new("CredentialUnavailable");}
  CollectionPreview observation;
  try{
   var resolved=await ResolveInstalledManagerAsync(profile,Encoding.UTF8.GetString(clear),marker,ct);
   if(resolved.Endpoint==null)return new(resolved.Outcome);
   observation=await CreateAccountingProbe().ReadLinkedBusinessInvoicesAsync(resolved.Endpoint,Encoding.UTF8.GetString(clear),marker.Value,business,ct);
  }
  finally{CryptographicOperations.ZeroMemory(clear);}
  using var read=Open();using var tx=read.BeginTransaction();
  if(sessionGeneration!=generation||RequireProjectAccounting(read,tx)!=actor)throw new UnauthorizedAccessException();
  if(ct.IsCancellationRequested)return new("Cancelled");
  if(ReadProfile(read,tx,actor)?.Revision!=profile.Revision||ReadMarker(read,tx)!=marker)return new("ProfileOrMarkerChanged");
  var current=ProjectRow(read,tx,project);
  if(current.Client!=client||current.Number!=number||ScopeBusiness(read,tx,actor,profile.Revision)!=business||LinkedProjectCustomer(read,tx,actor,profile.Revision,client)!=customer)return new("ProjectOrCustomerLinkChanged");
  return ProjectAccountingAttribution.Select(number,customer.Value,observation);
 }
}
