using System.Runtime.InteropServices;
using System.Reflection.PortableExecutable;
using System.Runtime.Versioning;
using System.Security.Cryptography;
namespace PracticeManager.Core;

// Read-only candidate. No signing, trust-store modification, process launch
// or production authorization. Both pins must originate outside the package.
// Windows trust provider result and the leaf from that same verified state
// are checked, not merely the presence of an embedded certificate.
internal static class InstallerExecutableAuthenticity
{
 static bool Hex(string? text)=>text is {Length:64}&&text.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
 internal const string Unsigned="unsigned";
 internal static bool IsApprovedPublisherBinding(string? value)=>Hex(value)||value==Unsigned;
 static void Require(bool ok)
 {if(!ok)throw new ArgumentException("Installer executable authenticity requires review.");}
 static string Hash(Stream file)
 {file.Position=0;return Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();}
 // A cooperative read lease prevents ordinary Windows write/delete opens
 // during review. It does not launch a process or protect against an admin,
 // pre-existing writable mapping, or every parent-directory substitution.
 internal sealed class ArtifactLease : IDisposable
 {
  readonly FileStream file;
  readonly string path,expected;
  readonly long length;
  bool disposed;
  internal ArtifactLease(string executable,string expectedSha256)
  {
   Require(Hex(expectedSha256));
   if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Windows trust verification required.");
   path=LocalStoragePath.FilePath(executable,mustExist:true,rejectSidecars:true);
   expected=expectedSha256;
   Require(WorkspaceConfidentiality.HasWorkspaceFileAcl(path));
   file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
   try
   {
    length=file.Length;
    Require(length is >0 and <=1024L*1024*1024);
    ReviewBytes();
   }
   catch{file.Dispose();throw;}
  }
  internal void ReviewBytes()
  {
   ObjectDisposedException.ThrowIf(disposed,this);
   Require(WorkspaceConfidentiality.HasRestrictedDirectoryAcl(Path.GetDirectoryName(path)!)&&
    WorkspaceConfidentiality.HasRestrictedWorkspaceFileHandleAcl(file));
   _=LocalStoragePath.FilePath(path,mustExist:true,rejectSidecars:true);
   Require(file.Length==length&&Hash(file)==expected&&file.Length==length);
  }
  internal void ReviewPublisher(string independentlyTrustedCertificateSha256)
  {
   Require(Hex(independentlyTrustedCertificateSha256));
   ReviewBytes();
   if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException();
   Require(VerifyWindows(file,path)==independentlyTrustedCertificateSha256);
   ReviewBytes();
  }
  // Only used with independently authenticated, explicitly unsigned release
  // metadata. A broken, untrusted or revoked signature never becomes unsigned.
  internal void ReviewAuthorizedPublisher(string approvedBinding)
  {
   if(approvedBinding!=Unsigned){ReviewPublisher(approvedBinding);return;}
   ReviewBytes();
   if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException();
   // Reject any embedded certificate table, including malformed signatures.
   file.Position=0;
   using(var reader=new PEReader(file,PEStreamOptions.LeaveOpen))
   {
    var header=reader.PEHeaders.PEHeader;
    Require(header!=null&&header.CertificateTableDirectory.Size==0&&header.CertificateTableDirectory.RelativeVirtualAddress==0);
   }
   file.Position=0;
   Require(VerifyWindows(file,path,allowUnsigned:true)==Unsigned);
   ReviewBytes();
  }
  public void Dispose()
  {
   if(disposed)return;
   disposed=true;file.Dispose();
  }
 }
 internal static void Review(string executable,string expectedSha256,string independentlyTrustedCertificateSha256)
 {
  Require(Hex(independentlyTrustedCertificateSha256));
  using var lease=new ArtifactLease(executable,expectedSha256);
  lease.ReviewPublisher(independentlyTrustedCertificateSha256);
 }
 internal static void ReviewAuthorized(string executable,string expectedSha256,string approvedBinding)
 {
  Require(IsApprovedPublisherBinding(approvedBinding));
  using var lease=new ArtifactLease(executable,expectedSha256);
  lease.ReviewAuthorizedPublisher(approvedBinding);
 }
 [StructLayout(LayoutKind.Sequential)]
 struct FileInfoNative
 {
  public uint Size;
  public IntPtr Path,Handle,KnownSubject;
 }
 [StructLayout(LayoutKind.Sequential)]
 struct TrustData
 {
  public uint Size;
  public IntPtr Policy,Sip;
  public uint UI,Revocation,Choice;
  public IntPtr File;
  public uint StateAction;
  public IntPtr State,Url;
  public uint Flags,Context;
  public IntPtr SignatureSettings;
 }
 [StructLayout(LayoutKind.Sequential)]
 struct ProviderCertPrefix
 {
  public uint Size;
  public IntPtr Certificate;
 }
 [StructLayout(LayoutKind.Sequential)]
 struct CertContextPrefix
 {
  public uint Encoding;
  public IntPtr Encoded;
  public uint Length;
 }
 [DllImport("wintrust.dll",ExactSpelling=true)]
 [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
 static extern int WinVerifyTrust(IntPtr window,ref Guid action,ref TrustData data);
 [DllImport("wintrust.dll",ExactSpelling=true)]
 [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
 static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
 [DllImport("wintrust.dll",ExactSpelling=true)]
 [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
 static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr provider,uint index,int counterSigner,uint counterIndex);
 [DllImport("wintrust.dll",ExactSpelling=true)]
 [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
 static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer,uint index);
 [SupportedOSPlatform("windows")]
 static string VerifyWindows(FileStream file,string path,bool allowUnsigned=false)
 {
  var action=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
  var nativePath=Marshal.StringToCoTaskMemUni(path);
  IntPtr nativeFile=IntPtr.Zero;
  try
  {
   nativeFile=Marshal.AllocHGlobal(Marshal.SizeOf<FileInfoNative>());
   var info=new FileInfoNative{Size=(uint)Marshal.SizeOf<FileInfoNative>(),Path=nativePath,Handle=file.SafeFileHandle.DangerousGetHandle()};
   Marshal.StructureToPtr(info,nativeFile,false);
   var data=new TrustData{Size=(uint)Marshal.SizeOf<TrustData>(),UI=2,Revocation=1,Choice=1,File=nativeFile,StateAction=1,
    // Whole-chain revocation, cached only; no fallback to disabled revocation.
    // Lifetime signing and MD2/MD4 rejection. No UI and no network retrieval.
    Flags=0x40|0x800|0x1000|0x2000};
   try
   {
    var status=WinVerifyTrust(new IntPtr(-1),ref action,ref data);
    // TRUST_E_NOSIGNATURE is the sole permitted unsigned observation, only
    // when explicitly authorized and the PE certificate table is absent.
    if(allowUnsigned)
    {
     Require(status==unchecked((int)0x800B0100));
     return Unsigned;
    }
    Require(status==0&&data.State!=IntPtr.Zero);
    var provider=WTHelperProvDataFromStateData(data.State);Require(provider!=IntPtr.Zero);
    var signer=WTHelperGetProvSignerFromChain(provider,0,0,0);Require(signer!=IntPtr.Zero);
    var leaf=WTHelperGetProvCertFromChain(signer,0);Require(leaf!=IntPtr.Zero);
    var cert=Marshal.PtrToStructure<ProviderCertPrefix>(leaf);
    Require(cert.Size>=Marshal.SizeOf<ProviderCertPrefix>()&&cert.Certificate!=IntPtr.Zero);
    var context=Marshal.PtrToStructure<CertContextPrefix>(cert.Certificate);
    Require(context.Encoded!=IntPtr.Zero&&context.Length is >0 and <=65536);
    var bytes=new byte[(int)context.Length];Marshal.Copy(context.Encoded,bytes,0,bytes.Length);
    return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
   }
   finally
   {
    data.StateAction=2;
    Require(WinVerifyTrust(new IntPtr(-1),ref action,ref data)==0);
    GC.KeepAlive(file);
   }
  }
  finally
  {
   if(nativeFile!=IntPtr.Zero)Marshal.FreeHGlobal(nativeFile);
   Marshal.FreeCoTaskMem(nativePath);
  }
 }
}
