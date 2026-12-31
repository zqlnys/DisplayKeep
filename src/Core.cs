using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Security.Cryptography;
using System.ComponentModel;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("DisplayKeep · 远程显示助手")]
[assembly: AssemblyDescription("在 Windows 远程桌面断开时自动请求系统和显示器保持唤醒")]
[assembly: AssemblyVersion("2.3.0.0")]
[assembly: AssemblyFileVersion("2.3.0.0")]

namespace DisplayKeep {
internal static class App {
    internal static readonly string Exe = Assembly.GetExecutingAssembly().Location;
    internal static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DisplayKeep");
    internal static readonly string ToolsDir = Path.Combine(Home,"Tray");
    internal static readonly string Cmd = Path.Combine(ToolsDir,"不休眠.cmd");
    internal static readonly string LogFile = Path.Combine(Home,"events.log");
    internal static readonly int Session = Process.GetCurrentProcess().SessionId;
    internal static readonly string Sid = WindowsIdentity.GetCurrent().User.Value;
    internal static readonly string Key = @"Local\DisplayKeep." + Sid + ".";
    internal const string Title = "远程显示助手";
    internal static bool Admin { get { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } }
    internal static void Log(string text) {
        try {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text;
            Console.WriteLine(line);
            using (Mutex gate = new Mutex(false,Key + "log")) {
                try { if (!gate.WaitOne(1800)) return; } catch (AbandonedMutexException) {}
                try {
                    Directory.CreateDirectory(Home);
                    if (File.Exists(LogFile) && new FileInfo(LogFile).Length > 256*1024) {
                        File.Copy(LogFile,LogFile+".1",true);
                        File.WriteAllText(LogFile,"",Encoding.UTF8);
                    }
                    File.AppendAllText(LogFile,line + Environment.NewLine,Encoding.UTF8);
                } finally { gate.ReleaseMutex(); }
            }
        } catch { }
    }
    internal static byte[] Data(string name) {
        using (Stream s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) {
            if (s == null) throw new IOException("缺少内置文件 " + name);
            using (MemoryStream b = new MemoryStream()) { s.CopyTo(b); return b.ToArray(); }
        }
    }
    internal static string Hash(byte[] data) {
        using (SHA256 h=SHA256.Create()) { return BitConverter.ToString(h.ComputeHash(data)).Replace("-",""); }
    }
    internal static void WriteNew(string path,byte[] data) {
        using (FileStream f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)) { f.Write(data,0,data.Length); }
    }
    internal static void CheckOrWrite(string file, byte[] contents) {
        if (!File.Exists(file)) WriteNew(file,contents);
        if (Hash(File.ReadAllBytes(file))!=Hash(contents)) throw new IOException("已有同名文件且内容不同，已保留原文件。\n" + file);
    }
    internal static void Prepare() {
        Directory.CreateDirectory(Home);
        if ((new DirectoryInfo(Home).Attributes & FileAttributes.ReparsePoint)!=0) throw new IOException("保活目录不能是链接。");
        Directory.CreateDirectory(ToolsDir);
        if ((new DirectoryInfo(ToolsDir).Attributes & FileAttributes.ReparsePoint)!=0) throw new IOException("命令目录不能是链接。");
        CheckOrWrite(Cmd,Data("AwakeCmd"));
        CheckOrWrite(Path.Combine(ToolsDir,"VDD-LICENSE.txt"),Data("VddLicense"));
    }
    // Use the caller's interactive session only. Never run CMD as an administrator or service.
    internal static void NeedUser() {
        if (Admin || Session==0) throw new InvalidOperationException("请使用日常账户打开托盘。只有配置控制台权限和更改虚拟屏需要管理员确认。");
    }
    [DllImport("wtsapi32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern bool WTSQuerySessionInformation(IntPtr server,int session,int info,out IntPtr buffer,out int length);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr p);
    [DllImport("kernel32.dll",SetLastError=true)] internal static extern uint SetThreadExecutionState(uint flags);
    internal static int State() {
        IntPtr p; int bytes;
        if (!WTSQuerySessionInformation(IntPtr.Zero,Session,8,out p,out bytes)) return -1;
        try { return bytes<4 ? -1 : Marshal.ReadInt32(p); } finally { WTSFreeMemory(p); }
    }
    internal static bool HasEvent(string key) {
        EventWaitHandle h; if(!EventWaitHandle.TryOpenExisting(Key+key,out h))return false;
        h.Dispose();return true;
    }
    internal static bool Held { get {return HasEvent("v2.release");} }
    internal static void Release() {
        EventWaitHandle h;
        if (EventWaitHandle.TryOpenExisting(Key+"v2.release",out h)) using (h) { h.Set(); }
    }
    const string HookKey=@"Software\DisplayKeep";
    internal static bool AutoReturn {
        get {
            object flag=Registry.GetValue(@"HKEY_CURRENT_USER\"+HookKey,"ReturnOwnRdpToConsole",0);
            return flag is int && (int)flag==1;
        }
        set {
            NeedUser();
            using(var k=Registry.CurrentUser.CreateSubKey(HookKey))
                k.SetValue("ReturnOwnRdpToConsole",value?1:0,RegistryValueKind.DWord);
        }
    }
    // An authorized handoff is part of this disconnect interval. Keep the
    // original power request until the user's desktop reconnects over RDP.
    internal static int PowerState() {
        int state=State();
        if((state==0 || state==1) && HasEvent("v2.localpower") && new WindowsDesktop().Local)return 4;
        return state;
    }
    internal static string Extra {
        get { return Registry.GetValue(@"HKEY_CURRENT_USER\"+HookKey,"Command",null) as string; }
    }
    static string CheckExtra(string path) {
        if (!Path.IsPathRooted(path) || !String.Equals(Path.GetExtension(path),".cmd",StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(@"\\") || !File.Exists(path) || new FileInfo(path).Length>4194304
            || String.Equals(path,Cmd,StringComparison.OrdinalIgnoreCase) || String.Equals(path,Path.Combine(Home,"不休眠.cmd"),StringComparison.OrdinalIgnoreCase)
            || new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)
            throw new IOException("请选择本地硬盘上不超过 4 MB 的其他 CMD 文件。");
        return Hash(File.ReadAllBytes(path));
    }
    internal static void SetExtra(string path) {
        NeedUser();
        string digest=path==null ? null:CheckExtra(path);
        using(var k=Registry.CurrentUser.CreateSubKey(HookKey)) {
            k.DeleteValue("Command",false); k.DeleteValue("Digest",false);
            if (path!=null) { k.SetValue("Digest",digest); k.SetValue("Command",path); }
        }
        Log(path==null ? "已取消附加命令。" : "已选择附加命令 · "+Path.GetFileName(path));
    }
    internal static void StartExtra() {
        try {
            string path=Extra; if(String.IsNullOrEmpty(path)) return;
            if (CheckExtra(path)!=(Registry.GetValue(@"HKEY_CURRENT_USER\"+HookKey,"Digest",null) as string)) {
                Log("附加命令已改变，已跳过。请重新选择文件。"); return;
            }
            var p=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),"/d /q /v:off /s /c \"\"%DISPLAYKEEP_EXTRA_CMD%\"\"");
            p.EnvironmentVariables["DISPLAYKEEP_EXTRA_CMD"]=path;
            p.WorkingDirectory=Path.GetDirectoryName(path);
            p.UseShellExecute=false; p.CreateNoWindow=true; p.WindowStyle=ProcessWindowStyle.Hidden;
            using (Process h=Process.Start(p)) { Log("已启动附加命令 · "+Path.GetFileName(path)); }
        } catch (Exception ex) { Log("已跳过附加命令 · "+ex.Message); }
    }
    internal static bool ScreenOn {
        get {return Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\"+HookKey,"KeepDisplay",1)??1)!=0;}
        set {using(var k=Registry.CurrentUser.CreateSubKey(HookKey))k.SetValue("KeepDisplay",value?1:0,RegistryValueKind.DWord);}
    }
    static bool ParentAlive() {
        int id;
        if(!int.TryParse(Environment.GetEnvironmentVariable("DISPLAYKEEP_OWNER"),out id))return false;
        return HasEvent("owner."+id);
    }
    internal static int Hold() {
        NeedUser();
        bool test=Environment.GetEnvironmentVariable("DISPLAYKEEP_SELFTEST")=="1";
        string role=test ? "测试" : "远程断开";
        if (!test && (!ParentAlive() || PowerState()!=4)) return 0;
        bool created;
        using (var single=new Mutex(false,Key+(test?"v2.test":"v2.hold"),out created)) {
            if (!created) { Log(role+" · 已有保活进程，不重复启动。"); return test ? 3 : 0; }
            // Keep this request on one live thread, and release it on the same thread.
            bool screen=ScreenOn;
            if (SetThreadExecutionState(screen?0x80000003u:0x80000001u)==0) throw new InvalidOperationException("系统拒绝了唤醒请求。");
            try {
                using (var stop=new EventWaitHandle(false,EventResetMode.ManualReset,Key+(test?"v2.test-release":"v2.release"))) {
                    Log(role+" · 不休眠.cmd 已运行，已请求"+(screen?"系统和屏幕":"系统")+"保持唤醒。");
                    if (test) { Thread.Sleep(2200); return 0; }
                    int badQueries=0;
                    while (!stop.WaitOne(850)) {
                        if(!ParentAlive()) break;
                        int state=PowerState();
                        if (state==0 || state==1) break;
                        if (state!=4) { if (++badQueries>=10) break; } else badQueries=0;
                        bool next=ScreenOn;
                        if(next!=screen) {
                            if(SetThreadExecutionState(next?0x80000003u:0x80000001u)==0) throw new InvalidOperationException("更新屏幕唤醒请求失败。");
                            screen=next;
                        }
                    }
                }
            } finally {
                SetThreadExecutionState(0x80000000u);
                Log(role+" · 已释放本次唤醒请求。");
            }
        }
        return 0;
    }
    internal static int Dispatch(bool test) {
        NeedUser();
        Prepare();
        if (!File.Exists(Cmd) || Hash(Data("AwakeCmd"))!=Hash(File.ReadAllBytes(Cmd)))
            throw new IOException("保活程序或 CMD 缺失，或 CMD 与内置版本不同。已停止运行。");
        if (!test && PowerState()!=4) { Log("连接已恢复，跳过过期事件。"); return 0; }
        var p = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),"/d /q /v:off /c .\\不休眠.cmd");
        p.WorkingDirectory=ToolsDir;
        p.CreateNoWindow=true;
        p.UseShellExecute=false;
        p.WindowStyle=ProcessWindowStyle.Hidden;
        p.EnvironmentVariables["DISPLAYKEEP_SELFTEST"]=test ? "1" : "0";
        p.EnvironmentVariables["DISPLAYKEEP_OWNER"]=Process.GetCurrentProcess().Id.ToString();
        p.EnvironmentVariables["DISPLAYKEEP_EXE"]=Exe;
        using (Process h=Process.Start(p)) {
            h.WaitForExit();
            if (h.ExitCode!=0) Log("不休眠.cmd 返回代码 "+h.ExitCode);
            return h.ExitCode;
        }
    }
    [STAThread]
    static int Main(string[] args) {
        string command=args.Length==0 ? "--panel" : args[0];
        bool driver=command=="--add-display"||command=="--remove-display";
        bool setup=command=="--authorize-console"||command=="--revoke-console";
        try {
            if (driver) return MonitorDriver.Manage(command=="--add-display");
            if (setup && args.Length==1) return ConsoleAccess.Manage(command=="--authorize-console");
            switch (command) {
                case "--test": return Dispatch(true);
                case "--hold": return Hold();
                case "--quit": return Trigger.Signal("quit")?0:2;
                case "--watch":
                case "--tray":
                case "--panel": NeedUser(); return Dashboard.Run(command!="--panel");
                case "--status":
                    Console.WriteLine("SESSION={0} STATE={1} ADMIN={2} HELD={3}",Session,State(),Admin,Held);
                    Console.WriteLine("TRAY={0} ICON={1} WTS={2} STARTUP={3}",HasEvent("show"),HasEvent("icon"),HasEvent("wts"),Trigger.Startup);
                    Console.WriteLine("RETURN_ENABLED={0} RETURN_CONFIRMED={1} ON_CONSOLE={2}",AutoReturn,HasEvent("v2.returned"),new WindowsDesktop().Local);
                    var sample=new WindowsDesktop().Own();
                    Console.WriteLine("RDP_READY={0} PROTOCOL={1} LOCK_FLAG={2}",HasEvent("v2.ready"),sample==null?-1:sample.Protocol,sample==null?-1:sample.Lock);
                    Console.WriteLine("CONSOLE_PERMISSION="+ConsoleAccess.Inspect());
                    Console.WriteLine("DIRECT_AWAKE={0} LOCAL_DESKTOP={1}",HasEvent(DesktopSharing.Marker),DesktopSharing.Read(new WindowsDesktop()));
                    Console.WriteLine("DISPLAY="+MonitorDriver.Describe());
                    MonitorDriver.Verify(); Console.WriteLine("DRIVER_PAYLOAD=OK"); return 0;
                default: return 2;
            }
        } catch (Exception e) {
            string message=e.GetBaseException().Message+"  (0x"+e.HResult.ToString("X8")+")";
            if (!driver && !setup) Log("操作失败 · "+message);
            if (command=="--panel"||driver||setup) MessageBox.Show(message,Title,MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 1;
        }
    }
}
}
