using System.Text;
namespace PracticeManager.Core;

// Program selection only. No execution, schema authorization, signature
// verification, automatic rollback, installer registration or database access.
// Caller must independently authorize exact release and upgrade compatibility.
public static class InstalledVersionSelectionCandidate
{
 const string ActiveName="active-version.txt";
 const string IntentName="activation-pending.txt";
 const string RemovalIntent="uninstall-pending.txt";
 const string InstallIntent="install-pending.txt";
 const string ReinstallReady="reinstall-ready.json";
 static bool Exists(string path)
 {
  try{_=File.GetAttributes(path);return true;}
  catch(FileNotFoundException){return false;}
  catch(DirectoryNotFoundException){return false;}
 }
 static string Read(InstalledProgramBoundary boundary,string name)
 {
  var path=LocalStoragePath.FilePath(Path.Combine(boundary.ProgramRoot,name),mustExist:true,rejectSidecars:true);
  if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(path))throw new ArgumentException("Program selection permissions require review.");
  using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
  if(stream.Length!=64)throw new ArgumentException("Program selection record invalid.");
  var bytes=new byte[64];stream.ReadExactly(bytes);
  var digest=Encoding.ASCII.GetString(bytes);
  _=boundary.VersionDirectory(digest);
  return digest;
 }
 static void WriteNew(InstalledProgramBoundary boundary,string name,string value)
 {
  var path=LocalStoragePath.FilePath(Path.Combine(boundary.ProgramRoot,name),mustExist:false,mustBeNew:true,rejectSidecars:true);
  using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
  {stream.Write(Encoding.ASCII.GetBytes(value));stream.Flush(true);}
  if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(path))throw new ArgumentException("Program selection permissions require review.");
 }
 static void NoPending(InstalledProgramBoundary boundary)
 {
  if(Exists(Path.Combine(boundary.ProgramRoot,IntentName))||Exists(Path.Combine(boundary.ProgramRoot,RemovalIntent))||Exists(Path.Combine(boundary.ProgramRoot,InstallIntent))||Exists(Path.Combine(boundary.ProgramRoot,"registration-pending.txt")))
   throw new ArgumentException("Interrupted program selection requires review. No automatic rollback.");
 }
 static string? Current(InstalledProgramBoundary boundary)
  =>Exists(Path.Combine(boundary.ProgramRoot,ActiveName))?Read(boundary,ActiveName):null;
 // Hold the same lease for the entire installed application lifetime.
 // Refuse stale or relocated executables and interrupted install operations.
 public static IDisposable AcquireSelectedLaunchLease(InstalledProgramBoundary boundary,string executable)
 {
  var lease=boundary.AcquireExistingLease();
  try
  {
   NoPending(boundary);
   var current=Current(boundary)??throw new ArgumentException("No active program version.");
   var expected=Path.Combine(boundary.ReviewExistingVersion(current),"CRC.PracticeManager.exe");
   var actual=LocalStoragePath.FilePath(executable,mustExist:true,rejectSidecars:true);
   if(!string.Equals(actual,expected,StringComparison.OrdinalIgnoreCase))
    throw new ArgumentException("This program version is not the selected installed version.");
   InstalledPayloadVerification.Verify(boundary,current);
   return lease;
  }
  catch{lease.Dispose();throw;}
 }
 // Not wired to NSIS while release is held. Registers only the current
 // verified version; an interrupted registration prevents cooperative startup.
 [System.Runtime.Versioning.SupportedOSPlatform("windows")]
 internal static void RegisterReviewedInstallation(InstalledProgramBoundary boundary,string expectedVersion,string expectedUninstallerHash,Microsoft.Win32.RegistryKey parent,string shortcutDirectory)
 {
  using var lease=boundary.AcquireExistingLease();
  NoPending(boundary);
  if(Current(boundary)!=expectedVersion)throw new ArgumentException("Selected program changed.");
  _=boundary.VerifyInitializedLayout();
  InstalledPayloadVerification.Verify(boundary,expectedVersion);
  var receiptPath=LocalStoragePath.FilePath(Path.Combine(boundary.ProgramRoot,"registration-receipt.json"),mustExist:false,mustBeNew:true,rejectSidecars:true);
  using(var existing=parent.OpenSubKey(WindowsRegistrationCandidate.ProductKey,false))
   if(existing!=null)throw new ArgumentException("Existing Windows registration requires review.");
  _=LocalStoragePath.FilePath(Path.Combine(shortcutDirectory,WindowsRegistrationCandidate.ShortcutName),mustExist:false,mustBeNew:true,rejectSidecars:true);
  WriteNew(boundary,"registration-pending.txt",expectedVersion);
  RegisterUnderLease(boundary,expectedVersion,expectedUninstallerHash,parent,shortcutDirectory);
 }
 [System.Runtime.Versioning.SupportedOSPlatform("windows")]
 static void RegisterUnderLease(InstalledProgramBoundary boundary,string expectedVersion,string expectedUninstallerHash,Microsoft.Win32.RegistryKey parent,string shortcutDirectory,Action? beforeClear=null)
 {
  var receiptPath=LocalStoragePath.FilePath(ReceiptPath(boundary),mustExist:false,mustBeNew:true,rejectSidecars:true);
  var receipt=WindowsRegistrationCandidate.RegisterFresh(boundary,expectedVersion,expectedUninstallerHash,parent,shortcutDirectory);
  var raw=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(receipt);
  using(var stream=new FileStream(receiptPath,FileMode.CreateNew,FileAccess.Write,FileShare.None))
  {stream.Write(raw);stream.Flush(true);}
  if(ReadRegistration(boundary,expectedVersion)!=receipt)throw new ArgumentException("Registration receipt changed.");
  WindowsRegistrationCandidate.VerifyOwnedRegistration(boundary,parent,shortcutDirectory,receipt);
  if(Read(boundary,"registration-pending.txt")!=expectedVersion||Current(boundary)!=expectedVersion)
   throw new ArgumentException("Registration outcome requires review.");
  beforeClear?.Invoke();
  File.Delete(Path.Combine(boundary.ProgramRoot,"registration-pending.txt"));
 }
 // Fresh registered installation handoff. The caller supplies independently
 // reviewed payload and helper digests; no executable is invoked here.
 [System.Runtime.Versioning.SupportedOSPlatform("windows")]
 internal static InstalledProgramBoundary InstallFreshRegistered(string localAppData,string candidate,string extractedDirectory,
  byte[] inventoryBytes,string uninstallerSource,string expectedUninstallerHash,Microsoft.Win32.RegistryKey parent,string shortcutDirectory,
  InstalledReleaseAuthorization.LaunchRecord? launchRecord=null)
 {
  var profile=LocalStoragePath.DirectoryPath(localAppData);
  var source=LocalStoragePath.DirectoryPath(extractedDirectory);
  var helper=LocalStoragePath.FilePath(uninstallerSource,mustExist:true,rejectSidecars:true);
  var root=Path.Combine(profile,"Programs","CRC Practice Manager");
  if(ProjectFolderPolicy.Overlaps(source,root)||ProjectFolderPolicy.Overlaps(helper,root)||ProjectFolderPolicy.Overlaps(helper,source))
   throw new ArgumentException("Use separate reviewed extraction and uninstaller locations.");
  if(expectedUninstallerHash.Length!=64||expectedUninstallerHash.Any(c=>c is not (>= '0' and <= '9' or >= 'a' and <= 'f')))
   throw new ArgumentException("Exact uninstaller digest required.");
  var raw=inventoryBytes.ToArray();
  _=InstalledPayloadVerification.ReviewTree(source,raw,candidate);
  using(var existing=parent.OpenSubKey(WindowsRegistrationCandidate.ProductKey,false))
   if(existing!=null)throw new ArgumentException("Existing Windows registration requires review.");
  _=LocalStoragePath.FilePath(Path.Combine(shortcutDirectory,WindowsRegistrationCandidate.ShortcutName),mustExist:false,mustBeNew:true,rejectSidecars:true);
  using var input=new FileStream(helper,FileMode.Open,FileAccess.Read,FileShare.Read);
  if(input.Length is <=0 or >250L*1024*1024||
     Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input)).ToLowerInvariant()!=expectedUninstallerHash)
   throw new ArgumentException("Uninstaller content requires review.");
  input.Position=0;
  var boundary=InstalledProgramBoundary.InitializeNewInstallation(profile);
  using var lease=boundary.AcquireExistingLease();
  NoPending(boundary);
  if(Current(boundary)!=null)throw new ArgumentException("Existing selected program requires review.");
  WriteNew(boundary,"registration-pending.txt",candidate);
  var destination=LocalStoragePath.FilePath(Path.Combine(boundary.ProgramRoot,"CRC.Uninstall.exe"),mustExist:false,mustBeNew:true,rejectSidecars:true);
  using(var output=new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.None))
  {input.CopyTo(output);output.Flush(true);}
  if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(destination))throw new ArgumentException("Uninstaller permissions require review.");
  using(var verified=new FileStream(destination,FileMode.Open,FileAccess.Read,FileShare.Read))
   if(verified.Length!=input.Length||Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(verified)).ToLowerInvariant()!=expectedUninstallerHash)
    throw new ArgumentException("Staged uninstaller content requires review.");
  StageUnderLease(boundary,null,candidate,source,raw);
  // Normal installed startup requires the independent launch record.
  // Persist before registration and before releasing the interruption marker.
  launchRecord?.Persist(boundary,candidate);
  RegisterUnderLease(boundary,candidate,expectedUninstallerHash,parent,shortcutDirectory);
  return boundary;
 }
 static string ReceiptPath(InstalledProgramBoundary boundary)=>Path.Combine(boundary.ProgramRoot,"registration-receipt.json");
 static void RequireUnregistered(InstalledProgramBoundary boundary)
 {
  if(Exists(ReceiptPath(boundary))||Exists(Path.Combine(boundary.ProgramRoot,ReinstallReady)))throw new ArgumentException("Use the registered installation lifecycle.");
 }
 [System.Runtime.Versioning.SupportedOSPlatform("windows")]
 static WindowsRegistrationCandidate.Registration ReadRegistration(InstalledProgramBoundary boundary,string version)
 {
  var receipt=ReadReceiptFile(ReceiptPath(boundary));
  if(receipt.Version!=version||receipt.Identity!=boundary.VerifyInitializedLayout())throw new ArgumentException("Registration identity changed.");
  return receipt;
 }
 [System.Runtime.Versioning.SupportedOSPlatform("windows")]
 static WindowsRegistrationCandidate.Registration ReadReceiptFile(string file)
 {
  var path=LocalStoragePath.FilePath(file,mustExist:true,rejectSidecars:true);
  if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(path))throw new ArgumentException("Registration receipt requires review.");
  using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
  if(stream.Length is <=0 or >16384)throw new ArgumentException("Registration receipt requires review.");
  var bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);
  WindowsRegistrationCandidate.Registration receipt;
  try
  {
   receipt=System.Text.Json.JsonSerializer.Deserialize<WindowsRegistrationCandidate.Registration>(bytes)
    ??throw new ArgumentException("Registration receipt requires review.");
  }
  catch(System.Text.Json.JsonException ex){throw new ArgumentException("Registration receipt requires review.",ex);}
  // Only accept the exact format emitted by this version of the writer.
  // Extra or duplicate members, alternate encodings and ambiguous null fields
  // are not silently adopted. This is local consistency, not authentication.
  if(!bytes.SequenceEqual(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(receipt))||
   new[]{receipt.Identity,receipt.Version,receipt.ProgramRoot,receipt.Executable,receipt.Uninstaller,receipt.UninstallerHash,receipt.ShortcutHash}.Any(string.IsNullOrEmpty))
   throw new ArgumentException("Registration receipt requires review.");
  return receipt;
 }
 [System.Runtime.Versioning.SupportedOSPlatform("windows")]
 static void ArchiveRegistration(InstalledProgramBoundary boundary,WindowsRegistrationCandidate.Registration expected)
 {
  if(ReadRegistration(boundary,expected.Version)!=expected)throw new ArgumentException("Registration receipt changed.");
  var retained=LocalStoragePath.FilePath(Path.Combine(boundary.ProgramRoot,"registration-history-"+Guid.NewGuid().ToString("N")+".json"),mustExist:false,mustBeNew:true,rejectSidecars:true);
  File.Move(ReceiptPath(boundary),retained,false);
  if(ReadReceiptFile(retained)!=expected||Exists(ReceiptPath(boundary)))
   throw new ArgumentException("Registration history requires review.");
 }
 [System.Runtime.Versioning.SupportedOSPlatform("windows")]
 internal static void UpgradeRegisteredInstallation(InstalledProgramBoundary boundary,string expectedPrevious,string candidate,
  string extractedDirectory,byte[] inventoryBytes,Microsoft.Win32.RegistryKey parent,string shortcutDirectory)
  =>UpgradeRegisteredCore(boundary,expectedPrevious,candidate,extractedDirectory,inventoryBytes,parent,shortcutDirectory,null,null);

 // A new helper is optional only in this held backend; its exact approved
 // digest must originate in separately authenticated release evidence.
 [System.Runtime.Versioning.SupportedOSPlatform("windows")]
 internal static void UpgradeRegisteredWithReviewedHelper(InstalledProgramBoundary boundary,string expectedPrevious,string candidate,
  string extractedDirectory,byte[] inventoryBytes,Microsoft.Win32.RegistryKey parent,string shortcutDirectory,
  string newHelperSource,string newHelperHash)
 {
  if(string.IsNullOrEmpty(newHelperSource)||newHelperHash is not {Length:64}||
     newHelperHash.Any(c=>c is not (>= '0' and <= '9' or >= 'a' and <= 'f')))
   throw new ArgumentException("Exact replacement helper identity required.");
  UpgradeRegisteredCore(boundary,expectedPrevious,candidate,extractedDirectory,inventoryBytes,parent,shortcutDirectory,newHelperSource,newHelperHash);
 }
 [System.Runtime.Versioning.SupportedOSPlatform("windows")]
 internal static void UpgradeAuthorizedRegistered(InstalledProgramBoundary boundary,string expectedPrevious,string candidate,
  string extractedDirectory,byte[] inventoryBytes,Microsoft.Win32.RegistryKey parent,string shortcutDirectory,
  string verifiedHelperSource,InstalledReleaseAuthorization.LaunchRecord launchRecord,Func<IDisposable?> reviewWorkspace)
 {
  var prior=InstalledReleaseAuthorization.ReadInstalledBinding(boundary,expectedPrevious);
  var next=launchRecord.Reviewed.UninstallerSha256;
  var changed=prior.UninstallerSha256!=next;
  UpgradeRegisteredCore(boundary,expectedPrevious,candidate,extractedDirectory,inventoryBytes,parent,shortcutDirectory,
   changed?verifiedHelperSource:null,changed?next:null,launchRecord,reviewWorkspace);
 }
 static void ReviewHelperBytes(FileStream stream,string expected)
 {
  stream.Position=0;
  var length=stream.Length;
  if(length is <=0 or >250L*1024*1024||
     Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant()!=expected||stream.Length!=length)
   throw new ArgumentException("Uninstaller content requires review.");
  stream.Position=0;
 }
 [System.Runtime.Versioning.SupportedOSPlatform("windows")]
 static void UpgradeRegisteredCore(InstalledProgramBoundary boundary,string expectedPrevious,string candidate,
  string extractedDirectory,byte[] inventoryBytes,Microsoft.Win32.RegistryKey parent,string shortcutDirectory,
  string? newHelperSource,string? newHelperHash,
  InstalledReleaseAuthorization.LaunchRecord? launchRecord=null,
  Func<IDisposable?>? reviewWorkspace=null)
 {
  using var lease=boundary.AcquireExistingLease();
  NoPending(boundary);
  if(Current(boundary)!=expectedPrevious)throw new ArgumentException("Selected program changed.");
  var receipt=ReadRegistration(boundary,expectedPrevious);
  WindowsRegistrationCandidate.VerifyOwnedRegistration(boundary,parent,shortcutDirectory,receipt);
  var raw=inventoryBytes.ToArray();
  ReviewStagePreconditions(boundary,expectedPrevious,candidate,extractedDirectory,raw);
  // Preflight all new input before writing a pending marker. Hold the source
  // open with no write/delete sharing until the new helper is staged.
  string? helperSource=null;
  if(newHelperSource!=null)
  {
   helperSource=LocalStoragePath.FilePath(newHelperSource,mustExist:true,rejectSidecars:true);
   if(ProjectFolderPolicy.Overlaps(helperSource,boundary.ProgramRoot)||
      ProjectFolderPolicy.Overlaps(helperSource,LocalStoragePath.DirectoryPath(extractedDirectory))||
      newHelperHash==receipt.UninstallerHash)
    throw new ArgumentException("Use a separate, distinct reviewed replacement helper.");
  }
  using var source=helperSource==null?null:new FileStream(helperSource,FileMode.Open,FileAccess.Read,FileShare.Read);
  if(source!=null)ReviewHelperBytes(source,newHelperHash!);
  string? staged=null,retained=null;
  if(source!=null)
  {
   staged=LocalStoragePath.FilePath(Path.Combine(boundary.ProgramRoot,"helper-staging-"+Guid.NewGuid().ToString("N")+".bin"),mustExist:false,mustBeNew:true,rejectSidecars:true);
   retained=LocalStoragePath.FilePath(Path.Combine(boundary.ProgramRoot,"helper-history-"+Guid.NewGuid().ToString("N")+".bin"),mustExist:false,mustBeNew:true,rejectSidecars:true);
  }
  // Authorization and recovery must be checked under the same exclusive
  // program lease, not just by a preflight before an application can reopen.
  if(launchRecord!=null)
  {
   var prior=InstalledReleaseAuthorization.ReadInstalledBinding(boundary,expectedPrevious);
   if(prior.UninstallerSha256!=receipt.UninstallerHash||launchRecord.Reviewed.Inventory!=candidate||
      launchRecord.Reviewed.UninstallerSha256!=(newHelperHash??receipt.UninstallerHash)||reviewWorkspace==null)
    throw new ArgumentException("Upgrade authorization requires review.");
   InstallerExecutableAuthenticity.ReviewAuthorized(receipt.Executable,prior.DesktopSha256,prior.DesktopPublisherSha256);
   InstallerExecutableAuthenticity.ReviewAuthorized(receipt.Uninstaller,prior.UninstallerSha256,prior.UninstallerPublisherSha256);
  }
  using var workspaceReview=reviewWorkspace?.Invoke();
  // One outer intent covers both executable replacement and registration.
  WriteNew(boundary,"registration-pending.txt",candidate);
  if(source!=null)
  {
   using(var output=new FileStream(staged!,FileMode.CreateNew,FileAccess.Write,FileShare.None))
   {source.CopyTo(output);output.Flush(true);}
   if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(staged!))throw new ArgumentException("Replacement helper permissions require review.");
   using var check=new FileStream(staged!,FileMode.Open,FileAccess.Read,FileShare.Read);
   ReviewHelperBytes(check,newHelperHash!);
  }
  StageUnderLease(boundary,expectedPrevious,candidate,extractedDirectory,raw);
  WindowsRegistrationCandidate.RemoveOwnedRegistration(boundary,parent,shortcutDirectory,receipt);
  ArchiveRegistration(boundary,receipt);
  if(source!=null)
  {
   var old=LocalStoragePath.FilePath(receipt.Uninstaller,mustExist:true,rejectSidecars:true);
   if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(old))throw new ArgumentException("Installed helper permissions require review.");
   using(var oldStream=new FileStream(old,FileMode.Open,FileAccess.Read,FileShare.Read))ReviewHelperBytes(oldStream,receipt.UninstallerHash);
   File.Move(old,retained!,false);
   using(var previous=new FileStream(retained!,FileMode.Open,FileAccess.Read,FileShare.Read))ReviewHelperBytes(previous,receipt.UninstallerHash);
   File.Move(staged!,old,false);
   if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(old))throw new ArgumentException("Replacement helper permissions require review.");
   using var installed=new FileStream(old,FileMode.Open,FileAccess.Read,FileShare.Read);
   ReviewHelperBytes(installed,newHelperHash!);
  }
  launchRecord?.Persist(boundary,candidate);
  var replacement=WindowsRegistrationCandidate.RegisterFresh(boundary,candidate,newHelperHash??receipt.UninstallerHash,parent,shortcutDirectory);
  var path=LocalStoragePath.FilePath(ReceiptPath(boundary),mustExist:false,mustBeNew:true,rejectSidecars:true);
  using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
  {stream.Write(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(replacement));stream.Flush(true);}
  if(ReadRegistration(boundary,candidate)!=replacement)throw new ArgumentException("Registration receipt changed.");
  WindowsRegistrationCandidate.VerifyOwnedRegistration(boundary,parent,shortcutDirectory,replacement);
  if(Current(boundary)!=candidate||Read(boundary,"registration-pending.txt")!=candidate)throw new ArgumentException("Upgrade registration requires review.");
  if(workspaceReview is IInstallerWorkspaceCommit databaseUpgrade)databaseUpgrade.PromoteAndVerify();
  File.Delete(Path.Combine(boundary.ProgramRoot,"registration-pending.txt"));
 }
 [System.Runtime.Versioning.SupportedOSPlatform("windows")]
 internal static int RemoveRegisteredInstallation(InstalledProgramBoundary boundary,string expectedActive,Microsoft.Win32.RegistryKey parent,string shortcutDirectory,
  Action<WindowsRegistrationCandidate.Registration>? verifyAuthorization=null)
 {
  using var lease=boundary.AcquireExistingLease();
  NoPending(boundary);
  if(Current(boundary)!=expectedActive)throw new ArgumentException("Selected program changed.");
  var receipt=ReadRegistration(boundary,expectedActive);
  InstalledPayloadVerification.Verify(boundary,expectedActive);
  WindowsRegistrationCandidate.VerifyOwnedRegistration(boundary,parent,shortcutDirectory,receipt);
  verifyAuthorization?.Invoke(receipt);
  WriteNew(boundary,"registration-pending.txt",expectedActive);
  WindowsRegistrationCandidate.RemoveOwnedRegistration(boundary,parent,shortcutDirectory,receipt);
  ArchiveRegistration(boundary,receipt);
  var removed=RemoveUnderLease(boundary,expectedActive);
  if(Current(boundary)!=null||Read(boundary,"registration-pending.txt")!=expectedActive)throw new ArgumentException("Removal registration requires review.");
  // Record completed removal only after owned registration and active payload
  // are absent. The outer pending record remains until this receipt is durable.
  var ready=LocalStoragePath.FilePath(Path.Combine(boundary.ProgramRoot,ReinstallReady),mustExist:false,mustBeNew:true,rejectSidecars:true);
  using(var stream=new FileStream(ready,FileMode.CreateNew,FileAccess.Write,FileShare.None))
  {stream.Write(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(receipt));stream.Flush(true);}
  if(ReadReceiptFile(ready)!=receipt)throw new ArgumentException("Reinstall receipt requires review.");
  File.Delete(Path.Combine(boundary.ProgramRoot,"registration-pending.txt"));
  return removed;
 }
 // Exact-version reinstall after a completed registered removal. Retained
 // receipts are local consistency evidence, not release authorization.
 // Never infer eligibility from an empty directory or missing active pointer.
 [System.Runtime.Versioning.SupportedOSPlatform("windows")]
 internal static void ReinstallRemovedRegistered(InstalledProgramBoundary boundary,string candidate,
  string extractedDirectory,byte[] inventoryBytes,string expectedUninstallerHash,Microsoft.Win32.RegistryKey parent,string shortcutDirectory,
  InstalledReleaseAuthorization.LaunchRecord? launchRecord=null)
  =>ReinstallRemovedCore(boundary,candidate,candidate,extractedDirectory,inventoryBytes,expectedUninstallerHash,parent,shortcutDirectory,launchRecord);

 // A different payload is an upgrade from the last removed release, not a
 // fresh install. Caller must independently review release progression and
 // workspace recovery/compatibility. Only a never-installed target and the
 // unchanged retained helper are supported by this held backend.
 [System.Runtime.Versioning.SupportedOSPlatform("windows")]
 internal static void ReinstallRemovedWithReviewedVersion(InstalledProgramBoundary boundary,string expectedRemoved,string candidate,
  string extractedDirectory,byte[] inventoryBytes,string expectedUninstallerHash,Microsoft.Win32.RegistryKey parent,string shortcutDirectory)
 {
  if(expectedRemoved==candidate)throw new ArgumentException("Use the exact-version reinstall lifecycle.");
  ReinstallRemovedCore(boundary,expectedRemoved,candidate,extractedDirectory,inventoryBytes,expectedUninstallerHash,parent,shortcutDirectory);
 }
 [System.Runtime.Versioning.SupportedOSPlatform("windows")]
 internal static void ReinstallAuthorizedUpgrade(InstalledProgramBoundary boundary,string expectedRemoved,string candidate,
  string extractedDirectory,byte[] inventoryBytes,Microsoft.Win32.RegistryKey parent,string shortcutDirectory,
  string verifiedHelperSource,InstalledReleaseAuthorization.LaunchRecord launchRecord,Func<IDisposable?> reviewWorkspace)
 {
  if(expectedRemoved==candidate)throw new ArgumentException("Different-version reinstall requires a distinct version.");
  var prior=InstalledReleaseAuthorization.ReadInstalledBinding(boundary,expectedRemoved);
  var next=launchRecord.Reviewed.UninstallerSha256;
  ReinstallRemovedCore(boundary,expectedRemoved,candidate,extractedDirectory,inventoryBytes,next,parent,shortcutDirectory,
    launchRecord,prior.UninstallerSha256==next?null:verifiedHelperSource,reviewWorkspace);
 }
 [System.Runtime.Versioning.SupportedOSPlatform("windows")]
 static void ReinstallRemovedCore(InstalledProgramBoundary boundary,string expectedRemoved,string candidate,
  string extractedDirectory,byte[] inventoryBytes,string expectedUninstallerHash,Microsoft.Win32.RegistryKey parent,string shortcutDirectory,
  InstalledReleaseAuthorization.LaunchRecord? launchRecord=null,string? newHelperSource=null,Func<IDisposable?>? reviewWorkspace=null)
 {
  using var lease=boundary.AcquireExistingLease();
  NoPending(boundary);
  if(Current(boundary)!=null||Exists(ReceiptPath(boundary)))throw new ArgumentException("Installation is still active.");
  var ready=Path.Combine(boundary.ProgramRoot,ReinstallReady);
  if(!Exists(ready))throw new ArgumentException("Completed removal evidence required.");
  var receipt=ReadReceiptFile(ready);
  if(receipt.Identity!=boundary.VerifyInitializedLayout()||receipt.ProgramRoot!=boundary.ProgramRoot||
     receipt.Version!=expectedRemoved||(newHelperSource==null&&receipt.UninstallerHash!=expectedUninstallerHash)||
     receipt.Executable!=Path.Combine(boundary.VersionDirectory(expectedRemoved),"CRC.PracticeManager.exe")||
     receipt.Uninstaller!=Path.Combine(boundary.ProgramRoot,"CRC.Uninstall.exe"))
   throw new ArgumentException("Reinstall identity requires review.");
  var historical=Directory.EnumerateFiles(boundary.ProgramRoot,"registration-history-*.json").Take(1001).ToArray();
  if(historical.Length>1000||!historical.Any(file=>ReadReceiptFile(file)==receipt))
   throw new ArgumentException("Retained removal history requires review.");
  // Verify that the removed payload really is absent and its original
  // manifest is unchanged. A prior installed candidate is never adopted.
  if(Exists(boundary.VersionDirectory(expectedRemoved)))throw new ArgumentException("Removed program payload still exists.");
  var priorManifest=LocalStoragePath.FilePath(Path.Combine(boundary.ProgramRoot,"manifests",expectedRemoved+".json"),mustExist:true,rejectSidecars:true);
  if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(priorManifest))throw new ArgumentException("Retained manifest permissions require review.");
  using(var prior=new FileStream(priorManifest,FileMode.Open,FileAccess.Read,FileShare.Read))
   if(prior.Length is <=0 or >2*1024*1024||Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(prior)).ToLowerInvariant()!=expectedRemoved)
    throw new ArgumentException("Removed version manifest requires review.");
  var helper=LocalStoragePath.FilePath(receipt.Uninstaller,mustExist:true,rejectSidecars:true);
  if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(helper))throw new ArgumentException("Retained uninstaller permissions require review.");
  using(var input=new FileStream(helper,FileMode.Open,FileAccess.Read,FileShare.Read))
   ReviewHelperBytes(input,receipt.UninstallerHash);
  using(var existing=parent.OpenSubKey(WindowsRegistrationCandidate.ProductKey,false))
   if(existing!=null)throw new ArgumentException("Existing Windows registration requires review.");
  _=LocalStoragePath.FilePath(Path.Combine(shortcutDirectory,WindowsRegistrationCandidate.ShortcutName),mustExist:false,mustBeNew:true,rejectSidecars:true);
  var raw=inventoryBytes.ToArray();
  var exact=expectedRemoved==candidate;
  if(launchRecord!=null)
  {
   if(launchRecord.Reviewed.Inventory!=candidate||launchRecord.Reviewed.UninstallerSha256!=expectedUninstallerHash)
    throw new ArgumentException("Authorized reinstall requires review.");
   var prior=InstalledReleaseAuthorization.ReadInstalledBinding(boundary,expectedRemoved);
   if(prior.UninstallerSha256!=receipt.UninstallerHash)throw new ArgumentException("Retained helper authorization changed.");
   InstallerExecutableAuthenticity.ReviewAuthorized(helper,prior.UninstallerSha256,prior.UninstallerPublisherSha256);
   if(exact)launchRecord.MatchRetained(boundary,candidate);
   else if(reviewWorkspace==null)throw new ArgumentException("Different-version reinstall requires recovery review.");
  }
  string? staged=null,retained=null;
  using var replacement=newHelperSource==null?null:new FileStream(LocalStoragePath.FilePath(newHelperSource,mustExist:true,rejectSidecars:true),FileMode.Open,FileAccess.Read,FileShare.Read);
  if(replacement!=null)
  {
   if(exact||launchRecord==null||expectedUninstallerHash==receipt.UninstallerHash||
      ProjectFolderPolicy.Overlaps(newHelperSource!,boundary.ProgramRoot)||ProjectFolderPolicy.Overlaps(newHelperSource!,extractedDirectory))
    throw new ArgumentException("Reviewed distinct replacement helper required.");
   ReviewHelperBytes(replacement,expectedUninstallerHash);
   staged=LocalStoragePath.FilePath(Path.Combine(boundary.ProgramRoot,"helper-staging-"+Guid.NewGuid().ToString("N")+".bin"),mustExist:false,mustBeNew:true,rejectSidecars:true);
   retained=LocalStoragePath.FilePath(Path.Combine(boundary.ProgramRoot,"helper-history-"+Guid.NewGuid().ToString("N")+".bin"),mustExist:false,mustBeNew:true,rejectSidecars:true);
  }
  _=ReviewStagePreconditions(boundary,null,candidate,extractedDirectory,raw,exact);
  using var recovery=reviewWorkspace?.Invoke();
  WriteNew(boundary,"registration-pending.txt",candidate);
  if(replacement!=null)
  {
   using(var output=new FileStream(staged!,FileMode.CreateNew,FileAccess.Write,FileShare.None))
   {replacement.CopyTo(output);output.Flush(true);}
   if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(staged!))throw new ArgumentException("Replacement helper permissions require review.");
   using(var check=new FileStream(staged!,FileMode.Open,FileAccess.Read,FileShare.Read))ReviewHelperBytes(check,expectedUninstallerHash);
  }
  StageUnderLease(boundary,null,candidate,extractedDirectory,raw,exact);
  if(replacement!=null)
  {
   using(var old=new FileStream(helper,FileMode.Open,FileAccess.Read,FileShare.Read))ReviewHelperBytes(old,receipt.UninstallerHash);
   File.Move(helper,retained!,false);
   using(var old=new FileStream(retained!,FileMode.Open,FileAccess.Read,FileShare.Read))ReviewHelperBytes(old,receipt.UninstallerHash);
   File.Move(staged!,helper,false);
   if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(helper))throw new ArgumentException("Replacement helper permissions require review.");
   using(var installed=new FileStream(helper,FileMode.Open,FileAccess.Read,FileShare.Read))ReviewHelperBytes(installed,expectedUninstallerHash);
  }
  if(launchRecord!=null)
  {
   if(exact)
   {
    launchRecord.MatchRetained(boundary,candidate);
    InstallerExecutableAuthenticity.ReviewAuthorized(Path.Combine(boundary.ReviewExistingVersion(candidate),"CRC.PracticeManager.exe"),
      launchRecord.Reviewed.DesktopSha256,launchRecord.Reviewed.DesktopPublisherSha256);
   }
   else launchRecord.Persist(boundary,candidate);
  }
  // RegisterUnderLease clears its pending record. Retire the completed-removal
  // receipt before that transition, while interruption still blocks startup.
  if(ReadReceiptFile(ready)!=receipt)throw new ArgumentException("Reinstall receipt changed.");
  File.Delete(ready);
  RegisterUnderLease(boundary,candidate,expectedUninstallerHash,parent,shortcutDirectory,recovery is IInstallerWorkspaceCommit databaseUpgrade?databaseUpgrade.PromoteAndVerify:null);
 }
 public static string? ReviewCurrent(InstalledProgramBoundary boundary)
 {
  using var lease=boundary.AcquireExistingLease();
  NoPending(boundary);
  var current=Current(boundary);
  if(current!=null)InstalledPayloadVerification.Verify(boundary,current);
  return current;
 }
 // Unwired code-only uninstall candidate. The future installer must obtain
 // release approval and explicit user confirmation; never touches practice data.
 // Retains previous versions, manifests, lease and selection history.
 public static int RemoveReviewedActiveVersion(InstalledProgramBoundary boundary,string expectedActive)
 {
  using var lease=boundary.AcquireExistingLease();
  NoPending(boundary);
  RequireUnregistered(boundary);
  return RemoveUnderLease(boundary,expectedActive);
 }
 static int RemoveUnderLease(InstalledProgramBoundary boundary,string expectedActive)
 {
  if(Current(boundary)!=expectedActive)throw new ArgumentException("Active program selection changed.");
  var payload=InstalledPayloadVerification.Review(boundary,expectedActive);
  string Resolve(string relative)=>Path.Combine(payload.Directory,relative.Replace('/',Path.DirectorySeparatorChar));
  void CheckDirectory(string path)
  {
   LocalStoragePath.DirectoryPath(path);
   if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(path))throw new ArgumentException("Program directory permissions require review.");
  }
  void CheckFile(string relative,(long Bytes,string Hash) expected)
  {
   var path=LocalStoragePath.FilePath(Resolve(relative),mustExist:true,rejectSidecars:true);
   if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(path))throw new ArgumentException("Program file permissions require review.");
   using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
   if(stream.Length!=expected.Bytes||Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant()!=expected.Hash)
    throw new ArgumentException("Program file changed; removal requires review.");
  }
  CheckDirectory(payload.Directory);
  foreach(var dir in payload.Subdirectories)CheckDirectory(Resolve(dir));
  foreach(var file in payload.Files)CheckFile(file.Key,file.Value);
  WriteNew(boundary,RemovalIntent,expectedActive);
  if(Current(boundary)!=expectedActive||Read(boundary,RemovalIntent)!=expectedActive)
   throw new ArgumentException("Program removal selection changed.");
  InstalledPayloadVerification.Verify(boundary,expectedActive);
  var retained=LocalStoragePath.FilePath(Path.Combine(boundary.ProgramRoot,"uninstalled-"+Guid.NewGuid().ToString("N")+".txt"),mustExist:false,mustBeNew:true,rejectSidecars:true);
  File.Move(Path.Combine(boundary.ProgramRoot,ActiveName),retained,false);
  if(Read(boundary,Path.GetFileName(retained))!=expectedActive||Current(boundary)!=null)
   throw new InvalidOperationException("Program removal outcome requires review.");
  // No recursive deletion, wildcards, directory adoption or fallback. If a
  // deletion fails, keep the pending record and all remaining files.
  foreach(var file in payload.Files)
  {
   CheckFile(file.Key,file.Value);
   File.Delete(Resolve(file.Key));
  }
  foreach(var dir in payload.Subdirectories){CheckDirectory(Resolve(dir));Directory.Delete(Resolve(dir),false);}
  CheckDirectory(payload.Directory);Directory.Delete(payload.Directory,false);
  if(Read(boundary,RemovalIntent)!=expectedActive||Current(boundary)!=null)
   throw new InvalidOperationException("Program removal outcome requires review.");
  File.Delete(Path.Combine(boundary.ProgramRoot,RemovalIntent));
  return payload.Files.Count;
 }
 // Combined code-only install candidate, not a release authorization.
 // The input is an independently reviewed, isolated extraction directory;
 // this method is not called by desktop or NSIS while the hold is active.
 public static void StageAndSelectReviewedPayload(InstalledProgramBoundary boundary,string? expectedPrevious,
  string candidate,string extractedDirectory,byte[] inventoryBytes)
 {
  using var lease=boundary.AcquireExistingLease();
  NoPending(boundary);
  RequireUnregistered(boundary);
  StageUnderLease(boundary,expectedPrevious,candidate,extractedDirectory,inventoryBytes);
 }
 static InstalledPayloadVerification.VerifiedPayload ReviewStagePreconditions(InstalledProgramBoundary boundary,string? expectedPrevious,string candidate,string extractedDirectory,byte[] inventoryBytes,bool reuseReviewedManifest=false)
 {
  var previous=Current(boundary);
  if(previous!=expectedPrevious||candidate==previous)throw new ArgumentException("Program selection changed.");
  if(previous!=null)InstalledPayloadVerification.Verify(boundary,previous);
  var target=boundary.VersionDirectory(candidate);
  var source=LocalStoragePath.DirectoryPath(extractedDirectory);
  if(ProjectFolderPolicy.Overlaps(source,boundary.ProgramRoot))
   throw new ArgumentException("Use separate isolated extraction directory.");
  var payload=InstalledPayloadVerification.ReviewTree(source,inventoryBytes,candidate);
  var versions=LocalStoragePath.DirectoryPath(boundary.VersionsRoot);
  var manifests=LocalStoragePath.DirectoryPath(Path.Combine(boundary.ProgramRoot,"manifests"));
  if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(versions)||!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(manifests))
   throw new ArgumentException("Program storage permissions require review.");
  if(reuseReviewedManifest)
  {
   if(expectedPrevious!=null)throw new ArgumentException("Retained manifest is only for exact reinstall.");
   var retained=LocalStoragePath.FilePath(Path.Combine(manifests,candidate+".json"),mustExist:true,rejectSidecars:true);
   if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(retained))throw new ArgumentException("Retained manifest permissions require review.");
   using var input=new FileStream(retained,FileMode.Open,FileAccess.Read,FileShare.Read);
   if(input.Length!=inventoryBytes.Length)throw new ArgumentException("Retained manifest mismatch.");
   var observed=new byte[inventoryBytes.Length];input.ReadExactly(observed);
   if(!observed.SequenceEqual(inventoryBytes))throw new ArgumentException("Retained manifest mismatch.");
  }
  else _=LocalStoragePath.FilePath(Path.Combine(manifests,candidate+".json"),mustExist:false,mustBeNew:true,rejectSidecars:true);
  if(Exists(target))throw new ArgumentException("Version already exists; no replacement permitted.");
  return payload;
 }
 static void StageUnderLease(InstalledProgramBoundary boundary,string? expectedPrevious,string candidate,string extractedDirectory,byte[] inventoryBytes,bool reuseReviewedManifest=false)
 {
  var raw=inventoryBytes.ToArray();
  var payload=ReviewStagePreconditions(boundary,expectedPrevious,candidate,extractedDirectory,raw,reuseReviewedManifest);
  var target=boundary.VersionDirectory(candidate);
  var source=payload.Directory;
  var manifestPath=LocalStoragePath.FilePath(Path.Combine(boundary.ProgramRoot,"manifests",candidate+".json"),mustExist:reuseReviewedManifest,mustBeNew:!reuseReviewedManifest,rejectSidecars:true);
  WriteNew(boundary,InstallIntent,candidate);
  WorkspaceConfidentiality.EnsureWorkspaceDirectory(target);
  if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(target)||Directory.EnumerateFileSystemEntries(target).Any())
   throw new ArgumentException("New version directory requires review.");
  string Resolve(string directory,string name)=>Path.Combine(directory,name.Replace('/',Path.DirectorySeparatorChar));
  foreach(var dir in payload.Subdirectories.Reverse())
  {
   var path=Resolve(target,dir);
   if(Exists(path))throw new ArgumentException("Unexpected staging directory.");
   WorkspaceConfidentiality.EnsureWorkspaceDirectory(path);
   if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(path))throw new ArgumentException("Staging permissions require review.");
  }
  foreach(var file in payload.Files)
  {
   var input=LocalStoragePath.FilePath(Resolve(source,file.Key),mustExist:true,rejectSidecars:true);
   var output=LocalStoragePath.FilePath(Resolve(target,file.Key),mustExist:false,mustBeNew:true,rejectSidecars:true);
   if(!WorkspaceConfidentiality.HasRestrictedDirectoryAcl(Path.GetDirectoryName(output)!))throw new ArgumentException("Staging permissions require review.");
   using(var from=new FileStream(input,FileMode.Open,FileAccess.Read,FileShare.Read))
   using(var to=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None))
   {
    if(from.Length!=file.Value.Bytes)throw new ArgumentException("Source file changed.");
    var buffer=new byte[65536];long count=0;int n;
    while((n=from.Read(buffer,0,buffer.Length))!=0)
    {
     count+=n;if(count>file.Value.Bytes)throw new ArgumentException("Source file changed.");
     to.Write(buffer,0,n);
    }
    if(count!=file.Value.Bytes)throw new ArgumentException("Source file changed.");
    to.Flush(true);
   }
   if(!WorkspaceConfidentiality.HasWorkspaceFileAcl(output))throw new ArgumentException("Staged file permissions require review.");
  }
  if(!reuseReviewedManifest)
  {
   using var stream=new FileStream(manifestPath,FileMode.CreateNew,FileAccess.Write,FileShare.None);
   stream.Write(raw);stream.Flush(true);
  }
  InstalledPayloadVerification.Verify(boundary,candidate);
  if(Read(boundary,InstallIntent)!=candidate)throw new ArgumentException("Installation intent changed.");
  SelectUnderLease(boundary,expectedPrevious,candidate);
  if(Current(boundary)!=candidate||Read(boundary,InstallIntent)!=candidate)throw new InvalidOperationException("Installation requires review.");
  File.Delete(Path.Combine(boundary.ProgramRoot,InstallIntent));
  // A failure at any later step retains evidence; never automatically delete
  // staged files, restore the old pointer, or alter business data.
 }
 public static void SelectReviewedVersion(InstalledProgramBoundary boundary,string? expectedPrevious,string candidate)
 {
  using var lease=boundary.AcquireExistingLease();
  NoPending(boundary);
  RequireUnregistered(boundary);
  SelectUnderLease(boundary,expectedPrevious,candidate);
 }
 static void SelectUnderLease(InstalledProgramBoundary boundary,string? expectedPrevious,string candidate)
 {
  var previous=Current(boundary);
  if(previous!=expectedPrevious||candidate==previous)throw new ArgumentException("Program selection changed or is already selected.");
  if(previous!=null)InstalledPayloadVerification.Verify(boundary,previous);
  InstalledPayloadVerification.Verify(boundary,candidate);
  // Fixed pending marker survives a failed or interrupted switch. A second
  // invocation refuses to guess whether the previous switch completed.
  WriteNew(boundary,IntentName,candidate);
  var stagedName="selection-"+Guid.NewGuid().ToString("N")+".txt";
  WriteNew(boundary,stagedName,candidate);
  var active=Path.Combine(boundary.ProgramRoot,ActiveName);
  var staged=Path.Combine(boundary.ProgramRoot,stagedName);
  if(Current(boundary)!=previous||Read(boundary,IntentName)!=candidate)
   throw new ArgumentException("Program selection changed during review.");
  InstalledPayloadVerification.Verify(boundary,candidate);
  if(previous==null)File.Move(staged,active,false);
  else
  {
   var retained=LocalStoragePath.FilePath(Path.Combine(boundary.ProgramRoot,"previous-"+Guid.NewGuid().ToString("N")+".txt"),mustExist:false,mustBeNew:true,rejectSidecars:true);
   // Windows File.Replace may merge the destination DACL with the source
   // DACL. Use two same-directory no-overwrite moves while the exclusive
   // lease and durable pending record forbid every cooperative startup.
   // The two moves are not atomic together; an interruption requires review.
   File.Move(active,retained,false);
   if(Read(boundary,Path.GetFileName(retained))!=previous||Current(boundary)!=null)
    throw new InvalidOperationException("Prior selection requires review.");
   File.Move(staged,active,false);
  }
  if(Read(boundary,ActiveName)!=candidate||Read(boundary,IntentName)!=candidate)
   throw new InvalidOperationException("Program selection requires review.");
  InstalledPayloadVerification.Verify(boundary,candidate);
  // Remove only the exact owned pending record after observed success. A
  // crash before this deletion leaves review required, never auto-reversed.
  File.Delete(Path.Combine(boundary.ProgramRoot,IntentName));
 }
}
