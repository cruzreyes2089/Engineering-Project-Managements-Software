using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

// Explicit fresh synthetic acceptance only. No user-selected source database,
// production identity, installer activation, or fallback to DEV.
public sealed partial class LocalPractice
{
 public static LocalPractice OpenIntegratedAcceptance(string localAppData,string sessionId,bool create)
 {
  var profile=LocalStoragePath.DirectoryPath(localAppData);
  // The resolver owns session creation. The caller must pass an exact,
  // reserved session; create never adopts an existing database.
  if(!Guid.TryParseExact(sessionId,"N",out var id)||id==Guid.Empty||id.ToString("N")!=sessionId)throw new ArgumentException("Exact acceptance ID required.");
  DevelopmentWorkspace workspace;
  if(create)
  {
   var root=Path.Combine(profile,"CRC Practice Manager INTEGRATED ACCEPTANCE");
   var folder=LocalStoragePath.DirectoryPath(Path.Combine(root,sessionId));
   if(!OperatingSystem.IsWindows()||!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(root)||!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(folder))throw new ArgumentException("Protected acceptance session required.");
   var marker=LocalStoragePath.FilePath(Path.Combine(folder,"integrated-acceptance-session.txt"),mustExist:true,rejectSidecars:true);
   using(var stream=new FileStream(marker,FileMode.Open,FileAccess.Read,FileShare.Read))
   {
    if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(marker)||stream.Length!=32)throw new ArgumentException("Acceptance marker requires review.");
    var bytes=new byte[32];stream.ReadExactly(bytes);if(System.Text.Encoding.ASCII.GetString(bytes)!=sessionId)throw new ArgumentException("Acceptance marker mismatch.");
   }
   var path=LocalStoragePath.FilePath(Path.Combine(folder,"practice-integrated-acceptance.db"),mustExist:false,mustBeNew:true,rejectSidecars:true);
   using(var reserve=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
   InitializeReservedProductionFixture(path);
   using(var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadWrite,ForeignKeys=true,Pooling=false}.ToString()))
   {
    c.Open();Exec(c,null,"PRAGMA trusted_schema=OFF");
    using(var t=c.BeginTransaction(deferred:false)){_=DirectWorkTargetMigrationCandidate.Apply(c,t,freshEmpty:true);t.Commit();}
    DirectWorkLedgerMigrationCandidate.Apply(c);ProposalIntakeMigrationCandidate.Apply(c);DirectExpenseMigrationCandidate.Apply(c);
   }
  }
  workspace=DevelopmentWorkspace.Resolve(profile,new[]{"--integrated-acceptance-session",sessionId});
  return new LocalPractice(profile,workspace);
 }
 private LocalPractice(string profile,DevelopmentWorkspace workspace)
 {
  if(!workspace.IsIntegratedAcceptance||!OperatingSystem.IsWindows())throw new ArgumentException("Integrated acceptance session required.");
  integratedProfile=profile;integratedWorkspace=workspace;
  connectionString=new SqliteConnectionStringBuilder{DataSource=workspace.DatabasePath,Mode=SqliteOpenMode.ReadWrite,ForeignKeys=true,Pooling=false,DefaultTimeout=10}.ToString();
  using var c=Open();using var t=c.BeginTransaction(deferred:true);
  DirectExpenseMigrationCandidate.Verify(c,t);
  ProposalIntakeMigrationCandidate.Verify(c,t,0,true);
  _=HasFirmComplianceCandidate(c,t);
 }
}
