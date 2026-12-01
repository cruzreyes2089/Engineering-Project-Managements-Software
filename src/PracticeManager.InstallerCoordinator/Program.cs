using PracticeManager.Core;
using PracticeManager.Persistence;
internal static class Program
{
 [STAThread]
 static int Main(string[] args)=>InstallerCoordinatorCandidate.Run(args,InstallerUpgradeWorkspaceReview.Acquire,InstallerUpgradeWorkspaceReview.AcquireSchema53,ProductionWorkspaceStartupCandidate.AcquireSameSchema54Update);
}
