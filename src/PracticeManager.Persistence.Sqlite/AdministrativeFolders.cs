using System.Text;
using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;

public sealed partial class LocalPractice
{
 const string AdminRootPrefix="AdministrativeStorageRoot:";
 const string AdminPlacementPrefix="AdministrativeFolderPlacement:";
 const string AdminCompleted="AdministrativeFolderCompleted";
 const string AdminFlatPlacement="AdministrativeFolderFlatLayoutV2";
 const string AdminProposalOwned="AdministrativeFolderProposalOwnedV3";
 static IReadOnlyList<string> AdministrativeRootHistory(SqliteConnection c,SqliteTransaction t)
 {
  using var q=Command(c,t,"SELECT action FROM audit_events WHERE entity='Firm' AND entity_id=1 AND action LIKE 'AdministrativeStorageRoot:%' ORDER BY id");
  using var rows=q.ExecuteReader();var roots=new List<string>();
  while(rows.Read()){if(roots.Count>=1000)throw new ArgumentException("Administrative storage history requires review.");var root=rows.GetString(0)[AdminRootPrefix.Length..];if(string.IsNullOrWhiteSpace(root))throw new ArgumentException("Invalid administrative root history.");roots.Add(root);}
  return roots.AsReadOnly();
 }
 public ConfiguredFolderPreferences SaveAdministrativeFolderSettings(int expectedRevision,string proposed,bool automatic)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);
  return SaveAdministrativeFolderSettingsCore(c,t,actor,expectedRevision,proposed,automatic);
 }
 // First-run setup and authenticated settings share the same location checks.
 // PublishWorkflowPreferences commits the transaction, including bootstrap.
 ConfiguredFolderPreferences SaveAdministrativeFolderSettingsCore(SqliteConnection c,SqliteTransaction t,long actor,int expectedRevision,string proposed,bool automatic)
 {
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException("Configured workspace required.");
  var prior=LoadFolderPreferences(c,t);
  if(prior.Revision!=expectedRevision||prior.Revision>=MaxWorkflowPreferenceRevisions)throw new ArgumentException("Company settings changed. Reload.");
  var root=ProductionStorageBoundary.ReviewProposedProjectDirectory(Path.GetDirectoryName(layout.DataRoot)!,proposed,layout.BackupRoot).ProjectRoot;
  RequireAcceptanceStorageRoot(root);
  if(EngineeringRootHistory(c,t).Concat(BackupRootHistory(c,t)).Any(x=>ProjectFolderPolicy.Overlaps(x,root)))throw new ArgumentException("Administrative storage overlaps an engineering root.");
  var history=AdministrativeRootHistory(c,t);
  if(prior.AdministrativeRoot!=null&&(history.Count==0||history[^1]!=prior.AdministrativeRoot))throw new ArgumentException("Administrative root history requires review.");
  if(!string.Equals(prior.AdministrativeRoot,root,StringComparison.OrdinalIgnoreCase))
  {
   if(history.Any(x=>ProjectFolderPolicy.Overlaps(x,root))||Directory.Exists(root)&&Directory.EnumerateFileSystemEntries(root).Any())
    throw new ArgumentException("Choose a separate empty administrative root. Previously assigned folders remain in place.");
   if(!Directory.Exists(root))WorkspaceConfidentiality.EnsureWorkspaceDirectory(root);
   root=AdministrativeFolderPolicy.ReviewRoot(layout,root);
   if(Directory.EnumerateFileSystemEntries(root).Any())throw new ArgumentException("New administrative directory is not empty.");
   Audit(c,t,actor,AdminRootPrefix+root,"Firm",1);
  }
  else root=AdministrativeFolderPolicy.ReviewRoot(layout,prior.AdministrativeRoot!);
  return PublishWorkflowPreferences(c,t,actor,prior with{Revision=prior.Revision+1,AdministrativeRoot=root,AutomaticAdministrativeFolders=automatic});
 }
 string AdministrativeRecordNumber(SqliteConnection c,SqliteTransaction t,string kind,long id)
 {
  RequireAdministration(c,t);Require(c,t,"Clients.View");
  if(kind=="Proposal"){Require(c,t,"Engagements.View");return Scalar(c,t,"SELECT proposal_no FROM proposals WHERE id=$i",("$i",id)) as string??throw new ArgumentException("Select an existing proposal.");}
  if(kind=="Project"){RequireProjectView(c,t);return ProjectRow(c,t,id).Number;}
  throw new ArgumentException("Unknown administrative record type.");
 }
 string? ReadAdminPlacement(SqliteConnection c,SqliteTransaction t,string kind,long id)
 {
  using var q=Command(c,t,"SELECT action FROM audit_events WHERE entity=$e AND entity_id=$i AND action LIKE 'AdministrativeFolderPlacement:%' ORDER BY id",("$e",kind),("$i",id));
  using var rows=q.ExecuteReader();if(!rows.Read())return null;var root=rows.GetString(0)[AdminPlacementPrefix.Length..];if(rows.Read())throw new ArgumentException("Administrative folder placement history requires review.");return root;
 }
 (string Kind,long Id,string Number) AdministrativeOwner(SqliteConnection c,SqliteTransaction t,string kind,long id)
 {
  var number=AdministrativeRecordNumber(c,t,kind,id);
  if(kind=="Proposal")return(kind,id,number);
  // Retain any already recorded historical project-specific placement.
  // A new award never acquires its own administrative binding.
  if(ReadAdminPlacement(c,t,kind,id)!=null)return(kind,id,number);
  var proposal=Scalar(c,t,"SELECT e.proposal_id FROM projects p JOIN engagements e ON e.id=p.engagement_id WHERE p.id=$p",("$p",id)) as long? ?? throw new ArgumentException("Original proposal relationship unavailable.");
  return("Proposal",proposal,AdministrativeRecordNumber(c,t,"Proposal",proposal));
 }
 static bool IsProposalOwnedAdminLayout(SqliteConnection c,SqliteTransaction t,string kind,long id)
 {
  var count=Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM audit_events WHERE entity=$e AND entity_id=$i AND action=$a",("$e",kind),("$i",id),("$a",AdminProposalOwned)));
  if(count>1||count==1&&kind!="Proposal")throw new ArgumentException("Administrative layout history requires review.");
  return count==1;
 }
 static bool UsesLegacyAdminLayout(SqliteConnection c,SqliteTransaction t,string kind,long id)
 {
  var count=Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM audit_events WHERE entity=$e AND entity_id=$i AND action=$a",("$e",kind),("$i",id),("$a",AdminFlatPlacement)));
  if(count>1)throw new ArgumentException("Administrative layout history requires review.");
  return count==0;
 }
 static bool AdminExists(string path)
 {
  try{_=File.GetAttributes(path);return true;}catch(FileNotFoundException){return false;}catch(DirectoryNotFoundException){return false;}
 }
 static void VerifyAdminDirectory(string path)
 {
  _=LocalStoragePath.DirectoryPath(path);
  if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(path))throw new ArgumentException("Administrative folder permissions require review.");
 }
 static void VerifyAdminMarker(string directory,byte[] expected)
 {
  VerifyAdminDirectory(directory);
  var path=LocalStoragePath.FilePath(Path.Combine(directory,".crc-administration-identity"),mustExist:true,rejectSidecars:true);
  if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(path))throw new ArgumentException("Administrative marker permissions require review.");
  using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
  if(stream.Length!=expected.Length)throw new ArgumentException("Administrative folder identity requires review.");
  var bytes=new byte[expected.Length];stream.ReadExactly(bytes);
  if(!bytes.SequenceEqual(expected))throw new ArgumentException("Administrative folder identity requires review.");
 }
 // Only look at the assigned parent. The number is a lookup key, while the
 // separate administrative marker proves which proposal/project owns the folder.
 static string? FindAdministrativeNumber(string root,string relative,string number)
 {
  var canonical=ProjectFolderPolicy.ResolveReference(root,relative);
  var parent=Path.GetDirectoryName(canonical)!;
  if(!AdminExists(parent))return null;
  VerifyAdminDirectory(parent);
  var matches=Directory.EnumerateFileSystemEntries(parent,number+"*")
   .Where(p=>Path.GetFileName(p)==number||(number.Length==7&&Path.GetFileName(p).StartsWith(number+" - ",StringComparison.Ordinal)))
   .Take(2).ToArray();
  if(matches.Length>1)throw new ArgumentException("Multiple administrative folders or files share this number. Resolve the duplicate before continuing.");
  if(matches.Length==0)return null;
  var name=Path.GetFileName(matches[0]);
  _=ProductionProjectFolderPolicy.ValidateBoundRelativeDirectory(number,false,name);
  return ProjectFolderPolicy.ResolveReference(root,Path.GetRelativePath(root,matches[0]).Replace('\\','/'));
 }
 string? ResolveAdministrativeFolder(SqliteConnection c,SqliteTransaction t,string kind,long id,string number,string? root,bool create)
 {
  if(root==null)return null;
  var layout=productionFixtureLayout??throw new UnauthorizedAccessException();
  var history=AdministrativeRootHistory(c,t);
  if(!history.Contains(root,StringComparer.Ordinal))throw new ArgumentException("Unapproved administrative storage root.");
  if(AdministrativeFolderPolicy.ReviewRoot(layout,root)!=root)throw new ArgumentException("Administrative storage root changed.");
  var legacyLayout=UsesLegacyAdminLayout(c,t,kind,id);
  var proposalOwned=IsProposalOwnedAdminLayout(c,t,kind,id);
  var relative=AdministrativeFolderPolicy.RelativeDirectory(kind,number,legacyLayout,proposalOwned);
  var existing=FindAdministrativeNumber(root,relative,number);
  var target=existing??ProjectFolderPolicy.ResolveReference(root,relative);
  var marker=Encoding.UTF8.GetBytes("CRC-ADMIN-V1:"+productionFixtureIdentity+":"+kind+":"+id.ToString(System.Globalization.CultureInfo.InvariantCulture)+":"+number);
  var completed=Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM audit_events WHERE entity=$e AND entity_id=$i AND action=$a",("$e",kind),("$i",id),("$a",AdminCompleted)))>0;
  if(existing!=null)VerifyAdminMarker(target,marker);
  else if(completed)throw new ArgumentException("Established administrative folder is unavailable. Reconcile its location before retrying.");
  else if(!create)return null;
  else
  {
   // New installed folders start with number and project address. Existing
   // folders keep their current user-edited description, including no suffix.
   if(IsReleaseBoundSchema54&&proposalOwned)
   {
    var address=Scalar(c,t,"SELECT site FROM proposals WHERE id=$i",("$i",id)) as string;
    relative=relative[..(relative.LastIndexOf('/')+1)]+ProductionProjectFolderPolicy.NamedRelativeProjectDirectory(number,false,address);
    target=ProjectFolderPolicy.ResolveReference(root,relative);
   }
   var current=root;
   foreach(var part in relative.Split('/').SkipLast(1))
   {current=ProjectFolderPolicy.ResolveReference(current,part);if(!AdminExists(current))WorkspaceConfidentiality.EnsureWorkspaceDirectory(current);VerifyAdminDirectory(current);}
   if(FindAdministrativeNumber(root,AdministrativeFolderPolicy.RelativeDirectory(kind,number,legacyLayout,proposalOwned),number)!=null||AdminExists(target))throw new ArgumentException("Administrative folder appeared; review before retrying.");
   WorkspaceConfidentiality.EnsureWorkspaceDirectory(target);VerifyAdminDirectory(target);
   if(Directory.EnumerateFileSystemEntries(target).Any())throw new ArgumentException("New administrative folder is not empty.");
   var path=LocalStoragePath.FilePath(Path.Combine(target,".crc-administration-identity"),mustExist:false,mustBeNew:true,rejectSidecars:true);
   using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){stream.Write(marker);stream.Flush(true);}
   VerifyAdminMarker(target,marker);
  }
  if(create&&(kind=="Project"||proposalOwned))
  {
   var children=(legacyLayout&&!proposalOwned?AdministrativeFolderPolicy.LegacyProjectSubfolders:AdministrativeFolderPolicy.ProjectSubfolders).Select(x=>ProjectFolderPolicy.ResolveReference(target,x)).ToArray();
   foreach(var child in children)if(AdminExists(child))VerifyAdminDirectory(child);
   foreach(var child in children){VerifyAdminMarker(target,marker);if(!AdminExists(child))WorkspaceConfidentiality.EnsureWorkspaceDirectory(child);VerifyAdminDirectory(child);}
  }
  VerifyAdminMarker(target,marker);return target;
 }
 public string? ReadAdministrativeFolder(string kind,long id)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);
  var owner=AdministrativeOwner(c,t,kind,id);
  return ResolveAdministrativeFolder(c,t,owner.Kind,owner.Id,owner.Number,ReadAdminPlacement(c,t,owner.Kind,owner.Id),false);
 }
 // Called after the proposal/project transaction commits. No documents are
 // exported, moved or overwritten. Failure never rolls back the engagement.
 public string? ProvisionAdministrativeFolder(string kind,long id,bool automatic=false)
 {
  var generation=sessionGeneration;string number;string root;long actor;var requestedKind=kind;var requestedId=id;
  using(var c=Open())using(var t=c.BeginTransaction(deferred:false))
  {
   actor=RequireAdministration(c,t);var owner=AdministrativeOwner(c,t,kind,id);kind=owner.Kind;id=owner.Id;number=owner.Number;
   var settings=LoadFolderPreferences(c,t);
   if(automatic&&!settings.AutomaticAdministrativeFolders)return null;
   var bound=ReadAdminPlacement(c,t,kind,id);
   var selected=bound??settings.AdministrativeRoot;
   if(selected==null){if(automatic)return null;throw new ArgumentException("Configure an administrative folder in company settings first.");}
   root=selected;
   var layout=productionFixtureLayout??throw new UnauthorizedAccessException();
   if(!AdministrativeRootHistory(c,t).Contains(root,StringComparer.Ordinal)||AdministrativeFolderPolicy.ReviewRoot(layout,root)!=root)throw new ArgumentException("Administrative root requires review.");
   if(bound==null)
   {
    if(kind!="Proposal")throw new ArgumentException("New administrative placement must belong to the original proposal.");
    var candidates=new[]{AdministrativeFolderPolicy.RelativeDirectory(kind,number,proposalOwned:true),AdministrativeFolderPolicy.RelativeDirectory(kind,number,true),AdministrativeFolderPolicy.RelativeDirectory("Project",number,true)};
    if(candidates.Any(relative=>FindAdministrativeNumber(root,relative,number)!=null))throw new ArgumentException("Unregistered administrative folder already exists. Review before adopting any contents.");
    Audit(c,t,actor,AdminPlacementPrefix+root,kind,id);
    Audit(c,t,actor,AdminProposalOwned,kind,id);
   }
   t.Commit();
  }
  using var db=Open();using var tx=db.BeginTransaction(deferred:false);
  if(sessionGeneration!=generation||RequireAdministration(db,tx)!=actor||AdministrativeOwner(db,tx,requestedKind,requestedId)!=(kind,id,number)||ReadAdminPlacement(db,tx,kind,id)!=root)
   throw new UnauthorizedAccessException("Administrative authorization or placement changed.");
  var path=ResolveAdministrativeFolder(db,tx,kind,id,number,root,true);
  if(sessionGeneration!=generation||RequireAdministration(db,tx)!=actor)throw new UnauthorizedAccessException("Administrative folder outcome requires review.");
  Audit(db,tx,actor,AdminCompleted,kind,id);tx.Commit();return path;
 }
}
