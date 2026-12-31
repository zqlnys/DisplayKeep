using System;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DisplayKeep {
// Each login session keeps its own small state machine. A repeated WTS notification or a
// polling tick for the same disconnected interval must not run the user's script twice.
internal sealed class SessionCycle {
    internal bool Away;
    internal int Generation;
    internal bool ExtraStarted;
    // When a user moves from the console into RDP, Windows transiently
    // reports Disconnected. Don't start CMD or a hook on that transition.
    bool leavingConsole;
    internal void Notice(int kind) {
        if(kind==2)leavingConsole=true;
        else if(kind==1 || (kind>=3 && kind<=6))leavingConsole=false;
    }
    internal int PowerState(int state) {
        if(state==0 || state==1)leavingConsole=false;
        return leavingConsole && state==4 ? 0 : state;
    }
    internal bool Read(int state) {
        if(state==4 && !Away){ Away=true; ++Generation; ExtraStarted=false; return true; }
        if((state==0 || state==1) && Away){ Away=false; ++Generation; return true; }
        return false;
    }
    internal bool TakeExtra(bool held) {
        if(!Away || !held || ExtraStarted)return false;
        ExtraStarted=true;return true;
    }
}
internal sealed class Trigger : NativeWindow,IDisposable {
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName="DisplayKeep";
    static string StartupCmd {get{return "\""+App.Exe+"\" --tray";}}
    internal static bool Startup {
        get {
            try{using(var k=Registry.CurrentUser.OpenSubKey(RunKey))return k!=null && String.Equals(k.GetValue(RunName) as string,StartupCmd,StringComparison.OrdinalIgnoreCase);}
            catch(System.Security.SecurityException){return false;}
            catch(UnauthorizedAccessException){return false;}
        }
        set {
            App.NeedUser();
            using(var k=Registry.CurrentUser.CreateSubKey(RunKey)) {
                string found=k.GetValue(RunName) as string;
                if(found!=null && !String.Equals(found,StartupCmd,StringComparison.OrdinalIgnoreCase) &&
                   !String.Equals(found,"\""+App.Exe+"\" --watch",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("另一个位置已有同名启动项，现有设置已保留。");
                if(value) k.SetValue(RunName,StartupCmd,RegistryValueKind.String);
                else k.DeleteValue(RunName,false);
            }
        }
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct TrayData {
        public int Size; public IntPtr Window; public int Id,Flags,Message; public IntPtr Image;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Tip;
        public int State,StateMask;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)] public string Info;
        public int Timeout;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string Title;
        public int InfoFlags; public Guid GuidItem; public IntPtr BalloonIcon;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern bool Shell_NotifyIcon(int op,ref TrayData data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int RegisterWindowMessage(string text);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool AppendMenu(IntPtr m,uint flags,UIntPtr id,string text);
    [DllImport("user32.dll")] static extern int TrackPopupMenuEx(IntPtr m,uint flags,int x,int y,IntPtr hwnd,IntPtr args);
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr m);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,int msg,IntPtr wp,IntPtr lp);
    [DllImport("wtsapi32.dll",SetLastError=true)] static extern bool WTSRegisterSessionNotification(IntPtr hwnd,int flags);
    [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(IntPtr hwnd);
    const int IconMessage=0x8123;
    readonly int recreated=RegisterWindowMessage("TaskbarCreated");
    readonly Icon idle,active;
    readonly Action<bool,bool> show;
    readonly Action sharePage;
    readonly Action quit;
    readonly Dispatcher dispatcher=Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer pulse=new DispatcherTimer(DispatcherPriority.Normal);
    readonly SessionCycle cycle=new SessionCycle();
    internal readonly DesktopSharing Sharing=new DesktopSharing();
    readonly EventWaitHandle owner,open,exit;
    EventWaitHandle iconMark,wtsMark,consolePower,consoleOpen,readyMark;
    internal readonly ReturnController Return=new ReturnController(new WindowsDesktop(),App.Log,App.AutoReturn,delegate {
        var setting=ConsoleAccess.Inspect();
        return setting==ConsoleRight.Managed || setting==ConsoleRight.Available;
    });
    bool disposed,connectedIcon,registered,lastHeld;
    Task<int> running;
    DateTime retryAt=DateTime.MinValue, nextShell=DateTime.MinValue;
    int attempt;
    internal DateTime Since {get;private set;}
    internal bool HasIcon {get{return connectedIcon;}}
    internal bool Registered {get{return registered;}}
    internal bool Failed {get{return cycle.Away && running==null && attempt>0 && !App.Held;}}
    internal static bool Signal(string name) {
        EventWaitHandle e;
        if(!EventWaitHandle.TryOpenExisting(App.Key+name,out e)) return false;
        using(e){e.Set();}return true;
    }
    internal Trigger(Action<bool,bool> display,Action shutdown,Action share) {
        show=display; quit=shutdown;sharePage=share;
        CreateHandle(new CreateParams{ Caption="DisplayKeep.Tray",Style=0,ExStyle=0x80 });
        owner=new EventWaitHandle(false,EventResetMode.ManualReset,App.Key+"owner."+Process.GetCurrentProcess().Id);
        open=new EventWaitHandle(false,EventResetMode.AutoReset,App.Key+"show");
        exit=new EventWaitHandle(false,EventResetMode.AutoReset,App.Key+"quit");
        idle=LoadIcon("app.ico"); active=LoadIcon("live.ico");
        pulse.Interval=TimeSpan.FromMilliseconds(750);
        pulse.Tick+=delegate{Tick();};
        Register(); IconUpdate(false);
        App.Log("托盘已启动"+(registered?"，正在监听远程桌面。":"，正在检查远程连接状态。"));
        pulse.Start(); Tick();
    }
    static Icon LoadIcon(string name) {
        using(var s=new System.IO.MemoryStream(App.Data(name)))
        using(var temp=new Icon(s,SystemInformation.SmallIconSize)) return (Icon)temp.Clone();
    }
    void Register() {
        if(!registered && WTSRegisterSessionNotification(Handle,0)) {
            registered=true;wtsMark=new EventWaitHandle(false,EventResetMode.ManualReset,App.Key+"wts");
        }
    }
    void UpdateReturn(int notice) {
        Sharing.Check(notice);
        bool previous=Return.PreservePower,local=Return.LocalOpen;
        try {
            bool setting=App.AutoReturn;
            if(setting!=Return.Enabled)Return.Enable(setting);
            if(notice!=0)Return.Notice(notice);
            else Return.Check();
        }catch(Exception ex){Return.Failed(ex);}
        if(Return.PreservePower && consolePower==null)
            consolePower=new EventWaitHandle(false,EventResetMode.ManualReset,App.Key+"v2.localpower");
        if(!Return.PreservePower && consolePower!=null){consolePower.Dispose();consolePower=null;}
        if(Return.LocalOpen && consoleOpen==null)
            consoleOpen=new EventWaitHandle(false,EventResetMode.ManualReset,App.Key+"v2.returned");
        if(!Return.LocalOpen && consoleOpen!=null){consoleOpen.Dispose();consoleOpen=null;}
        if(Return.Ready && readyMark==null)
            readyMark=new EventWaitHandle(false,EventResetMode.ManualReset,App.Key+"v2.ready");
        if(!Return.Ready && readyMark!=null){readyMark.Dispose();readyMark=null;}
        if(previous!=Return.PreservePower || local!=Return.LocalOpen || notice!=0)nextShell=DateTime.MinValue;
    }
    TrayData Data(bool held) {
        string label=Sharing.Active?"共享保活中 · 本机桌面":Return.LocalOpen?"已交回本机 · 桌面已解锁":Return.Waiting?"正在交回本机":held?"正在保持唤醒":(Failed?"唤醒失败，正在重试":"正在监听远程桌面");
        return new TrayData{Size=Marshal.SizeOf(typeof(TrayData)),Window=Handle,Id=1,Flags=7,Message=IconMessage,
            Image=(held?active:idle).Handle,Tip=App.Title+"  ·  "+label};
    }
    internal void RefreshIcon(){IconUpdate(App.Held || Sharing.Active);}
    void IconUpdate(bool held) {
        var data=Data(held);
        bool ok=Shell_NotifyIcon(1,ref data) || Shell_NotifyIcon(0,ref data);
        if(ok && iconMark==null) iconMark=new EventWaitHandle(false,EventResetMode.ManualReset,App.Key+"icon");
        if(!ok && iconMark!=null){iconMark.Dispose();iconMark=null;}
        connectedIcon=ok; lastHeld=held;
        nextShell=DateTime.UtcNow.AddSeconds(ok?35:4);
    }
    void Menu() {
        IntPtr m=CreatePopupMenu(); if(m==IntPtr.Zero)return;
        int action=0;
        try {
            AppendMenu(m,0,(UIntPtr)1,"打开远程显示助手(&O)");
            AppendMenu(m,0,(UIntPtr)5,"共享本机桌面(&D)");
            if(Sharing.Active)AppendMenu(m,0,(UIntPtr)6,"停止共享保活(&P)");
            AppendMenu(m,0,(UIntPtr)2,"运行记录(&L)");
            AppendMenu(m,0x800,UIntPtr.Zero,null);
            AppendMenu(m,Startup?8u:0u,(UIntPtr)3,"登录时启动(&S)");
            AppendMenu(m,0x800,UIntPtr.Zero,null);
            AppendMenu(m,0,(UIntPtr)4,"退出(&X)");
            SetForegroundWindow(Handle);
            var p=Cursor.Position;
            action=TrackPopupMenuEx(m,0x100|0x2|0x20|0x8,p.X,p.Y,Handle,IntPtr.Zero);
            PostMessage(Handle,0,IntPtr.Zero,IntPtr.Zero);
        } finally { DestroyMenu(m); }
        if(action==1||action==2) show(action==2,true);
        if(action==3) {
            try{Startup=!Startup;}catch(Exception e){MessageBox.Show(e.Message,App.Title);}
        }
        if(action==4)quit();
        if(action==5)sharePage();
        if(action==6){Sharing.Stop("从托盘停止");RefreshIcon();}
    }
    protected override void WndProc(ref Message m) {
        if (!disposed && owner!=null) {
            if(m.Msg==recreated && recreated!=0) {nextShell=DateTime.MinValue;}
            if(m.Msg==IconMessage) {
                int id=(int)(m.LParam.ToInt64()&0xFFFF);
                if(id==0x202 || id==0x400 || id==0x401) show(false,true);
                else if(id==0x205 || id==0x7b) Menu();
                return;
            }
            if(m.Msg==0x02B1 && m.LParam.ToInt32()==App.Session) {
                int kind=m.WParam.ToInt32();
                cycle.Notice(kind);
                UpdateReturn(kind);
                if(kind==3 || (kind==1 && !Return.PreservePower)) { cycle.Read(0); App.Release(); }
                if((kind>=1 && kind<=8) || kind==15) {
                    nextShell=DateTime.MinValue;
                    dispatcher.BeginInvoke(new Action(Tick));
                }
            }
        }
        base.WndProc(ref m);
    }
    void Tick() {
        if(disposed)return;
        if(exit.WaitOne(0)){quit();return;}
        if(open.WaitOne(0))show(false,false);
        DateTime now=DateTime.UtcNow;
        if(now>=nextShell) Register();
        UpdateReturn(0);
        int state=cycle.PowerState(App.PowerState()); bool held=App.Held;
        if(cycle.Read(state)) {
            attempt=0;retryAt=DateTime.MinValue;
            if(!cycle.Away)App.Release();
        }
        if(running!=null && running.IsCompleted) {
            if(running.IsFaulted) App.Log("启动命令失败 · "+running.Exception.GetBaseException().Message);
            running=null;
        }
        if(state==4 && !held && running==null && now>=retryAt) {
            ++attempt;
            retryAt=now.AddSeconds(attempt==1?3:30);
            running=Task.Run(()=>App.Dispatch(false));
        }
        if(held && !lastHeld)Since=now;
        if(state==4 && cycle.TakeExtra(held))App.StartExtra();
        bool lit=held || Sharing.Active;
        if(now>=nextShell || lit!=lastHeld) IconUpdate(lit);
    }
    public void Dispose() {
        if(disposed)return;disposed=true;pulse.Stop();
        if(registered)WTSUnRegisterSessionNotification(Handle);
        var data=Data(false);Shell_NotifyIcon(2,ref data);
        if(iconMark!=null)iconMark.Dispose(); if(wtsMark!=null)wtsMark.Dispose();
        if(consoleOpen!=null)consoleOpen.Dispose();if(consolePower!=null)consolePower.Dispose();
        if(readyMark!=null)readyMark.Dispose();
        Sharing.Dispose();owner.Dispose();App.Release();open.Dispose();exit.Dispose();
        idle.Dispose();active.Dispose();DestroyHandle();
        App.Log("已退出托盘，停止监听。");
    }
}
}
