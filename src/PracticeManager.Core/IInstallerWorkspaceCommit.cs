namespace PracticeManager.Core;

// Invoked only while the existing exclusive program lease and registration
// pending marker remain held. Dispose never commits or rolls back implicitly.
internal interface IInstallerWorkspaceCommit:IDisposable
{
 void PromoteAndVerify();
}
