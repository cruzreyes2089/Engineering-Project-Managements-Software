namespace PracticeManager.Core;

// Suggestions, not mandatory tasks or automatic authorizations.
public static class PlanningSuggestions
{
 public static IReadOnlyList<string> Phases{get;}=Array.AsReadOnly(new[]{
  "Project initiation","Preliminary design","Design development","Construction documents","QA/QC","Permitting","Construction administration","Project closeout"
 });
 public static IReadOnlyList<string> Activities{get;}=Array.AsReadOnly(new[]{
  "Project coordination","Site visit","Document review","Field measurements","Preliminary design","Feasibility review",
  "Architectural design","Structural design","Engineering calculations","Architectural drafting","Structural drafting","Detailing","Specifications",
  "Drawing review","Calculation review","QA/QC","Permit submission","Plancheck comment responses","Revisions",
  "RFI responses","Submittal review","Site observation","Final documentation","Record archiving"
 });
}
