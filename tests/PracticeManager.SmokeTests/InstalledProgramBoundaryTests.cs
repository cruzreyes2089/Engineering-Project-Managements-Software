using PracticeManager.Core;
using PracticeManager.Persistence;

internal static class InstalledProgramBoundaryTests
{
 internal static void Run(string parent,Action<bool,string> check)
 {
  if(!OperatingSystem.IsWindows())return;
  var profile=Directory.CreateDirectory(Path.Combine(parent,"installer-profile")).FullName;
  var programs=Directory.CreateDirectory(Path.Combine(profile,"Programs")).FullName;
  var root=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(programs,"CRC Practice Manager"));
  var boundary=InstalledProgramBoundary.ReviewExisting(profile);
  void Refuse(Action action,string label)
  {
   try{action();}catch(ArgumentException){check(true,label);return;}
   throw new Exception("FAIL: "+label);
  }
  check(boundary.ProgramRoot==root,"installed program root fixed to per-user Programs directory");
  var expectedDigest=new string('a',64);
  var previousDigest=new string('b',64);
  foreach(var operation in new[]{"--install","--upgrade","--uninstall"})
   check(InstallerCoordinatorCandidate.Run(new[]{operation})==3,"held coordinator refuses "+operation+" before any Windows operations");
  foreach(var args in new[]{Array.Empty<string>(),new[]{"--install","--destination","C:\\Other"},new[]{"--approve"},new[]{"--uninstall","--force"}})
   Refuse(()=>InstallerCoordinatorCandidate.Parse(args),"coordinator refuses ambiguous operation or override");
  InstallerCoordinatorCandidate.Validate(new(InstallerCoordinatorCandidate.Operation.Upgrade,expectedDigest,previousDigest,expectedDigest));
  Refuse(()=>InstallerCoordinatorCandidate.Validate(new(InstallerCoordinatorCandidate.Operation.Upgrade,expectedDigest,expectedDigest,expectedDigest)),"coordinator rejects same-version upgrade");
  Refuse(()=>InstallerCoordinatorCandidate.Validate(new(InstallerCoordinatorCandidate.Operation.Fresh,expectedDigest,previousDigest,expectedDigest)),"coordinator rejects previous version for fresh installation");
  Refuse(()=>InstallerCoordinatorCandidate.Validate(new(InstallerCoordinatorCandidate.Operation.Remove,expectedDigest,null,"not-a-digest")),"coordinator rejects unbound uninstaller identity");

  // Ephemeral synthetic signer only. No production key or approval is stored.
  using(var signer=System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256))
  using(var other=System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256))
  {
   var publicKey=signer.ExportSubjectPublicKeyInfo();
   string Hash(byte[] bytes)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
   var packagePath=Path.Combine(profile,"synthetic-package.bin");var coordinatorPath=Path.Combine(profile,"synthetic-coordinator.bin");
   File.WriteAllText(packagePath,"Synthetic package bytes, never executed");
   File.WriteAllText(coordinatorPath,"Synthetic coordinator bytes, never executed");
   var pin=Hash(publicKey);var commit=new string('c',40);var package=Hash(File.ReadAllBytes(packagePath));var coordinator=Hash(File.ReadAllBytes(coordinatorPath));
   var now=DateTimeOffset.FromUnixTimeSeconds(1900000000);
   byte[] Sign(byte[] bytes)=>signer.SignData(bytes,System.Security.Cryptography.HashAlgorithmName.SHA256,System.Security.Cryptography.DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
   byte[] Document(string action="--upgrade",long start=1899999900,long end=1900000100)=>System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new{
    format="CRC-Detached-Installer-Evidence-v1",product="CRC.PracticeManager.win-x64",operation=action,
    commit,inventory=expectedDigest,previousInventory=previousDigest,uninstallerSha256=expectedDigest,
    packageSha256=package,coordinatorSha256=coordinator,notBeforeUnix=start,expiresUnix=end});
   var document=Document();var signature=Sign(document);
   var verified=InstallerReleaseEvidence.Verify(document,signature,publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,coordinator,commit,now);
   check(verified.Plan.Version==expectedDigest&&verified.Plan.PreviousVersion==previousDigest,"detached signature verifies exact reviewed version binding");
   check(InstallerReleaseEvidence.VerifyArtifacts(document,signature,publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,packagePath,coordinatorPath,commit,now)==verified,"detached evidence matches actual artifact bytes");
   File.AppendAllText(coordinatorPath,"changed");
   Refuse(()=>InstallerReleaseEvidence.VerifyArtifacts(document,signature,publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,packagePath,coordinatorPath,commit,now),"modified coordinator file rejected");

   var changed=(byte[])document.Clone();changed[0]^=1;
   Refuse(()=>InstallerReleaseEvidence.Verify(changed,signature,publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,coordinator,commit,now),"modified evidence bytes rejected");
   var wrongKey=other.ExportSubjectPublicKeyInfo();
   Refuse(()=>InstallerReleaseEvidence.Verify(document,signature,wrongKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,coordinator,commit,now),"untrusted evidence signer rejected");
   Refuse(()=>InstallerReleaseEvidence.Verify(document,signature,publicKey,pin,InstallerCoordinatorCandidate.Operation.Remove,package,coordinator,commit,now),"evidence cannot authorize different operation");
   Refuse(()=>InstallerReleaseEvidence.Verify(document,signature,publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,expectedDigest,coordinator,commit,now),"different package digest rejected");
   Refuse(()=>InstallerReleaseEvidence.Verify(document,signature,publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,expectedDigest,commit,now),"different coordinator digest rejected");
   Refuse(()=>InstallerReleaseEvidence.Verify(document,signature,publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,coordinator,new string('f',40),now),"different source revision rejected");
   Refuse(()=>InstallerReleaseEvidence.Verify(document,signature,publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,coordinator,commit,now.AddMinutes(2)),"expired release evidence rejected");
   var duplicate=System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(document)[..^1]+",\"operation\":\"--upgrade\"}");
   Refuse(()=>InstallerReleaseEvidence.Verify(duplicate,Sign(duplicate),publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,coordinator,commit,now),"duplicate signed evidence property rejected");
   byte[] PublicDocument(string desktopHash,string desktopPublisher)=>System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new{
    format="CRC-Detached-Installer-Evidence-v2",product="CRC.PracticeManager.win-x64",operation="--upgrade",
    commit,inventory=expectedDigest,previousInventory=previousDigest,uninstallerSha256=expectedDigest,
    packageSha256=package,coordinatorSha256=coordinator,notBeforeUnix=1899999900L,expiresUnix=1900000100L,
    desktopSha256=desktopHash,packagePublisherSha256=new string('1',64),coordinatorPublisherSha256=new string('2',64),
    uninstallerPublisherSha256=new string('3',64),desktopPublisherSha256=desktopPublisher});
   var publicDocument=PublicDocument(new string('d',64),new string('4',64));
   var publicSignature=Sign(publicDocument);
   var bound=InstallerReleaseEvidence.VerifyPublic(publicDocument,publicSignature,publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,coordinator,commit,now);
   check(bound.Release==verified&&bound.DesktopSha256==new string('d',64)&&bound.DesktopPublisherSha256==new string('4',64)&&bound.PackagePublisherSha256==new string('1',64)&&bound.CoordinatorPublisherSha256==new string('2',64)&&bound.UninstallerPublisherSha256==new string('3',64),"public detached authorization binds distinct exact publisher leaves and desktop digest");
   Refuse(()=>InstallerReleaseEvidence.VerifyPublic(document,signature,publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,coordinator,commit,now),"legacy evidence cannot qualify as public publisher binding");
   Refuse(()=>InstallerReleaseEvidence.Verify(publicDocument,publicSignature,publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,coordinator,commit,now),"public format cannot silently downgrade to legacy verifier");
   Refuse(()=>InstallerReleaseEvidence.VerifyPublicArtifacts(publicDocument,publicSignature,publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,packagePath,coordinatorPath,commit,now),"public verification rejects modified actual coordinator");
   File.WriteAllText(coordinatorPath,"Synthetic coordinator bytes, never executed"); // disposable fixture only
   check(InstallerReleaseEvidence.VerifyPublicArtifacts(publicDocument,publicSignature,publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,packagePath,coordinatorPath,commit,now)==bound,"public release verifies actual package and coordinator bytes");
   var changedPublisher=PublicDocument(new string('d',64),new string('5',64));
   Refuse(()=>InstallerReleaseEvidence.VerifyPublic(changedPublisher,publicSignature,publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,coordinator,commit,now),"changed publisher requires new project signature");
   var unsignedV2=PublicDocument(new string('d',64),"unsigned");
   Refuse(()=>InstallerReleaseEvidence.VerifyPublic(unsignedV2,Sign(unsignedV2),publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,coordinator,commit,now),"v2 cannot authorize unsigned files");
   byte[] V3(byte[] input)=>System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(input).Replace("CRC-Detached-Installer-Evidence-v2","CRC-Detached-Installer-Evidence-v3",StringComparison.Ordinal));
   var unsignedV3=V3(unsignedV2);
   var unsignedBound=InstallerReleaseEvidence.VerifyPublic(unsignedV3,Sign(unsignedV3),publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,coordinator,commit,now);
   check(unsignedBound.DesktopPublisherSha256=="unsigned"&&unsignedBound.DesktopSha256==new string('d',64),"explicit signed v3 binds exact unsigned desktop");
   var sameSchema=System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(unsignedV3).Replace("CRC-Detached-Installer-Evidence-v3","CRC-Detached-Schema54-Update-v1",StringComparison.Ordinal));
   var sameBound=InstallerReleaseEvidence.VerifyPublic(sameSchema,Sign(sameSchema),publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,coordinator,commit,now);
   check(sameBound.Release.SameSchema54&&!unsignedBound.Release.SameSchema54&&sameBound.Release.Plan==unsignedBound.Release.Plan,"signed explicit same-schema scope binds exact predecessor and candidate without changing legacy upgrade");
   Refuse(()=>InstallerReleaseEvidence.VerifyPublic(sameSchema,Sign(unsignedV3),publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,coordinator,commit,now),"same-schema scope cannot be forged from ordinary upgrade authorization");
   Refuse(()=>InstallerReleaseEvidence.VerifyPublic(sameSchema,Sign(sameSchema),publicKey,pin,InstallerCoordinatorCandidate.Operation.Fresh,package,coordinator,commit,now),"same-schema scope cannot authorize fresh installation");

   Refuse(()=>InstallerReleaseEvidence.VerifyPublic(unsignedV3,Sign(unsignedV2),publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,coordinator,commit,now),"unsigned policy requires its own authentic signature");
   var invalidV3=V3(PublicDocument(new string('d',64),"not verified"));
   Refuse(()=>InstallerReleaseEvidence.VerifyPublic(invalidV3,Sign(invalidV3),publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,coordinator,commit,now),"v3 rejects unknown publisher status");
   var invalidPublisher=PublicDocument(new string('d',64),"publisher name");
   Refuse(()=>InstallerReleaseEvidence.VerifyPublic(invalidPublisher,Sign(invalidPublisher),publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,coordinator,commit,now),"signed public evidence rejects publisher name instead of leaf digest");
   var changedDesktop=PublicDocument(new string('e',64),new string('4',64));
   Refuse(()=>InstallerReleaseEvidence.VerifyPublic(changedDesktop,publicSignature,publicKey,pin,InstallerCoordinatorCandidate.Operation.Upgrade,package,coordinator,commit,now),"changed desktop digest requires new project signature");
   check(InstallerCoordinatorCandidate.Run(new[]{"--upgrade"})==3,"synthetic signature does not change release hold");
  }

  var digest=new string('a',64);
  var target=boundary.VersionDirectory(digest);
  check(target==Path.Combine(root,"versions",digest)&&!Directory.Exists(target),"version path derived from complete inventory digest without creating directory");
  foreach(var invalid in new[]{"../other","v1.0",new string('A',64),new string('a',63),new string('g',64)})
   Refuse(()=>boundary.VersionDirectory(invalid),"invalid version directory identifier rejected");
  Refuse(()=>boundary.AcquireExistingLease(),"missing lease cannot be silently created");
  check(!File.Exists(boundary.LeasePath),"failed lease acquisition leaves absent file absent");
  boundary.ReserveNewLeaseFile();
  Refuse(()=>boundary.ReserveNewLeaseFile(),"existing coordination file cannot be replaced");
  using(boundary.AcquireExistingLease())
  {
   try{using var competing=boundary.AcquireExistingLease();throw new Exception("FAIL: competing program operation acquired lease");}
   catch(IOException){check(true,"exclusive lease refuses competing program operation");}
  }
  using(boundary.AcquireExistingLease())
  {
   check(new FileInfo(boundary.LeasePath).Length==0,"lease can be reacquired after previous holder releases");
   Refuse(()=>boundary.ReviewExistingVersion(digest),"missing version directory not adopted");
   WorkspaceConfidentiality.EnsureWorkspaceDirectory(boundary.VersionsRoot);
   WorkspaceConfidentiality.EnsureWorkspaceDirectory(target);
   check(boundary.ReviewExistingVersion(digest)==target,"existing protected version directory qualifies for path review only");
  }
  var manifests=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(root,"manifests"));
  string PrepareVersion(string tag)
  {
   var names=new[]{"CRC.PracticeManager.exe","CRC.PracticeManager.dll","CRC.PracticeManager.deps.json","CRC.PracticeManager.runtimeconfig.json",
    "PracticeManager.Core.dll","PracticeManager.Persistence.Sqlite.dll","Microsoft.Data.Sqlite.dll","e_sqlite3.dll","SQLitePCLRaw.core.dll",
    "SQLitePCLRaw.provider.e_sqlite3.dll","SQLitePCLRaw.batteries_v2.dll","hostfxr.dll","hostpolicy.dll","coreclr.dll",
    "PresentationFramework.dll","WindowsBase.dll","fr/PresentationFramework.resources.dll"};
   string Hash(byte[] bytes)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
   var data=names.Select(name=>(Name:name,Bytes:System.Text.Encoding.UTF8.GetBytes("Synthetic nonexecutable text "+tag+" "+name))).ToArray();
   var rows=data.Select(x=>new{path=x.Name,bytes=x.Bytes.Length,sha256=Hash(x.Bytes)}).ToArray();
   var manifest=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new{format="CRC-Development-Build-Inventory-v1",architecture="win-x64",fileCount=rows.Length,bytes=rows.Sum(x=>x.bytes),files=rows});
   var id=Hash(manifest);
   var dir=WorkspaceConfidentiality.EnsureWorkspaceDirectory(boundary.VersionDirectory(id));
   foreach(var item in data)
   {
    var file=Path.Combine(dir,item.Name.Replace('/',Path.DirectorySeparatorChar));
    var folder=Path.GetDirectoryName(file)!;
    if(!Directory.Exists(folder))WorkspaceConfidentiality.EnsureWorkspaceDirectory(folder);
    File.WriteAllBytes(file,item.Bytes);
   }
   File.WriteAllBytes(Path.Combine(manifests,id+".json"),manifest);
   return id;
  }
  var first=PrepareVersion("first");
  var second=PrepareVersion("second");
  check(InstalledVersionSelectionCandidate.ReviewCurrent(boundary)==null,"fresh program selection absent");
  InstalledVersionSelectionCandidate.SelectReviewedVersion(boundary,null,first);
  check(InstalledVersionSelectionCandidate.ReviewCurrent(boundary)==first,"verified initial program selection recorded");
  Refuse(()=>InstalledVersionSelectionCandidate.SelectReviewedVersion(boundary,null,second),"stale expected selection refused");
  var secondFile=Path.Combine(boundary.VersionDirectory(second),"hostfxr.dll");
  var original=File.ReadAllBytes(secondFile);
  File.WriteAllBytes(secondFile,original.Select(x=>(byte)(x^1)).ToArray());
  Refuse(()=>InstalledVersionSelectionCandidate.SelectReviewedVersion(boundary,first,second),"same-length altered candidate rejected");
  check(InstalledVersionSelectionCandidate.ReviewCurrent(boundary)==first,"failed candidate leaves active selection unchanged");
  File.WriteAllBytes(secondFile,original);
  var unexpected=Path.Combine(boundary.VersionDirectory(second),"unknown.dll");
  File.WriteAllText(unexpected,"unexpected");
  Refuse(()=>InstalledVersionSelectionCandidate.SelectReviewedVersion(boundary,first,second),"unexpected candidate file rejected");
  File.Delete(unexpected);
  InstalledVersionSelectionCandidate.SelectReviewedVersion(boundary,first,second);
  check(InstalledVersionSelectionCandidate.ReviewCurrent(boundary)==second,"verified replacement program selection recorded");
  var activeExe=Path.Combine(boundary.VersionDirectory(second),"CRC.PracticeManager.exe");
  var previousExe=Path.Combine(boundary.VersionDirectory(first),"CRC.PracticeManager.exe");
  Refuse(()=>InstalledVersionSelectionCandidate.AcquireSelectedLaunchLease(boundary,previousExe),"previous installed executable cannot acquire launch lease");
  using(InstalledVersionSelectionCandidate.AcquireSelectedLaunchLease(boundary,activeExe))
  {
   try{using var conflicting=boundary.AcquireExistingLease();throw new Exception("FAIL: installer acquired running application's lease");}
   catch(IOException){check(true,"installed application lifetime blocks installer access");}
  }
  check(InstalledVersionSelectionCandidate.ReviewCurrent(boundary)==second,"installed application lease releases on disposal");
  check(Directory.Exists(boundary.VersionDirectory(first))&&Directory.EnumerateFiles(root,"previous-*.txt").Single() is string retained&&File.ReadAllText(retained)==first,"prior selection and payload retained");
  var pending=Path.Combine(root,"activation-pending.txt");
  File.WriteAllText(pending,first);
  Refuse(()=>InstalledVersionSelectionCandidate.ReviewCurrent(boundary),"interrupted selection blocks launch review");
  Refuse(()=>InstalledVersionSelectionCandidate.SelectReviewedVersion(boundary,second,first),"interrupted selection blocks retry or rollback");
  check(File.ReadAllText(pending)==first&&File.ReadAllText(Path.Combine(root,"active-version.txt"))==second,"interruption evidence and active pointer unchanged");
  File.Delete(pending); // disposable fixture only; not a recovery procedure
  var projects=Directory.CreateDirectory(Path.Combine(profile,"user-projects")).FullName;
  var sentinel=Path.Combine(projects,"synthetic-user-record.txt");
  File.WriteAllText(sentinel,"must survive removal");
  Refuse(()=>InstalledVersionSelectionCandidate.RemoveReviewedActiveVersion(boundary,first),"stale active version cannot be removed");
  File.WriteAllText(unexpected,"unexpected");
  Refuse(()=>InstalledVersionSelectionCandidate.RemoveReviewedActiveVersion(boundary,second),"unexpected file blocks uninstall preflight");
  check(File.Exists(unexpected)&&File.Exists(secondFile)&&File.ReadAllText(Path.Combine(root,"active-version.txt"))==second,"failed removal preserves candidate and selection");
  File.Delete(unexpected);
  File.WriteAllBytes(secondFile,original.Select(x=>(byte)(x^1)).ToArray());
  Refuse(()=>InstalledVersionSelectionCandidate.RemoveReviewedActiveVersion(boundary,second),"modified program file blocks uninstall preflight");
  File.WriteAllBytes(secondFile,original);
  var removalPending=Path.Combine(root,"uninstall-pending.txt");
  File.WriteAllText(removalPending,second);
  Refuse(()=>InstalledVersionSelectionCandidate.ReviewCurrent(boundary),"interrupted removal blocks launch review");
  Refuse(()=>InstalledVersionSelectionCandidate.RemoveReviewedActiveVersion(boundary,second),"interrupted removal blocks automatic retry");
  check(File.ReadAllText(removalPending)==second&&File.Exists(secondFile),"interrupted removal preserves evidence and remaining files");
  File.Delete(removalPending); // disposable fixture only
  check(InstalledVersionSelectionCandidate.RemoveReviewedActiveVersion(boundary,second)==17,"removal deletes exactly the verified active payload");
  check(!Directory.Exists(boundary.VersionDirectory(second))&&InstalledVersionSelectionCandidate.ReviewCurrent(boundary)==null,"uninstalled selection has no fallback active version");
  check(Directory.Exists(boundary.VersionDirectory(first))&&File.Exists(Path.Combine(manifests,second+".json"))&&Directory.EnumerateFiles(root,"uninstalled-*.txt").Count()==1,"previous payload and uninstall evidence retained");
  check(File.ReadAllText(sentinel)=="must survive removal","uninstall does not touch user project records");
  // Nonexecutable fixtures simulate extraction into a separate directory.
  (string Source,byte[] Manifest,string Digest) Extracted(string label)
  {
   var source=Directory.CreateDirectory(Path.Combine(parent,label)).FullName;
   var rows=new List<object>();long bytes=0;
   foreach(var file in Directory.EnumerateFiles(boundary.VersionDirectory(first),"*",SearchOption.AllDirectories).OrderBy(x=>x,StringComparer.Ordinal))
   {
    var name=Path.GetRelativePath(boundary.VersionDirectory(first),file).Replace(Path.DirectorySeparatorChar,'/');
    var output=Path.Combine(source,name.Replace('/',Path.DirectorySeparatorChar));
    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
    var content=System.Text.Encoding.UTF8.GetBytes("Synthetic extracted "+label+" "+name);
    File.WriteAllBytes(output,content);bytes+=content.Length;
    rows.Add(new{path=name,bytes=content.Length,sha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)).ToLowerInvariant()});
   }
   var raw=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new{format="CRC-Development-Build-Inventory-v1",architecture="win-x64",fileCount=rows.Count,bytes,files=rows});
   return(source,raw,Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(raw)).ToLowerInvariant());
  }
  var extracted=Extracted("extract-one");
  // Private extraction envelope, text-only fixture. No package execution.
  var envelope=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(parent,"reviewed-extraction"));
  var envelopePayload=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(envelope,"payload"));
  foreach(var input in Directory.EnumerateFiles(extracted.Source,"*",SearchOption.AllDirectories))
  {
   var destination=Path.Combine(envelopePayload,Path.GetRelativePath(extracted.Source,input));
   WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.GetDirectoryName(destination)!);
   File.Copy(input,destination,false);
  }
  var envelopeInventory=Path.Combine(envelope,"inventory.json");
  File.WriteAllBytes(envelopeInventory,extracted.Manifest);
  var envelopeHelper=Path.Combine(envelope,"CRC.Uninstall.exe");
  File.WriteAllText(envelopeHelper,"Synthetic helper, never executed");
  var envelopeHelperHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(envelopeHelper))).ToLowerInvariant();
  // Model evidence only; this fixture cannot grant release authorization.
  var envelopeEvidence=new InstallerReleaseEvidence.Evidence(
   new(InstallerCoordinatorCandidate.Operation.Fresh,extracted.Digest,null,envelopeHelperHash),
   new string('c',40),expectedDigest,expectedDigest,1899999900,1900000100);
  check(InstallerExtractionEvidence.Review(envelope,envelopeEvidence).PayloadFiles==17,"protected extraction exact envelope and payload verified");
  var extraEnvelope=Path.Combine(envelope,"unexpected.txt");
  File.WriteAllText(extraEnvelope,"retain");
  Refuse(()=>InstallerExtractionEvidence.Review(envelope,envelopeEvidence),"unexpected extraction entry rejected");
  check(File.ReadAllText(extraEnvelope)=="retain","extraction review does not clean unknown files");
  File.Delete(extraEnvelope); // disposable fixture only
  File.AppendAllText(envelopeHelper,"changed");
  Refuse(()=>InstallerExtractionEvidence.Review(envelope,envelopeEvidence),"modified extraction helper rejected");
  File.WriteAllText(envelopeHelper,"Synthetic helper, never executed");
  File.AppendAllText(envelopeInventory," ");
  Refuse(()=>InstallerExtractionEvidence.Review(envelope,envelopeEvidence),"modified extraction inventory rejected");
  File.WriteAllBytes(envelopeInventory,extracted.Manifest);
  var envelopeFile=Path.Combine(envelopePayload,"hostfxr.dll");
  var envelopeBytes=File.ReadAllBytes(envelopeFile);
  File.WriteAllBytes(envelopeFile,envelopeBytes.Select(x=>(byte)(x^1)).ToArray());
  Refuse(()=>InstallerExtractionEvidence.Review(envelope,envelopeEvidence),"modified extraction payload rejected");
  File.WriteAllBytes(envelopeFile,envelopeBytes);
  Refuse(()=>InstallerExtractionEvidence.Review(envelope,envelopeEvidence with {Plan=new(InstallerCoordinatorCandidate.Operation.Remove,extracted.Digest,null,envelopeHelperHash)}),"removal evidence cannot authorize extraction review");
  check(InstallerExtractionEvidence.Review(envelope,envelopeEvidence).Inventory==extracted.Digest,"restored synthetic envelope matches exact inventory");
  check(InstallerCoordinatorCandidate.Run(new[]{"--install"})==3,"extraction witness cannot lift installer hold");
  var reservationParent=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(parent,"reservation-fixture"));
  using(var stagingReservation=InstallerExtractionReservation.Create(reservationParent,envelopeEvidence))
  {
   Refuse(()=>InstallerExtractionReservation.Create(reservationParent,envelopeEvidence),"existing extraction reservation refuses concurrent adoption");
   check(CrossProcessInstallerProbe.Observe(parent,"reservation")==10,"independent process cannot open held extraction reservation");
   Refuse(()=>stagingReservation.SealForReview(),"incomplete extraction cannot be sealed");
   var reservedPayload=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(stagingReservation.Envelope,"payload"));
   foreach(var input in Directory.EnumerateFiles(envelopePayload,"*",SearchOption.AllDirectories))
   {
    var destination=Path.Combine(reservedPayload,Path.GetRelativePath(envelopePayload,input));
    WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.GetDirectoryName(destination)!);
    File.Copy(input,destination,false);
   }
   File.Copy(envelopeInventory,Path.Combine(stagingReservation.Envelope,"inventory.json"),false);
   var reservedHelper=Path.Combine(stagingReservation.Envelope,"CRC.Uninstall.exe");
   File.Copy(envelopeHelper,reservedHelper,false);
   check(stagingReservation.SealForReview().PayloadFiles==17,"protected reservation seals exact verified envelope");
   check(stagingReservation.ReviewSealed().Inventory==extracted.Digest,"sealed reservation can be reverified under held lease");
   var handoffTime=DateTimeOffset.FromUnixTimeSeconds(1900000000);
   var reviewRecovery=new InstallerIntegrationReview.RecoveryInput(
    new(envelopeEvidence.Commit,previousDigest,extracted.Digest,47,49,expectedDigest,previousDigest),reservedHelper,reservedHelper);
   InstallerIntegrationReview.ValidateScope(InstallerCoordinatorCandidate.Operation.Fresh,null);
   check(true,"integrated review accepts fresh scope without upgrade evidence");
   InstallerIntegrationReview.ValidateScope(InstallerCoordinatorCandidate.Operation.Upgrade,reviewRecovery);
   check(true,"integrated review requires explicit upgrade evidence scope");
   Refuse(()=>InstallerIntegrationReview.ValidateScope(InstallerCoordinatorCandidate.Operation.Upgrade,null),"integrated upgrade refuses missing recovery evidence");
   Refuse(()=>InstallerIntegrationReview.ValidateScope(InstallerCoordinatorCandidate.Operation.Fresh,reviewRecovery),"integrated fresh review refuses unexpected recovery evidence");
   Refuse(()=>InstallerIntegrationReview.ValidateScope(InstallerCoordinatorCandidate.Operation.Remove,null),"integrated extraction review refuses removal scope");
   Refuse(()=>InstallerIntegrationReview.Review(stagingReservation,InstallerCoordinatorCandidate.Operation.Fresh,
    Array.Empty<byte>(),Array.Empty<byte>(),Array.Empty<byte>(),expectedDigest,expectedDigest,reservedHelper,reservedHelper,
    envelopeEvidence.Commit,handoffTime,null),"integrated review refuses absent signed release evidence");
   check(InstallerCoordinatorCandidate.Run(new[]{"--upgrade"})==3,"integrated review does not open upgrade authorization");

   check(stagingReservation.ReviewForHandoff(envelopeEvidence,handoffTime).Inventory==extracted.Digest,"sealed handoff binds exact reviewed release evidence");
   Refuse(()=>stagingReservation.ReviewForHandoff(envelopeEvidence with {Commit=new string('d',40)},handoffTime),"handoff refuses different source revision");
   Refuse(()=>stagingReservation.ReviewForHandoff(envelopeEvidence,handoffTime.AddMinutes(2)),"handoff refuses expired release evidence");
   using(var handoff=new InstallerHandoffReviewSession(stagingReservation,envelopeEvidence,handoffTime))
   {
    check(CrossProcessInstallerProbe.ObserveHandoff(handoff,false),"one-shot pipe review verifies expected independent child and exact sealed witness");
    Refuse(()=>CrossProcessInstallerProbe.ObserveHandoff(handoff,false),"handoff review cannot be replayed");
   }
   using(var wrongPeer=new InstallerHandoffReviewSession(stagingReservation,envelopeEvidence,handoffTime))
    Refuse(()=>CrossProcessInstallerProbe.ObserveHandoff(wrongPeer,true),"handoff review refuses unexpected operating-system peer PID");
   Refuse(()=>new InstallerHandoffReviewSession(stagingReservation,envelopeEvidence,handoffTime.AddMinutes(2)),"handoff channel refuses expired release before opening");
   using(var disconnected=new InstallerHandoffReviewSession(stagingReservation,envelopeEvidence,handoffTime))
   {
    Refuse(()=>CrossProcessInstallerProbe.ObserveHandoff(disconnected,false,"disconnect"),"handoff rejects child disconnect after challenge");
    Refuse(()=>CrossProcessInstallerProbe.ObserveHandoff(disconnected,false),"interrupted handoff cannot be reused");
   }
   using(var badResponse=new InstallerHandoffReviewSession(stagingReservation,envelopeEvidence,handoffTime))
    Refuse(()=>CrossProcessInstallerProbe.ObserveHandoff(badResponse,false,"wrong-response"),"handoff refuses incorrect challenge response");
   using(var canceled=new InstallerHandoffReviewSession(stagingReservation,envelopeEvidence,handoffTime))
   using(var self=System.Diagnostics.Process.GetCurrentProcess())
   {
    Refuse(()=>canceled.ReviewAsync(self,new CancellationToken(true)).GetAwaiter().GetResult(),"handoff refuses canceled review before connection");
    Refuse(()=>canceled.ReviewAsync(self).GetAwaiter().GetResult(),"canceled review cannot be retried");
   }
   check(stagingReservation.ReviewSealed().Inventory==extracted.Digest,"handoff channel leaves protected extraction unchanged");
   using(var heldArtifact=new InstallerExecutableAuthenticity.ArtifactLease(reservedHelper,envelopeHelperHash))
   {
    heldArtifact.ReviewBytes();
    check(true,"artifact lease verifies exact bytes and open handle permissions");
    check(CrossProcessInstallerProbe.Observe(parent,"artifact")==10,"independent process cannot open held synthetic artifact for writing");
    try{using var writer=new FileStream(reservedHelper,FileMode.Open,FileAccess.Write,FileShare.ReadWrite);throw new Exception("FAIL: held artifact accepted writer");}
    catch(IOException){check(true,"held artifact denies competing write open");}
    try{File.Move(reservedHelper,reservedHelper+".moved");throw new Exception("FAIL: held artifact accepted rename");}
    catch(IOException){check(true,"held artifact denies competing rename");}
    heldArtifact.ReviewBytes();
    check(true,"artifact identity remains intact under held read lease");
   }
   check(File.Exists(reservedHelper),"artifact lease disposal retains original file");
   check(CrossProcessInstallerProbe.Observe(parent,"artifact")==11,"independent process can open synthetic artifact after lease disposal without writing");
   Refuse(()=>InstallerExecutableAuthenticity.Review(reservedHelper,envelopeHelperHash,"not-a-pin"),"executable review rejects invalid publisher pin");
   Refuse(()=>InstallerExecutableAuthenticity.Review(reservedHelper,expectedDigest,expectedDigest),"executable review rejects incorrect artifact bytes");
   Refuse(()=>InstallerExecutableAuthenticity.Review(reservedHelper,envelopeHelperHash,expectedDigest),"Windows trust refuses unsigned synthetic artifact");
   Refuse(()=>stagingReservation.ReviewAuthenticHandoff(envelopeEvidence,reservedHelper,reservedHelper,expectedDigest,handoffTime),"authentic handoff rejects overlapping artifact paths");
   check(InstallerCoordinatorCandidate.Run(new[]{"--install"})==3,"authenticity candidate does not change release hold");
   Refuse(()=>stagingReservation.SealForReview(),"sealed reservation cannot be overwritten");
   using(var changed=new InstallerHandoffReviewSession(stagingReservation,envelopeEvidence,handoffTime))
   {
    File.AppendAllText(reservedHelper,"tamper");
    Refuse(()=>CrossProcessInstallerProbe.ObserveHandoff(changed,false),"handoff rejects evidence changed after channel creation");
    Refuse(()=>CrossProcessInstallerProbe.ObserveHandoff(changed,false),"tampered handoff cannot be retried");
   }
   Refuse(()=>stagingReservation.ReviewSealed(),"sealed reservation rejects changed helper");
   check(File.Exists(reservedHelper),"failed handoff review preserves staged evidence");
  }
  check(CrossProcessInstallerProbe.Observe(parent,"reservation")==11,"independent process can observe retained lock file after disposal");
  Refuse(()=>InstallerExtractionReservation.Create(reservationParent,envelopeEvidence),"released reservation remains review-only and cannot be adopted");
  var interruptedParent=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(parent,"interrupted-reservation-fixture"));
  using(var interrupted=InstallerExtractionReservation.Create(interruptedParent,envelopeEvidence))
   check(Directory.Exists(interrupted.Envelope),"interrupted reservation has protected envelope");
  Refuse(()=>InstallerExtractionReservation.Create(interruptedParent,envelopeEvidence),"interrupted extraction cannot be silently retried");
  check(InstallerCoordinatorCandidate.Run(new[]{"--install"})==3,"sealed reservation does not authorize installer");


  var installPending=Path.Combine(root,"install-pending.txt");
  var extraSource=Path.Combine(extracted.Source,"extra.dll");
  File.WriteAllText(extraSource,"unexpected");
  Refuse(()=>InstalledVersionSelectionCandidate.StageAndSelectReviewedPayload(boundary,null,extracted.Digest,extracted.Source,extracted.Manifest),"extra extracted file refuses install");
  check(!Directory.Exists(boundary.VersionDirectory(extracted.Digest))&&!File.Exists(installPending),"invalid extracted tree leaves install location unchanged");
  File.Delete(extraSource);
  InstalledVersionSelectionCandidate.StageAndSelectReviewedPayload(boundary,null,extracted.Digest,extracted.Source,extracted.Manifest);
  check(InstalledVersionSelectionCandidate.ReviewCurrent(boundary)==extracted.Digest&&!File.Exists(installPending),"fresh staged payload selected and verified");
  check(File.Exists(Path.Combine(extracted.Source,"hostfxr.dll")),"source extraction remains unchanged");
  var upgrade=Extracted("extract-two");
  Refuse(()=>InstalledVersionSelectionCandidate.StageAndSelectReviewedPayload(boundary,null,upgrade.Digest,upgrade.Source,upgrade.Manifest),"stale expected selection refuses staging");
  using(InstalledVersionSelectionCandidate.AcquireSelectedLaunchLease(boundary,Path.Combine(boundary.VersionDirectory(extracted.Digest),"CRC.PracticeManager.exe")))
  {
   try{InstalledVersionSelectionCandidate.StageAndSelectReviewedPayload(boundary,extracted.Digest,upgrade.Digest,upgrade.Source,upgrade.Manifest);throw new Exception("FAIL: install during active launch lease");}
   catch(IOException){check(true,"running application lease prevents staging");}
  }
  InstalledVersionSelectionCandidate.StageAndSelectReviewedPayload(boundary,extracted.Digest,upgrade.Digest,upgrade.Source,upgrade.Manifest);
  check(InstalledVersionSelectionCandidate.ReviewCurrent(boundary)==upgrade.Digest&&Directory.Exists(boundary.VersionDirectory(extracted.Digest)),"combined upgrade retains prior payload");
  File.WriteAllText(installPending,upgrade.Digest);
  Refuse(()=>InstalledVersionSelectionCandidate.ReviewCurrent(boundary),"incomplete install blocks startup review");
  Refuse(()=>InstalledVersionSelectionCandidate.StageAndSelectReviewedPayload(boundary,upgrade.Digest,first,extracted.Source,extracted.Manifest),"incomplete install blocks further staging");
  check(File.ReadAllText(sentinel)=="must survive removal","staging and selection preserve project data");
  File.Delete(installPending); // disposable fixture only
  var freshProfile=Directory.CreateDirectory(Path.Combine(parent,"fresh-install")).FullName;
  var fresh=InstalledProgramBoundary.InitializeNewInstallation(freshProfile);
  var freshId=fresh.VerifyInitializedLayout();
  check(Guid.TryParseExact(freshId,"N",out var parsed)&&parsed!=Guid.Empty,"fresh install reserves protected root and unique identity");
  check(InstalledProgramBoundary.ReviewInitialized(freshProfile).VerifyInitializedLayout()==freshId,"existing initialized installation retains identity");
  Refuse(()=>InstalledProgramBoundary.InitializeNewInstallation(freshProfile),"existing program root cannot be reinitialized");
  InstalledVersionSelectionCandidate.StageAndSelectReviewedPayload(fresh,null,extracted.Digest,extracted.Source,extracted.Manifest);
  check(InstalledVersionSelectionCandidate.ReviewCurrent(fresh)==extracted.Digest,"fresh initialization and staged installation work together");
  var uninstaller=Path.Combine(fresh.ProgramRoot,"CRC.Uninstall.exe");
  File.WriteAllText(uninstaller,"Synthetic nonexecutable uninstaller fixture");
  var uninstallerHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(uninstaller))).ToLowerInvariant();
  var shortcutFolder=Directory.CreateDirectory(Path.Combine(parent,"crc-shortcut-fixture")).FullName;
  var registryPath=@"Software\CRC.PracticeManager.SyntheticTests-"+Guid.NewGuid().ToString("N");
  using(var hive=Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.CurrentUser,Microsoft.Win32.RegistryView.Registry64))
  {
   using(var registry=hive.CreateSubKey(registryPath,true)??throw new InvalidOperationException("Synthetic registry fixture unavailable."))
   {
    try
    {
     var receiptPath=Path.Combine(fresh.ProgramRoot,"registration-receipt.json");
     var shortcutPath=Path.Combine(shortcutFolder,WindowsRegistrationCandidate.ShortcutName);
     InstalledVersionSelectionCandidate.RegisterReviewedInstallation(fresh,extracted.Digest,uninstallerHash,registry,shortcutFolder);
     check(File.Exists(shortcutPath)&&File.Exists(receiptPath)&&!File.Exists(Path.Combine(fresh.ProgramRoot,"registration-pending.txt")),"registration publishes shortcut and receipt after verification");
     var receipt=System.Text.Json.JsonSerializer.Deserialize<WindowsRegistrationCandidate.Registration>(File.ReadAllBytes(receiptPath))??throw new Exception("Missing registration receipt");
     WindowsRegistrationCandidate.VerifyOwnedRegistration(fresh,registry,shortcutFolder,receipt);
     check(receipt.Identity==freshId&&receipt.Version==extracted.Digest,"registration binds installation identity and exact version");
     Refuse(()=>InstalledVersionSelectionCandidate.RegisterReviewedInstallation(fresh,extracted.Digest,uninstallerHash,registry,shortcutFolder),"existing registration cannot be replaced");
     using(var key=registry.OpenSubKey(WindowsRegistrationCandidate.ProductKey,true)!)
      key.SetValue("Unexpected","unrelated");
     Refuse(()=>WindowsRegistrationCandidate.RemoveOwnedKey(registry,receipt),"unexpected registry value blocks removal");
     using(var key=registry.OpenSubKey(WindowsRegistrationCandidate.ProductKey,true)!)
     {
      check((string?)key.GetValue("Unexpected")=="unrelated","unrelated registry value preserved");
      key.DeleteValue("Unexpected"); // disposable fixture only
     }
     var shortcutBytes=File.ReadAllBytes(shortcutPath);
     File.AppendAllText(shortcutPath,"unexpected");
     Refuse(()=>WindowsRegistrationCandidate.VerifyOwnedRegistration(fresh,registry,shortcutFolder,receipt),"modified shortcut refuses registration ownership");
     File.WriteAllBytes(shortcutPath,shortcutBytes); // disposable fixture only
     Refuse(()=>InstalledVersionSelectionCandidate.StageAndSelectReviewedPayload(fresh,extracted.Digest,upgrade.Digest,upgrade.Source,upgrade.Manifest),"registered installation refuses uncoordinated upgrade");
     Refuse(()=>InstalledVersionSelectionCandidate.RemoveReviewedActiveVersion(fresh,extracted.Digest),"registered installation refuses uncoordinated removal");
     File.AppendAllText(shortcutPath,"unexpected");
     Refuse(()=>InstalledVersionSelectionCandidate.UpgradeRegisteredInstallation(fresh,extracted.Digest,upgrade.Digest,upgrade.Source,upgrade.Manifest,registry,shortcutFolder),"modified shortcut blocks registered upgrade");
     check(InstalledVersionSelectionCandidate.ReviewCurrent(fresh)==extracted.Digest&&!Directory.Exists(fresh.VersionDirectory(upgrade.Digest)),"registration refusal leaves selection and candidate unchanged");
     File.WriteAllBytes(shortcutPath,shortcutBytes); // disposable fixture only
     var receiptBytes=File.ReadAllBytes(receiptPath);
     var registrationPending=Path.Combine(fresh.ProgramRoot,"registration-pending.txt");
     Refuse(()=>InstalledVersionSelectionCandidate.UpgradeRegisteredInstallation(fresh,extracted.Digest,extracted.Digest,extracted.Source,extracted.Manifest,registry,shortcutFolder),"same-version registered upgrade refused");
     check(!File.Exists(registrationPending)&&InstalledVersionSelectionCandidate.ReviewCurrent(fresh)==extracted.Digest,"same-version refusal does not create false interruption hold");
     var existingCandidate=fresh.VersionDirectory(upgrade.Digest);
     WorkspaceConfidentiality.EnsureWorkspaceDirectory(existingCandidate);
     Refuse(()=>InstalledVersionSelectionCandidate.UpgradeRegisteredInstallation(fresh,extracted.Digest,upgrade.Digest,upgrade.Source,upgrade.Manifest,registry,shortcutFolder),"existing candidate directory refuses registered upgrade");
     check(!File.Exists(registrationPending)&&Directory.Exists(existingCandidate),"candidate collision leaves directory intact and no interruption hold");
     Directory.Delete(existingCandidate,false); // disposable fixture only
     File.WriteAllText(receiptPath,System.Text.Encoding.UTF8.GetString(receiptBytes).TrimEnd('}')+",\"Version\":\""+extracted.Digest+"\"}");
     Refuse(()=>InstalledVersionSelectionCandidate.UpgradeRegisteredInstallation(fresh,extracted.Digest,upgrade.Digest,upgrade.Source,upgrade.Manifest,registry,shortcutFolder),"duplicate receipt property refuses registered upgrade");
     check(!File.Exists(registrationPending)&&InstalledVersionSelectionCandidate.ReviewCurrent(fresh)==extracted.Digest,"ambiguous receipt refusal leaves active version and no interruption hold");
     File.WriteAllBytes(receiptPath,receiptBytes); // disposable fixture only
     using(fresh.AcquireExistingLease())
     {
      try{InstalledVersionSelectionCandidate.RemoveRegisteredInstallation(fresh,extracted.Digest,registry,shortcutFolder);throw new Exception("FAIL: registered removal acquired competing lease");}
      catch(IOException){check(true,"registered removal refuses competing lease");}
     }
     InstalledVersionSelectionCandidate.UpgradeRegisteredInstallation(fresh,extracted.Digest,upgrade.Digest,upgrade.Source,upgrade.Manifest,registry,shortcutFolder);
     var upgraded=System.Text.Json.JsonSerializer.Deserialize<WindowsRegistrationCandidate.Registration>(File.ReadAllBytes(receiptPath))??throw new Exception("Missing upgraded receipt");
     WindowsRegistrationCandidate.VerifyOwnedRegistration(fresh,registry,shortcutFolder,upgraded);
     check(upgraded.Version==upgrade.Digest&&InstalledVersionSelectionCandidate.ReviewCurrent(fresh)==upgrade.Digest,"registered upgrade selects new payload and verifies registration");
     check(Directory.Exists(fresh.VersionDirectory(extracted.Digest))&&Directory.EnumerateFiles(fresh.ProgramRoot,"registration-history-*.json").Count()==1,"registered upgrade retains prior payload and registration receipt");
     check(File.ReadAllBytes(Directory.EnumerateFiles(fresh.ProgramRoot,"registration-history-*.json").Single()).SequenceEqual(receiptBytes),"registered upgrade retains exact original receipt bytes");
     var upgradedShortcutBytes=File.ReadAllBytes(shortcutPath);
     File.AppendAllText(shortcutPath,"unexpected");
     Refuse(()=>InstalledVersionSelectionCandidate.RemoveRegisteredInstallation(fresh,upgrade.Digest,registry,shortcutFolder),"modified shortcut blocks registered removal");
     check(File.Exists(shortcutPath)&&InstalledVersionSelectionCandidate.ReviewCurrent(fresh)==upgrade.Digest,"refused removal preserves registered program");
     // Recover only our disposable fixture's known exact shortcut bytes.
     // Capture valid bytes before tampering instead of accepting any new hash.
     using(var key=registry.OpenSubKey(WindowsRegistrationCandidate.ProductKey,false))
      check(key!=null,"refused removal leaves registry intact");
     File.WriteAllBytes(shortcutPath,upgradedShortcutBytes); // disposable fixture only
     check(InstalledVersionSelectionCandidate.RemoveRegisteredInstallation(fresh,upgrade.Digest,registry,shortcutFolder)==17,"registered uninstall removes exact active payload");
     using(var removed=registry.OpenSubKey(WindowsRegistrationCandidate.ProductKey,false))
      check(removed==null&&!File.Exists(shortcutPath)&&!File.Exists(receiptPath),"registered uninstall removes only owned Windows entries");
     check(InstalledVersionSelectionCandidate.ReviewCurrent(fresh)==null&&Directory.Exists(fresh.VersionDirectory(extracted.Digest))&&File.Exists(uninstaller),"registered removal retains earlier version and uninstaller evidence");
     check(Directory.EnumerateFiles(fresh.ProgramRoot,"registration-history-*.json").Count()==2,"registered removal retains receipt history");
     Refuse(()=>WindowsRegistrationCandidate.VerifyOwnedKey(registry,upgraded),"missing registry key refuses ownership");

    }
    finally
    {
     // Exact disposable test key only; no actual Windows Apps registration.
     registry.DeleteSubKey(WindowsRegistrationCandidate.ProductKey,false);
    }
   }
   hive.DeleteSubKey(registryPath,false);
  }
  var integratedProfile=Directory.CreateDirectory(Path.Combine(parent,"integrated-fresh")).FullName;
  var integratedShortcut=Directory.CreateDirectory(Path.Combine(parent,"integrated-shortcuts")).FullName;
  var helperSource=Path.Combine(parent,"synthetic-uninstaller.bin");
  File.WriteAllText(helperSource,"Synthetic nonexecutable uninstaller source");
  var helperHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(helperSource))).ToLowerInvariant();
  var integratedRegistryPath=@"Software\CRC.PracticeManager.SyntheticTests-"+Guid.NewGuid().ToString("N");
  using(var hive=Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.CurrentUser,Microsoft.Win32.RegistryView.Registry64))
  {
   using(var registry=hive.CreateSubKey(integratedRegistryPath,true)??throw new InvalidOperationException("Synthetic registry fixture unavailable."))
   {
    try
    {
     Refuse(()=>InstalledVersionSelectionCandidate.InstallFreshRegistered(integratedProfile,extracted.Digest,extracted.Source,extracted.Manifest,helperSource,new string('0',64),registry,integratedShortcut),"incorrect helper digest refuses fresh install");
     check(!Directory.Exists(Path.Combine(integratedProfile,"Programs","CRC Practice Manager")),"invalid helper leaves program root absent");
     var installed=InstalledVersionSelectionCandidate.InstallFreshRegistered(integratedProfile,extracted.Digest,extracted.Source,extracted.Manifest,helperSource,helperHash,registry,integratedShortcut);
     check(InstalledVersionSelectionCandidate.ReviewCurrent(installed)==extracted.Digest,"integrated fresh install selects verified payload");
     var receipt=System.Text.Json.JsonSerializer.Deserialize<WindowsRegistrationCandidate.Registration>(File.ReadAllBytes(Path.Combine(installed.ProgramRoot,"registration-receipt.json")))!;
     WindowsRegistrationCandidate.VerifyOwnedRegistration(installed,registry,integratedShortcut,receipt);
     check(receipt.UninstallerHash==helperHash&&File.Exists(Path.Combine(integratedShortcut,WindowsRegistrationCandidate.ShortcutName)),"integrated registration binds verified uninstaller and shortcut");
     check(File.ReadAllText(helperSource)=="Synthetic nonexecutable uninstaller source","integrated install preserves helper source");
     check(!File.Exists(Path.Combine(installed.ProgramRoot,"registration-pending.txt")),"integrated registration completes only after readback");
     Refuse(()=>InstalledVersionSelectionCandidate.InstallFreshRegistered(integratedProfile,extracted.Digest,extracted.Source,extracted.Manifest,helperSource,helperHash,registry,integratedShortcut),"fresh install refuses existing registration");

     // Real populated schema54 fixture, confined to disposable roots and
     // registry/shortcut test namespace; no shipped binary is executed.
     var workProjects=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(integratedProfile,"Engineering"));
     var workAdmin=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(integratedProfile,"Administration"));
     var workBackups=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(integratedProfile,"Recovery"));
     var fixtureLaunch=new InstalledReleaseAuthorization.Binding(new string('a',40),extracted.Digest,new string('b',64),"unsigned",helperHash,"unsigned");
     var work=ProductionWorkspaceStartupCandidate.CreateNew(integratedProfile,workProjects,workBackups,fixtureLaunch);
     var owner=work.Service;const string fixturePassword="Synthetic-uninstall-retention-54";
     owner.BootstrapConfiguredFirm("Synthetic retained practice","owner",fixturePassword,"CL","Standard",automaticProjectFolders:true,administrativeRoot:workAdmin,initialProjectRoot:workProjects,initialBackupRoot:workBackups);
     check(owner.Login("owner",fixturePassword),"uninstall fixture initialized with real schema54 records");
     var client=owner.SaveClient(new Client(0,"","Business / Company","Synthetic retained client","","","","","","","","","","","Active"));
     var proposal=owner.CreateProposalIntakeCandidate(new(client,"Retained project","Synthetic site","Synthetic scope",1000m));
     var adminPath=owner.ProvisionAdministrativeFolder("Proposal",proposal,true)!;
     var facts=new ConflictReviewInput("Synthetic city","No","No","No","No","Synthetic current facts");
     owner.RecordProposalConflictReview(proposal,1,null,facts,true);
     var issued=owner.RecordProposalIssued(proposal,1);
     var project=owner.AcceptProposalWithAgreement(proposal,issued,"Signed proposal","test.pdf","%PDF-1.7\nSynthetic agreement\n%%EOF"u8.ToArray(),"Synthetic review",true).ProjectId!.Value;
     owner.ProvisionConfiguredFoldersAfterAcceptance(project);
     var engineeringPath=owner.ReadConfiguredProjectFolder(project)!;
     File.WriteAllText(Path.Combine(engineeringPath,"retained-drawing.txt"),"Synthetic engineering document");
     File.WriteAllText(Path.Combine(adminPath,"retained-contract.txt"),"Synthetic administrative document");
     var managedBackup=owner.CreateManagedBackup();
     check(owner.VerifyManagedBackup(managedBackup.FileName).Projects==1,"populated uninstall fixture has verified backup");
     owner.Logout();
     var retainedRoots=new[]{Path.Combine(integratedProfile,"CRC Practice Manager DATA"),Path.Combine(integratedProfile,"CRC Practice Manager WORKSPACE"),workProjects,workAdmin,workBackups};
     string[] SnapshotRetained()=>retainedRoots.SelectMany(dir=>Directory.EnumerateFileSystemEntries(dir,"*",SearchOption.AllDirectories)).OrderBy(x=>x,StringComparer.Ordinal).Select(x=>Directory.Exists(x)?"DIR "+x:Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(x)))+" "+x).ToArray();
     var retainedBefore=SnapshotRetained();
     check(InstalledVersionSelectionCandidate.RemoveRegisteredInstallation(installed,extracted.Digest,registry,integratedShortcut)==17,"integrated installed version can be removed by registered lifecycle");
     check(retainedBefore.SequenceEqual(SnapshotRetained()),"registered removal preserves all populated workspace files, project/admin documents and backups byte-for-byte");

     var ready=Path.Combine(installed.ProgramRoot,"reinstall-ready.json");
     check(File.Exists(ready),"completed registered removal retains reinstall receipt");
     Refuse(()=>InstalledVersionSelectionCandidate.ReinstallRemovedRegistered(installed,upgrade.Digest,upgrade.Source,upgrade.Manifest,helperHash,registry,integratedShortcut),"different version requires separate recovery qualification");
     Refuse(()=>InstalledVersionSelectionCandidate.ReinstallRemovedRegistered(installed,extracted.Digest,extracted.Source,extracted.Manifest,new string('0',64),registry,integratedShortcut),"reinstall refuses incorrect helper hash");
     check(File.Exists(ready)&&!File.Exists(Path.Combine(installed.ProgramRoot,"registration-pending.txt")),"rejected reinstall preserves removal receipt without interruption marker");
     var retainedManifest=Path.Combine(installed.ProgramRoot,"manifests",extracted.Digest+".json");
     var manifestBytes=File.ReadAllBytes(retainedManifest);
     File.AppendAllText(retainedManifest,"unexpected");
     Refuse(()=>InstalledVersionSelectionCandidate.ReinstallRemovedRegistered(installed,extracted.Digest,extracted.Source,extracted.Manifest,helperHash,registry,integratedShortcut),"reinstall rejects modified retained manifest");
     File.WriteAllBytes(retainedManifest,manifestBytes); // disposable fixture only
     InstalledVersionSelectionCandidate.ReinstallRemovedRegistered(installed,extracted.Digest,extracted.Source,extracted.Manifest,helperHash,registry,integratedShortcut);
     check(InstalledVersionSelectionCandidate.ReviewCurrent(installed)==extracted.Digest&&!File.Exists(ready),"exact reinstall selects payload and retires completed removal receipt");
     check(File.ReadAllBytes(retainedManifest).SequenceEqual(manifestBytes),"reinstall preserves exact retained manifest");
     var reinstalledReceipt=System.Text.Json.JsonSerializer.Deserialize<WindowsRegistrationCandidate.Registration>(File.ReadAllBytes(Path.Combine(installed.ProgramRoot,"registration-receipt.json")))!;
     WindowsRegistrationCandidate.VerifyOwnedRegistration(installed,registry,integratedShortcut,reinstalledReceipt);
     check(reinstalledReceipt.Identity==receipt.Identity,"reinstall preserves installation identity");
     check(retainedBefore.SequenceEqual(SnapshotRetained()),"exact registered reinstall preserves populated workspace and backup bytes");
     var restored=ProductionWorkspaceStartupCandidate.ReopenAuthorizedInstalled(integratedProfile,fixtureLaunch);
     check(restored.Identity==work.Identity&&restored.Service.Login("owner",fixturePassword)&&restored.Service.SearchClients("").Single().Id==client&&restored.Service.ReadAdministrativeFolder("Project",project)==adminPath&&restored.Service.ReadConfiguredProjectFolder(project)==engineeringPath,"reinstalled fixture reopens same company, client and project folders");
     restored.Service.Logout();
     var retainedAfterLogin=SnapshotRetained();

     var newHelper=Path.Combine(parent,"synthetic-uninstaller-v2.bin");
     File.WriteAllText(newHelper,"Synthetic replacement uninstaller source, never executed");
     var newHelperHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(newHelper))).ToLowerInvariant();
     Refuse(()=>InstalledVersionSelectionCandidate.UpgradeRegisteredWithReviewedHelper(installed,extracted.Digest,upgrade.Digest,upgrade.Source,upgrade.Manifest,registry,integratedShortcut,newHelper,new string('0',64)),"replacement helper digest mismatch refuses upgrade");
     check(InstalledVersionSelectionCandidate.ReviewCurrent(installed)==extracted.Digest&&!File.Exists(Path.Combine(installed.ProgramRoot,"registration-pending.txt")),"invalid helper leaves prior selection without interruption");
     Refuse(()=>InstalledVersionSelectionCandidate.UpgradeRegisteredWithReviewedHelper(installed,extracted.Digest,upgrade.Digest,upgrade.Source,upgrade.Manifest,registry,integratedShortcut,receipt.Uninstaller,helperHash),"installed helper cannot be adopted as a replacement source");
     InstalledVersionSelectionCandidate.UpgradeRegisteredWithReviewedHelper(installed,extracted.Digest,upgrade.Digest,upgrade.Source,upgrade.Manifest,registry,integratedShortcut,newHelper,newHelperHash);
     var rotated=System.Text.Json.JsonSerializer.Deserialize<WindowsRegistrationCandidate.Registration>(File.ReadAllBytes(Path.Combine(installed.ProgramRoot,"registration-receipt.json")))!;
     WindowsRegistrationCandidate.VerifyOwnedRegistration(installed,registry,integratedShortcut,rotated);
     check(rotated.Version==upgrade.Digest&&rotated.UninstallerHash==newHelperHash,"upgrade registration binds new helper and new selected payload");
     check(File.ReadAllBytes(rotated.Uninstaller).SequenceEqual(File.ReadAllBytes(newHelper)),"installed helper matches exact replacement source");
     check(File.ReadAllBytes(Directory.EnumerateFiles(installed.ProgramRoot,"helper-history-*.bin").Single()).SequenceEqual(File.ReadAllBytes(helperSource)),"previous helper bytes retained as non-executable-named history");
     check(InstalledVersionSelectionCandidate.RemoveRegisteredInstallation(installed,upgrade.Digest,registry,integratedShortcut)==17,"upgraded installation supports registered removal with replacement helper");
     var newest=Extracted("extract-three");
     var removedManifest=Path.Combine(installed.ProgramRoot,"manifests",upgrade.Digest+".json");
     var removedBytes=File.ReadAllBytes(removedManifest);
     Refuse(()=>InstalledVersionSelectionCandidate.ReinstallRemovedWithReviewedVersion(installed,extracted.Digest,newest.Digest,newest.Source,newest.Manifest,newHelperHash,registry,integratedShortcut),"different-version reinstall refuses stale removed identity");
     Refuse(()=>InstalledVersionSelectionCandidate.ReinstallRemovedWithReviewedVersion(installed,upgrade.Digest,extracted.Digest,extracted.Source,extracted.Manifest,newHelperHash,registry,integratedShortcut),"different-version reinstall refuses previously installed target");
     File.AppendAllText(removedManifest,"unexpected");
     Refuse(()=>InstalledVersionSelectionCandidate.ReinstallRemovedWithReviewedVersion(installed,upgrade.Digest,newest.Digest,newest.Source,newest.Manifest,newHelperHash,registry,integratedShortcut),"different-version reinstall refuses altered removed manifest");
     File.WriteAllBytes(removedManifest,removedBytes); // disposable fixture only
     check(File.Exists(ready)&&!File.Exists(Path.Combine(installed.ProgramRoot,"registration-pending.txt"))&&InstalledVersionSelectionCandidate.ReviewCurrent(installed)==null,"invalid reinstall leaves removal evidence and no active version");
     InstalledVersionSelectionCandidate.ReinstallRemovedWithReviewedVersion(installed,upgrade.Digest,newest.Digest,newest.Source,newest.Manifest,newHelperHash,registry,integratedShortcut);
     var newestReceipt=System.Text.Json.JsonSerializer.Deserialize<WindowsRegistrationCandidate.Registration>(File.ReadAllBytes(Path.Combine(installed.ProgramRoot,"registration-receipt.json")))!;
     WindowsRegistrationCandidate.VerifyOwnedRegistration(installed,registry,integratedShortcut,newestReceipt);
     check(newestReceipt.Identity==receipt.Identity&&newestReceipt.Version==newest.Digest&&newestReceipt.UninstallerHash==newHelperHash,"different-version reinstall preserves identity and verified helper");
     check(!File.Exists(ready)&&File.ReadAllBytes(removedManifest).SequenceEqual(removedBytes)&&InstalledVersionSelectionCandidate.ReviewCurrent(installed)==newest.Digest,"different-version reinstall preserves old manifest and selects exact new payload");
     check(InstalledVersionSelectionCandidate.RemoveRegisteredInstallation(installed,newest.Digest,registry,integratedShortcut)==17,"different-version reinstall supports registered removal");

     check(retainedAfterLogin.SequenceEqual(SnapshotRetained())&&!Directory.Exists(Path.Combine(integratedProfile,"CRC Practice Manager DEV")),"subsequent program-only lifecycle operations preserve populated workspace and never create DEV data");
    }
    finally{registry.DeleteSubKey(WindowsRegistrationCandidate.ProductKey,false);}
   }
   hive.DeleteSubKey(integratedRegistryPath,false);
  }
  var freshMarker=Path.Combine(fresh.ProgramRoot,"installation-identity.txt");
  File.WriteAllText(freshMarker,"invalid identity");
  Refuse(()=>InstalledProgramBoundary.ReviewInitialized(freshProfile),"invalid installation identity refuses reopen");
  check(File.ReadAllText(freshMarker)=="invalid identity","invalid installation identity remains unchanged");
  var collisionProfile=Directory.CreateDirectory(Path.Combine(parent,"collision-install")).FullName;
  var collisionPrograms=Directory.CreateDirectory(Path.Combine(collisionProfile,"Programs")).FullName;
  var collisionRoot=WorkspaceConfidentiality.EnsureWorkspaceDirectory(Path.Combine(collisionPrograms,"CRC Practice Manager"));
  var existing=Path.Combine(collisionRoot,"existing.txt");
  File.WriteAllText(existing,"retain existing");
  Refuse(()=>InstalledProgramBoundary.InitializeNewInstallation(collisionProfile),"existing unmarked program root not adopted");
  check(File.ReadAllText(existing)=="retain existing"&&!File.Exists(Path.Combine(collisionRoot,"program.lock")),"existing program content preserved");
  var interruptedProfile=Directory.CreateDirectory(Path.Combine(parent,"interrupted-install")).FullName;
  var interruptedPrograms=Directory.CreateDirectory(Path.Combine(interruptedProfile,"Programs")).FullName;
  var reservation=Directory.CreateDirectory(Path.Combine(interruptedPrograms,".crc-install-reservation-"+Guid.NewGuid().ToString("N"))).FullName;
  Refuse(()=>InstalledProgramBoundary.InitializeNewInstallation(interruptedProfile),"interrupted first installation refuses replacement reservation");
  check(Directory.Exists(reservation)&&!Directory.Exists(Path.Combine(interruptedPrograms,"CRC Practice Manager")),"interrupted reservation retained without publishing program root");
  check(!Directory.Exists(Path.Combine(freshProfile,"CRC Practice Manager DATA"))&&!Directory.Exists(Path.Combine(freshProfile,"CRC Practice Manager DEV")),"first install creates no business database");


  check(File.Exists(boundary.LeasePath),"coordination file persists after release");
  File.WriteAllText(boundary.LeasePath,"unexpected content");
  Refuse(()=>boundary.AcquireExistingLease(),"unexpected coordination file content refused");
  check(File.ReadAllText(boundary.LeasePath)=="unexpected content","lease refusal does not truncate existing contents");
  check(!Directory.Exists(Path.Combine(profile,"CRC Practice Manager DATA"))&&!Directory.Exists(Path.Combine(profile,"CRC Practice Manager DEV")),"program boundary does not create business or development stores");
 }
}
