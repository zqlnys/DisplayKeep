using System;
using System.Threading;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DisplayKeep {
internal enum DesktopKind { Unknown, Remote, Locked, Detached, Local }

// A console-sharing client mirrors the local desktop. There is no RDP
// disconnect event when its viewer goes away. This user-controlled request
// therefore lives until Stop, a lock, a session change, or tray shutdown.
// All calls run on the same tray dispatcher thread. The RDP CMD has its
// own thread in a separate process and its release event is never used here.
internal sealed class DesktopSharing : IDisposable {
    internal const string Marker="v3.direct-awake";
    const uint Continuous=0x80000000u;
    readonly IDesktop desktop;
    readonly Func<uint,uint> power;
    readonly Action<string> log;
    readonly int owner=Thread.CurrentThread.ManagedThreadId;
    readonly bool publish;
    EventWaitHandle marker;
    internal bool Active {get;private set;}
    internal DateTime Since {get;private set;}
    internal DesktopSharing():this(new WindowsDesktop(),App.SetThreadExecutionState,App.Log,true){}
    internal DesktopSharing(IDesktop device,Func<uint,uint> request,Action<string> record,bool publishStatus) {
        desktop=device;power=request;log=record;publish=publishStatus;
    }
    internal static DesktopKind Read(IDesktop device) {
        var s=device.Own();
        if(s==null)return DesktopKind.Unknown;
        if(s.State!=0)return DesktopKind.Detached;
        if(s.Lock==0)return DesktopKind.Locked;
        if(s.Protocol==2)return DesktopKind.Remote;
        return s.Protocol==0 && s.Lock==1 && device.Local ? DesktopKind.Local:DesktopKind.Unknown;
    }
    internal DesktopKind Current {get{return Read(desktop);}}
    void CheckThread(){
        if(Thread.CurrentThread.ManagedThreadId!=owner)throw new InvalidOperationException("请从托盘窗口更改保活设置。");
    }
    internal void Start(){
        CheckThread();
        if(Current!=DesktopKind.Local)throw new InvalidOperationException("请在本机已解锁的桌面上开始共享。");
        if(Active)return;
        if(power(Continuous|3u)==0)throw new InvalidOperationException("Windows 未接受本机唤醒请求。");
        try {
            if(publish)marker=new EventWaitHandle(false,EventResetMode.ManualReset,App.Key+Marker);
            Since=DateTime.UtcNow;Active=true;
        }catch{power(Continuous);throw;}
        log("桌面共享 · 已保持本机和屏幕唤醒。连接和授权由远控软件管理。");
    }
    internal void Check(int notice) {
        if(!Active)return;
        if(notice==7 || notice==2 || notice==3 || notice==4 || notice==5 || notice==6 ||
           Current!=DesktopKind.Local) Stop("已锁屏或离开本机桌面");
    }
    internal void Stop(string why) {
        CheckThread();
        if(!Active)return;
        var released=power(Continuous)!=0;
        if(marker!=null){marker.Dispose();marker=null;}
        Active=false;
        log("桌面共享 · "+why+(released?"，已结束共享保活。":"，Windows 未确认释放唤醒请求。"));
    }
    public void Dispose(){Stop("退出托盘");}

    [DllImport("user32.dll",SetLastError=true)]
    static extern bool SystemParametersInfo(uint action,uint param,out int active,uint flags);
    // Advisory only. Never edit the user's screen saver, security policy or
    // dynamic lock configuration, or synthesize keyboard or pointer activity.
    internal static string IdleWarning() {
        try{
            int saver;
            if(SystemParametersInfo(0x10,0,out saver,0) && saver!=0)return "屏幕保护程序已开启，可能中断共享。";
            if(Convert.ToInt64(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System","InactivityTimeoutSecs",0)??0)>0)
                return "系统设置了空闲锁定时间，保活无法覆盖它。";
            if(Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows NT\CurrentVersion\Winlogon","EnableGoodbye",0)??0)!=0)
                return "动态锁已开启，离开电脑可能触发锁屏。";
        }catch{return "无法检查空闲锁定设置，请留意系统锁屏策略。";}
        return "";
    }
}
}
