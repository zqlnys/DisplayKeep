using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Collections.Generic;

namespace DisplayKeep {
// WTSINFOEX_LEVEL1_W on x64. Keep the login/connection pair as well as the
// session number. A session may be reconnected while a notification is queued.
internal sealed class SessionSample {
    internal int State,Protocol,Lock;
    internal long Login,Connect,Disconnect,Clock;
    internal bool RemoteOpen {
        get { return State==0 && Protocol==2 && Lock==1 && Login>0 && Connect>0 && Clock>=Connect; }
    }
    internal bool Follows(SessionSample active) {
        return active!=null && active.RemoteOpen && State==4 && (Lock==0 || Lock==1) && Login==active.Login &&
            Connect==active.Connect && Disconnect>=active.Clock && Disconnect>Connect &&
            Clock>=Disconnect && Clock-active.Clock<=TimeSpan.TicksPerSecond*5;
    }
    internal string Summary {
        get {return String.Format("状态 {0}，协议 {1}，解锁标志 {2}",State,Protocol,Lock);}
    }
}

internal interface IDesktop {
    SessionSample Own();
    bool Local {get;}
    int SendToLocal(SessionSample active);
}

internal sealed class WindowsDesktop : IDesktop {
    [DllImport("kernel32.dll")] static extern int WTSGetActiveConsoleSessionId();
    [DllImport("wtsapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool WTSQuerySessionInformation(IntPtr server,int session,int info,out IntPtr data,out int length);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr data);
    [DllImport("wtsapi32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
    static extern bool WTSConnectSessionW(int source,int destination,string password,bool wait);
    public bool Local { get {return App.Session>0 && WTSGetActiveConsoleSessionId()==App.Session;} }
    static int Protocol() {
        IntPtr p;int n;
        if(!WTSQuerySessionInformation(IntPtr.Zero,App.Session,16,out p,out n))return -1;
        try{return n>=2 ? Marshal.ReadInt16(p) : -1;}finally{WTSFreeMemory(p);}
    }
    public SessionSample Own() {
        IntPtr p;int n;
        if(!WTSQuerySessionInformation(IntPtr.Zero,App.Session,25,out p,out n))return null;
        try {
            if(IntPtr.Size!=8 || n<232 || Marshal.ReadInt32(p)!=1 || Marshal.ReadInt32(p,8)!=App.Session)return null;
            return new SessionSample {
                State=Marshal.ReadInt32(p,12),Lock=Marshal.ReadInt32(p,16),Protocol=Protocol(),
                Login=Marshal.ReadInt64(p,168),Connect=Marshal.ReadInt64(p,176),
                Disconnect=Marshal.ReadInt64(p,184),Clock=Marshal.ReadInt64(p,200)
            };
        }finally{WTSFreeMemory(p);}
    }
    // The physical console must be waiting at the sign-in screen with no user.
    // A failed or ambiguous query must not displace somebody working locally.
    static bool Vacant(int id) {
        if(id<=0 || id==App.Session || id!=WTSGetActiveConsoleSessionId())return false;
        IntPtr p;int n;
        if(!WTSQuerySessionInformation(IntPtr.Zero,id,8,out p,out n))return false;
        try {if(n<4 || Marshal.ReadInt32(p)!=1)return false;}finally{WTSFreeMemory(p);}
        if(!WTSQuerySessionInformation(IntPtr.Zero,id,5,out p,out n))return false;
        try {return n>=2 && Marshal.ReadInt16(p)==0;}finally{WTSFreeMemory(p);}
    }
    public int SendToLocal(SessionSample active) {
        App.NeedUser();
        int id=WTSGetActiveConsoleSessionId();
        if(!Vacant(id))return -1;
        SessionSample final=Own();
        if(final==null || !final.Follows(active) || !App.AutoReturn || !App.HasEvent("show") || !Vacant(id) || App.State()!=4)return -2;
        // Same process session only. No user-selectable session or credentials.
        // Ask Windows asynchronously. Verify the result independently below.
        if(WTSConnectSessionW(App.Session,id,String.Empty,false))return 0;
        int error=Marshal.GetLastWin32Error();
        return error==0 ? -3 : error;
    }
}

// Called on the tray dispatcher. The only source of a request is a fresh
// REMOTE_DISCONNECT notification following a live, unlocked RDP observation.
internal sealed class ReturnController {
    readonly IDesktop desktop;
    readonly Action<string> log;
    readonly Func<bool> disconnectConfigured;
    // Windows samples the connection state, transport and timestamps separately.
    // Keep a short history so the final in-flight sample cannot overwrite the
    // last verified open desktop from *before* the recorded disconnect.
    readonly List<SessionSample> evidence=new List<SessionSample>();
    SessionSample active { get { return evidence.Count==0 ? null : evidence[evidence.Count-1]; } }
    SessionSample last;
    int settle;
    bool reported;
    internal bool Ready {get{return enabled && !notified && !locked && active!=null && last!=null &&
        last.RemoteOpen && last.Login==active.Login && last.Connect==active.Connect;}}
    internal bool Settling {get{return notified && !handled;}}
    bool locked,enabled,notified,handled;
    long sentAt,unlockedSince,localConnection;
    internal bool Waiting {get;private set;}
    internal bool LocalOpen {get;private set;}
    internal bool PreservePower {get{return Waiting||LocalOpen;}}
    internal string Warning {get;private set;}
    internal bool Enabled {get{return enabled;}}
    internal ReturnController(IDesktop device,Action<string> record,bool on,Func<bool> configured) {
        desktop=device;log=record;enabled=on;disconnectConfigured=configured;
    }
    void Reset() {
        evidence.Clear();notified=false;Waiting=false;LocalOpen=false;sentAt=0;settle=0;
        unlockedSince=localConnection=0;
    }
    SessionSample Before(SessionSample now) {
        if(now!=null)for(int i=evidence.Count-1;i>=0;i--)if(now.Follows(evidence[i]))return evidence[i];
        return null;
    }
    void Remember(SessionSample now){
        if(now==null || !now.RemoteOpen || locked || desktop.Local)return;
        if(active==null || active.Login!=now.Login || active.Connect!=now.Connect) {
            Reset();handled=false;
        }
        if(active==null || active.Clock!=now.Clock) {
            if(evidence.Count==12)evidence.RemoveAt(0);
            evidence.Add(now);
        }
        if(!reported)log("交回本机 · 已核实当前远程桌面处于解锁状态，等待断开。");
        reported=true;
    }
    internal void Enable(bool on) {
        Reset();enabled=on;Warning=null;locked=false;handled=false;reported=false;last=null;
    }
    void Miss(string details,string note) {
        Reset();Warning=note;log("交回本机 · "+details);
    }
    internal void Notice(int kind) {
        if(!enabled)return;
        if(kind==2 || kind==3 || kind==5 || kind==6) {
            Reset();locked=false;handled=false;reported=false;last=null;return;
        }
        if(kind==1) {evidence.Clear();notified=false;unlockedSince=localConnection=0;return;}
        if(kind==8 || kind==15) {
            if(kind==8)locked=false;
            if(!PreservePower && !notified){last=desktop.Own();Remember(last);}
            return;
        }
        if(kind==7) {
            // A successful transfer can report CONSOLE_CONNECT, LOCK, UNLOCK
            // in rapid succession. While the one request is pending, discard
            // any tentative success and only observe. Never request it again.
            if(Waiting){unlockedSince=localConnection=0;return;}
            // During a normal disconnect Windows can emit LOCK just after
            // detaching. A lock while the desktop is still active cancels.
            SessionSample now=desktop.Own();
            if(now!=null && now.State==4 && Before(now)!=null)return;
            Reset();locked=true;reported=false;return;
        }
        if(kind==4 && !PreservePower && !handled) {
            if(locked || active==null) {
                handled=true;
                if(locked)log("交回本机 · 断开前已锁屏，保留锁定。");
                else Miss("没有有效的远程解锁记录。"+(last==null?"状态不可用。":last.Summary),"未能核实远程桌面，请查看记录");
            } else if(!notified) {
                notified=true;settle=0;
                log("交回本机 · 已收到远程断开通知，核对本次连接。");
            }
        }
    }
    internal void Check() {
        if(!enabled)return;
        SessionSample now=last=desktop.Own();
        if(now==null) {
            if(Waiting)Miss("无法核实本机桌面状态。","上次交回状态未知，请查看记录");
            else if(notified && ++settle>=4)Miss("断开时无法读取会话状态。","无法核实会话，请查看记录");
            else if(LocalOpen)Reset();
            return;
        }
        if(Waiting) {
            if(now.Protocol==2 && now.State==0) {Reset();return;}
            if(now.Clock<sentAt || now.Clock-sentAt>TimeSpan.TicksPerSecond*8) {
                if(desktop.Local && now.Lock==0)Miss("已切换到本机，Windows 仍要求登录。","上次交回后 Windows 仍要求登录");
                else Miss("Windows 未确认本机桌面已解锁。","上次未确认解锁，请查看记录");
                return;
            }
            if(now.State!=0 || now.Protocol!=0 || !desktop.Local || now.Lock!=1 || now.Connect<=0) {
                unlockedSince=localConnection=0;return;
            }
            if(unlockedSince==0 || now.Connect!=localConnection || now.Clock<unlockedSince) {
                unlockedSince=now.Clock;localConnection=now.Connect;return;
            }
            if(now.Clock-unlockedSince<TimeSpan.TicksPerSecond)return;
            Waiting=false;LocalOpen=true;Warning=null;
            log("交回本机 · 已确认本机桌面处于解锁状态，继续保持唤醒。");
            return;
        }
        if(LocalOpen) {
            if(now.State==0 && now.Protocol==0 && desktop.Local && now.Lock==1)return;
            Reset();
        }
        if(active!=null && ((now.Login>0 && now.Login!=active.Login) ||
            (now.Connect>0 && now.Connect!=active.Connect))) {
            if(notified)Miss("连接已更换，未发起交回。","上次交回已取消");
            else Reset();
            reported=false;
        }
        if(now.State==0) {
            if(desktop.Local || (now.Protocol==2 && now.Lock==0)) {
                Reset();reported=false;return;
            }
            if(now.RemoteOpen && !locked)Remember(now);
            if(notified && ++settle>=4)Miss("远程桌面仍处于连接状态。","上次交回已取消");
            return;
        }
        // A poll can report Disconnected while DisconnectTime is still from
        // the previous connection. Do not destroy evidence before the event.
        if(!notified || locked || active==null)return;
        SessionSample previous=Before(now);
        if(previous==null) {
            if(++settle>=4 || now.Clock-active.Clock>TimeSpan.TicksPerSecond*5)
                Miss("断开时间与已核实的远程连接不符。"+now.Summary,"上次交回已跳过，请查看记录");
            return;
        }
        Reset();handled=true;
        int result=desktop.SendToLocal(previous);
        if(result==0) {
            Waiting=true;sentAt=now.Clock;Warning=null;
            log("交回本机 · 已提交当前会话，正在核实桌面状态。");
        } else if(result==-1)Miss("本机有其他使用者或无法确认控制台空闲。","上次未能确认本机空闲");
        else if(result==-2)Miss("连接或设置已改变，已取消。","上次交回已取消");
        else if(result==5 || result==1314) {
            // Listener settings can be present even when Windows denies a
            // transfer on the live session. Do not offer another grant then.
            if(disconnectConfigured())
                Miss("Windows 拒绝交回（"+result+"）。本机权限已配置，无需重复授权。请查看「使用说明」。",
                     "已配置权限，上次交回仍被 Windows 拒绝");
            else Miss("Windows 拒绝交回（"+result+"），请在使用说明中检查本机权限。","上次交回被拒绝，请检查本机权限");
        }
        else Miss("Windows 未接受请求（"+result+"）"+(result>0?new Win32Exception(result).Message:""),"上次交回失败，请查看运行记录");
    }
    internal void Failed(Exception ex) {
        Miss("无法确认会话状态，已取消。"+ex.GetBaseException().Message,"交回未完成，请查看记录");
    }
}
}
