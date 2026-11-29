namespace PracticeManager.Core;

// Administrative files and engineering files never share a storage root.
// New administrative records belong exclusively to proposals. Historical
// separate project placements remain readable, never created for new records.
public static class AdministrativeFolderPolicy
{
 public static IReadOnlyList<string> ProjectSubfolders{get;}=Array.AsReadOnly(new[]{"Proposals","Signed Contracts","Issued Invoices","Change Orders"});
 public static IReadOnlyList<string> LegacyProjectSubfolders{get;}=Array.AsReadOnly(new[]{"Proposals","Contracts","Invoices","Change Orders"});
 public static string RelativeDirectory(string kind,string number,bool legacyLayout=false,bool proposalOwned=false)
 {
  if(kind is not ("Proposal" or "Project"))throw new ArgumentException("Unknown administrative record type.");
  var relative=ProductionProjectFolderPolicy.RelativeProjectDirectory(number,true);
  var parts=relative.Split('/');
  var year=parts.Length==2?parts[0]:"Legacy";
  if(proposalOwned){if(kind!="Proposal")throw new ArgumentException("Administrative ownership belongs to the proposal.");return year+"/"+number;}
  if(kind=="Proposal")return year+"/Proposals/"+number;
  return legacyLayout?year+"/Projects/"+number:year+"/"+number;
 }
 public static string ReviewRoot(ProductionStorageBoundary layout,string proposed)
 {
  // Reuse the established storage exclusions for program, data, test and backup roots.
  var reviewed=ProductionStorageBoundary.ReviewForDailyUse(Path.GetDirectoryName(layout.DataRoot)!,proposed,layout.BackupRoot);
  var root=ProjectFolderPolicy.ReviewRoot(reviewed.ProjectRoot,layout.DatabasePath);
  if(ProjectFolderPolicy.Overlaps(root,layout.ProjectRoot)||!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(root))
   throw new ArgumentException("Administrative storage must be separate from engineering projects and have restricted permissions.");
  return root;
 }
}
