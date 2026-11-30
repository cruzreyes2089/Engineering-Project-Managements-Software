using PracticeManager.Core;
namespace PracticeManager.Persistence;

// Production entry is reachable only through the verified installed release
// capability. No caller-supplied profile and no fallback to DEV or acceptance.
public static class InstalledPracticeStartup
{
 public sealed record State(bool NeedsSetup,LocalPractice? Service,string Projects,string Backups);
 static bool Exists(string path)
 {
  try{_=File.GetAttributes(path);return true;}
  catch(FileNotFoundException){return false;}
  catch(DirectoryNotFoundException){return false;}
 }
 public static State Open(InstalledReleaseAuthorization authorization)
 {
  authorization.VerifyLive();
  var profile=authorization.Profile;
  var data=Path.Combine(profile,"CRC Practice Manager DATA");
  var control=Path.Combine(profile,"CRC Practice Manager WORKSPACE");
  var projects=Path.Combine(profile,"CRC Practice Manager Projects");
  var backups=Path.Combine(profile,"CRC Practice Manager Backups");
  if(!Exists(data)&&!Exists(control))return new(true,null,projects,backups);
  var opened=ProductionWorkspaceStartupCandidate.ReopenAuthorizedInstalled(profile,authorization.Reviewed);
  return new(false,opened.Service,projects,backups);
 }
 // Create only a new dedicated child of an explicitly selected existing
 // local parent, or use the proposed fixed defaults. Never alter an ACL
 // or adopt an existing populated folder. Verify both choices before writes.
 public static string ReviewInitialAdministrativeDirectory(InstalledReleaseAuthorization authorization,string projects,string administration,string backups)
 {
  authorization.VerifyLive();var profile=authorization.Profile;
  var engineering=LocalStoragePath.Normalize(projects);var recovery=LocalStoragePath.Normalize(backups);
  var admin=ProductionStorageBoundary.ReviewProposedProjectDirectory(profile,administration,recovery).ProjectRoot;
  if(ProjectFolderPolicy.Overlaps(engineering,admin))throw new ArgumentException("Administrative and project locations must be separate.");
  if(Exists(admin)&&(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(admin)||Directory.EnumerateFileSystemEntries(admin).Any()))throw new ArgumentException("Choose a new dedicated administrative folder or an empty protected one.");
  return admin;
 }
 public static LocalPractice Create(InstalledReleaseAuthorization authorization,string projects,string backups)
 {
  authorization.VerifyLive();
  var profile=authorization.Profile;
  if(!Open(authorization).NeedsSetup)throw new ArgumentException("Existing practice cannot be replaced.");
  projects=LocalStoragePath.Normalize(projects);backups=LocalStoragePath.Normalize(backups);
  var protectedRoots=new[]{"Programs","CRC Practice Manager DATA","CRC Practice Manager WORKSPACE","CRC Practice Manager DEV","CRC Practice Manager ACCEPTANCE","CRC Practice Manager BUDGET ACCEPTANCE","CRC Practice Manager DOCUMENT ACCEPTANCE","CRC Practice Manager INTEGRATED ACCEPTANCE","CRC Practice Manager CONFIGURED ACCEPTANCE 54","CRC Practice Manager PRODUCTION ACCEPTANCE","CRC Practice Manager WORKSPACE ACCEPTANCE","CRC Practice Manager INSTALL STAGING","CRC Practice Manager INSTALL HISTORY"};
  if(ProjectFolderPolicy.Overlaps(projects,backups)||protectedRoots.Any(name=>ProjectFolderPolicy.Overlaps(Path.Combine(profile,name),projects)||ProjectFolderPolicy.Overlaps(Path.Combine(profile,name),backups)))
   throw new ArgumentException("Choose separate dedicated project and backup folders outside program and workspace locations.");
  void Preflight(string path)
  {
   LocalStoragePath.DirectoryPath(Path.GetDirectoryName(path)??throw new ArgumentException("Choose a dedicated folder."));
   if(Exists(path)&&(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(path)||Directory.EnumerateFileSystemEntries(path).Any()))
    throw new ArgumentException("Choose a new dedicated folder or an empty protected folder.");
  }
  Preflight(projects);Preflight(backups);
  WorkspaceConfidentiality.EnsureWorkspaceDirectory(projects);
  WorkspaceConfidentiality.EnsureWorkspaceDirectory(backups);
  return ProductionWorkspaceStartupCandidate.CreateNew(profile,projects,backups,authorization.Reviewed).Service;
 }
}
