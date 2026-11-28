using PracticeManager.Core;
namespace PracticeManager.Persistence;

// Explicit synthetic setup/reopen only. All available roots are generated
// under a new private acceptance session; no arbitrary data path is accepted.
public static class WorkspaceSetupAcceptance
{
 const string RootName="CRC Practice Manager WORKSPACE ACCEPTANCE";
 public sealed record Prepared(string SessionId,string[] Projects,string[] Backups);
 static string Root(string localAppData)=>Path.Combine(LocalStoragePath.DirectoryPath(localAppData),RootName);
 static string Session(string localAppData,string id)
 {
  if(!Guid.TryParseExact(id,"N",out var parsed)||parsed==Guid.Empty||parsed.ToString("N")!=id)
   throw new ArgumentException("Exact acceptance session identity required.");
  var root=LocalStoragePath.DirectoryPath(Root(localAppData));
  var session=LocalStoragePath.DirectoryPath(Path.Combine(root,id));
  if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(root)||!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(session))
   throw new ArgumentException("Acceptance permissions require review.");
  return session;
 }
 static Prepared Choices(string session,string id)=>new(id,
  new[]{Path.Combine(session,"projects-a"),Path.Combine(session,"projects-b")},
  new[]{Path.Combine(session,"backups-a"),Path.Combine(session,"backups-b")});
 public static Prepared Prepare(string localAppData)
 {
  if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Windows acceptance required.");
  var root=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Root(localAppData));
  if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(root))throw new ArgumentException("Acceptance root permissions require review.");
  var id=Guid.NewGuid().ToString("N");
  var session=Path.Combine(root,id);
  if(Directory.Exists(session)||File.Exists(session))throw new ArgumentException("Acceptance session collision.");
  WorkspaceConfidentiality.EnsureWorkspaceDirectory(session);
  if(Directory.EnumerateFileSystemEntries(Session(localAppData,id)).Any())throw new ArgumentException("Acceptance session is not empty.");
  var choices=Choices(session,id);
  foreach(var path in choices.Projects.Concat(choices.Backups))
   WorkspaceConfidentiality.EnsureWorkspaceDirectory(path);
  return choices;
 }
 public static ProductionAcceptanceSession Complete(string localAppData,string id,string projects,string backups)
 {
  var session=Session(localAppData,id);
  var choices=Choices(session,id);
  if(!choices.Projects.Contains(projects,StringComparer.Ordinal)||!choices.Backups.Contains(backups,StringComparer.Ordinal))
   throw new ArgumentException("Choose only the prepared synthetic project and backup folders.");
  var opened=ProductionWorkspaceStartupCandidate.CreateNew(session,projects,backups);
  return new(id,opened.Service);
 }
 public static ProductionAcceptanceSession Reopen(string localAppData,string id)
 {
  var session=Session(localAppData,id);
  var choices=Choices(session,id);
  var opened=ProductionWorkspaceStartupCandidate.Reopen(session,layout=>{
   if(!choices.Projects.Contains(layout.ProjectRoot,StringComparer.Ordinal)||!choices.Backups.Contains(layout.BackupRoot,StringComparer.Ordinal))
    throw new ArgumentException("Synthetic workspace storage locations changed.");
  });
  return new(id,opened.Service);
 }
}
