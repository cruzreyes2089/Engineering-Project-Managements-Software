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
 // Freeze the address-derived component in the project placement record before creating files.
 // Windows-invalid characters become spaces; the project number remains the unique identifier.
 public static string NamedRelativeProjectDirectory(string projectNumber,bool byYear,string? address)
 {
  var relative=RelativeProjectDirectory(projectNumber,byYear);
  if(!System.Text.RegularExpressions.Regex.IsMatch(projectNumber,@"\A[0-9]{2}-[0-9]{4}\z"))return relative;
  var clean=new string((address??"").Select(c=>char.IsControl(c)||"<>:\"/\\|?*".Contains(c)?' ':c).ToArray());
  clean=System.Text.RegularExpressions.Regex.Replace(clean,@"\s+"," ").Trim().TrimEnd('.',' ');
  if(clean.Length>80)clean=clean[..80].TrimEnd('.',' ');
  if(clean.Length>0&&char.IsHighSurrogate(clean[^1]))clean=clean[..^1].TrimEnd('.',' ');
  return relative+" - "+(clean.Length==0?"Address pending":clean);
 }
 public static string ValidateBoundRelativeDirectory(string projectNumber,bool byYear,string relative)
 {
  var plain=RelativeProjectDirectory(projectNumber,byYear);
  if(relative==plain)return relative;
  var prefix=plain+" - ";
  // The original number is immutable; a user may edit the descriptive suffix.
  // Validate it as a single ordinary Windows path component, not as an address
  // that must match the application's original sanitization/truncation rules.
  if(!System.Text.RegularExpressions.Regex.IsMatch(projectNumber,@"\A[0-9]{2}-[0-9]{4}\z")||
     relative.Length>240||!relative.StartsWith(prefix,StringComparison.Ordinal))
   throw new ArgumentException("Invalid project folder placement.");
  var suffix=relative[prefix.Length..];
  if(string.IsNullOrWhiteSpace(suffix)||suffix.EndsWith('.')||suffix.EndsWith(' ')||
     suffix.Any(c=>char.IsControl(c)||"<>:\"/\\|?*".Contains(c)))
   throw new ArgumentException("Invalid project folder description.");
  return relative;
 }
 public static string ResolveProjectDirectory(ProductionStorageBoundary layout,string projectNumber,bool byYear=false,string? boundRelative=null)
 {
  var relative=boundRelative==null?RelativeProjectDirectory(projectNumber,byYear):ValidateBoundRelativeDirectory(projectNumber,byYear,boundRelative);
  var root=ProjectFolderPolicy.ReviewRoot(layout.ProjectRoot,layout.DatabasePath);
  if(!OperatingSystem.IsWindows()||!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(root))
   throw new ArgumentException("Project root permissions require review.");
  var target=ProjectFolderPolicy.ResolveReference(root,relative);
  if(relative.Contains('/'))InspectDirectoryIfPresent(Path.GetDirectoryName(target)!);
  return target;
 }
 public static IReadOnlyList<string> ResolveTemplateDirectories(ProductionStorageBoundary layout,string projectNumber,IReadOnlyList<ProjectFolderTemplateItem> template,bool byYear=false,string? boundRelative=null)
 {
  var target=ResolveProjectDirectory(layout,projectNumber,byYear,boundRelative);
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
