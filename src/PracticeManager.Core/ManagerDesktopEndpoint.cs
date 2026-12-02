using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace PracticeManager.Core;

// Windows-packaged Manager Desktop only. Discover via OS-owned TCP tables;
// never spray an API token over local ports or accept a process name alone.
internal static class ManagerDesktopEndpoint
{
 internal const string PackageFamily="Manager_0pfjnqdp216hg";
 internal sealed record Resolution(string Outcome,string? Endpoint=null);
 internal sealed record TcpRow(uint State,uint LocalAddress,int LocalPort,uint RemoteAddress,int RemotePort,uint Pid);
 const uint Loopback=0x0100007f;
 const uint QueryLimitedInformation=0x1000;
 [DllImport("iphlpapi.dll",ExactSpelling=true)]
 static extern uint GetExtendedTcpTable(IntPtr table,ref uint size,[MarshalAs(UnmanagedType.Bool)]bool order,uint family,int tableClass,uint reserved);
 [DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true)]
 static extern SafeProcessHandle OpenProcess(uint access,[MarshalAs(UnmanagedType.Bool)]bool inherit,uint pid);
 [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
 static extern int GetPackageFamilyName(SafeProcessHandle process,ref uint length,StringBuilder? name);
 [DllImport("kernel32.dll",EntryPoint="QueryFullProcessImageNameW",CharSet=CharSet.Unicode,SetLastError=true)]
 [return:MarshalAs(UnmanagedType.Bool)]
 static extern bool QueryFullProcessImageName(SafeProcessHandle process,uint flags,StringBuilder path,ref uint size);
 [DllImport("kernel32.dll",ExactSpelling=true)]
 [return:MarshalAs(UnmanagedType.Bool)]
 static extern bool ProcessIdToSessionId(uint pid,out uint session);
 static bool Trusted(uint pid)
 {
  if(pid==0||!ProcessIdToSessionId(pid,out var session)||!ProcessIdToSessionId((uint)Environment.ProcessId,out var current)||session!=current)return false;
  using var handle=OpenProcess(QueryLimitedInformation,false,pid);
  if(handle.IsInvalid)return false;
  uint length=0;
  if(GetPackageFamilyName(handle,ref length,null)!=122||length<2||length>512)return false;
  var name=new StringBuilder((int)length);
  if(GetPackageFamilyName(handle,ref length,name)!=0||!string.Equals(name.ToString(),PackageFamily,StringComparison.OrdinalIgnoreCase))return false;
  uint chars=32768;var path=new StringBuilder((int)chars);
  if(!QueryFullProcessImageName(handle,0,path,ref chars))return false;
  var file=path.ToString();
  var apps=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WindowsApps")+Path.DirectorySeparatorChar;
  if(!file.StartsWith(apps,StringComparison.OrdinalIgnoreCase)||!string.Equals(Path.GetFileName(file),"ManagerServer.exe",StringComparison.OrdinalIgnoreCase))return false;
  var relative=file[apps.Length..];var first=relative.Split(Path.DirectorySeparatorChar)[0];
  return first.StartsWith("Manager_",StringComparison.OrdinalIgnoreCase)&&first.EndsWith("__0pfjnqdp216hg",StringComparison.OrdinalIgnoreCase);
 }
 static int Port(uint n)=>(int)(((n&255)<<8)|((n>>8)&255));
 static TcpRow[] ReadTable()
 {
  uint size=0;
  if(GetExtendedTcpTable(IntPtr.Zero,ref size,false,2,5,0)!=122)throw new IOException("TCP ownership table unavailable.");
  for(int i=0;i<3;i++){
   if(size<4||size>16*1024*1024)throw new IOException("Invalid TCP table size.");
   var buffer=Marshal.AllocHGlobal((int)size);
   try{
    var allocated=size;var result=GetExtendedTcpTable(buffer,ref size,false,2,5,0);
    if(result==122)continue;
    if(result!=0||size>allocated||size<4)throw new IOException("TCP ownership table unavailable.");
    int count=Marshal.ReadInt32(buffer);
    if(count<0||count>(size-4)/24)throw new IOException("Invalid TCP ownership count.");
    var rows=new TcpRow[count];
    for(int row=0;row<count;row++){
     int at=4+row*24;
     uint V(int offset)=>unchecked((uint)Marshal.ReadInt32(buffer,at+offset));
     rows[row]=new(V(0),V(4),Port(V(8)),V(12),Port(V(16)),V(20));
    }
    return rows;
   }finally{Marshal.FreeHGlobal(buffer);}
  }
  throw new IOException("TCP ownership table changed.");
 }
 internal static Resolution Select(IEnumerable<TcpRow> rows,Func<uint,bool> trusted)
 {
  var listeners=rows.Where(r=>r.State==2&&(r.LocalAddress==Loopback||r.LocalAddress==0)&&r.LocalPort>0&&r.LocalPort<=65535).ToArray();
  var candidates=listeners.Where(r=>trusted(r.Pid)).Select(r=>r.LocalPort).Distinct().ToArray();
  if(candidates.Length==0)return new("ManagerNotRunningOrUnverified");
  if(candidates.Length!=1||listeners.Where(r=>r.LocalPort==candidates[0]).Any(r=>!trusted(r.Pid)))return new("ManagerEndpointAmbiguous");
  return new("Connected",$"http://127.0.0.1:{candidates[0]}/api2");
 }
 internal static Resolution Discover()
 {
  if(!OperatingSystem.IsWindows())return new("ManagerDiscoveryUnavailable");
  try{return Select(ReadTable(),Trusted);}
  catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception){return new("ManagerDiscoveryUnavailable");}
 }
 internal static bool OwnsConnectedPeer(IEnumerable<TcpRow> rows,int serverPort,int clientPort,Func<uint,bool> trusted)
 {
  var peers=rows.Where(r=>r.State==5&&r.LocalAddress==Loopback&&r.RemoteAddress==Loopback&&r.LocalPort==serverPort&&r.RemotePort==clientPort).ToArray();
  return peers.Length==1&&trusted(peers[0].Pid);
 }
 // Verify the actual server-side established TCP tuple before giving HTTP
 // access to the socket. A listener check alone has a port-reuse race.
 internal static async ValueTask<Stream> ConnectVerifiedAsync(int port,CancellationToken ct)
 {
  if(!OperatingSystem.IsWindows())throw new IOException("Manager discovery unavailable.");
  var selection=Discover();
  if(selection.Endpoint!=$"http://127.0.0.1:{port}/api2")throw new IOException("Manager endpoint changed or is unverified.");
  var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);
  try{
   await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback,port),ct).ConfigureAwait(false);
   var local=(IPEndPoint)socket.LocalEndPoint!;
   for(int attempt=0;attempt<4;attempt++){
    ct.ThrowIfCancellationRequested();
    if(OwnsConnectedPeer(ReadTable(),port,local.Port,Trusted))return new NetworkStream(socket,ownsSocket:true);
    await Task.Delay(50,ct).ConfigureAwait(false);
   }
   throw new IOException("Manager TCP peer unverified.");
  }catch{socket.Dispose();throw;}
 }
}
