using System.Globalization;
namespace PracticeManager.Core;

// Production path policy, not an authorization or filesystem writer.
// The future project setup operation must supply the immutable project number
// from its authorized current database transaction, not a user-entered path.
public static class ProductionProjectFolderPolicy
{
 public static string RelativeProjectDirectory(string projectNumber,bool byYear)
 {
  // Historical PRJ numbers remain valid; new records use YY-NNNN.
  bool legacy=!string.IsNullOrEmpty(projectNumber)&&projectNumber.StartsWith("PRJ-",StringComparison.Ordinal)&&
    long.TryParse(projectNumber.AsSpan(4),NumberStyles.None,CultureInfo.InvariantCulture,out var n)&&
    n>0&&n!=long.MaxValue&&projectNumber=="PRJ-"+n.ToString("D6",CultureInfo.InvariantCulture);
  bool annual=projectNumber is {Length:7}&&projectNumber[2]=='-'&&
    projectNumber.Take(2).All(char.IsAsciiDigit)&&projectNumber.Skip(3).All(char.IsAsciiDigit)&&
    projectNumber.AsSpan(3).SequenceEqual("0000".AsSpan())==false;
  if(!legacy&&!annual)
   throw new ArgumentException("Use the current assigned project number.");
  // Annual numbering is explicitly limited to 2000–2099 by the numbering policy.
  return byYear&&annual?("20"+projectNumber[..2]+"/"+projectNumber):projectNumber;
 }
 public static string ResolveProjectDirectory(ProductionStorageBoundary layout,string projectNumber,bool byYear=false)
 {
  var relative=RelativeProjectDirectory(projectNumber,byYear);
  var root=ProjectFolderPolicy.ReviewRoot(layout.ProjectRoot,layout.DatabasePath);
  if(!OperatingSystem.IsWindows()||!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(root))
   throw new ArgumentException("Project root permissions require review.");
  var target=ProjectFolderPolicy.ResolveReference(root,relative);
  if(relative.Contains('/'))InspectDirectoryIfPresent(Path.GetDirectoryName(target)!);
  return target;
 }
 public static IReadOnlyList<string> ResolveTemplateDirectories(ProductionStorageBoundary layout,string projectNumber,IReadOnlyList<ProjectFolderTemplateItem> template,bool byYear=false)
 {
  var target=ResolveProjectDirectory(layout,projectNumber,byYear);
  var names=ProjectFolderTemplate.Preview(template);
  // Review all existing directories before any future writer is allowed to
  // create missing entries. A file/reparse collision is never adopted.
  InspectDirectoryIfPresent(target);
  var children=names.Select(name=>ProjectFolderPolicy.ResolveReference(target,name)).ToArray();
  foreach(var child in children)InspectDirectoryIfPresent(child);
  return Array.AsReadOnly(children);
 }
 static void InspectDirectoryIfPresent(string path)
 {
  try{_=File.GetAttributes(path);}
  catch(FileNotFoundException){return;}
  catch(DirectoryNotFoundException){return;}
  _=LocalStoragePath.DirectoryPath(path);
  if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(path))
   throw new ArgumentException("Existing project folder permissions require review; no permissions changed.");
 }
}
