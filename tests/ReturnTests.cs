// Compile with Return.cs and Sharing.cs. No scripts or desktop switches.
using System;
using System.Collections.Generic;
namespace DisplayKeep {
internal static class App {
    internal const string Key="DisplayKeep.Tests.";
    internal static uint SetThreadExecutionState(uint flags){throw new InvalidOperationException("Native power request forbidden");}
    internal static void Log(string line){throw new InvalidOperationException("Unexpected system log");}
    internal static int Session {get{return System.Diagnostics.Process.GetCurrentProcess().SessionId;}}
    internal static bool AutoReturn {get{return false;}}
    internal static bool HasEvent(string name){return false;}
    internal static void NeedUser(){throw new InvalidOperationException("Native handoff forbidden in tests");}
    internal static int State(){throw new InvalidOperationException("Unexpected native query");}
}
internal sealed class MockDesktop : IDesktop {
    internal SessionSample status;
    internal int calls,reply;
    internal bool configured;
    internal readonly List<string> events=new List<string>();
    internal readonly ReturnController control;
    internal const long second=TimeSpan.TicksPerSecond;
    public SessionSample Own(){return status;}
    public bool Local{get;set;}
    public int SendToLocal(SessionSample active){
        if(status==null||!status.Follows(active))throw new Exception("Unqualified request");
        calls++;return reply;
    }
    internal MockDesktop(bool enabled=true) {control=new ReturnController(this,events.Add,enabled,()=>configured);}
    internal void Start(){
        Local=false;control.Notice(3);
        status=new SessionSample{State=0,Protocol=2,Lock=1,Login=16,Connect=second,Clock=2*second};
        control.Check();
    }
    internal void Away() {
        Local=false;status=new SessionSample{State=4,Protocol=0,Lock=0,Login=16,Connect=second,Clock=3*second,Disconnect=3*second-1};
    }
    internal void Gone(){
        Away();control.Notice(4);control.Check();
    }
    internal void Land(bool unlocked,bool settle=true){
        Local=true;status=new SessionSample{State=0,Protocol=0,Lock=unlocked?1:0,Login=16,Connect=4*second,Clock=4*second};
        control.Notice(1);control.Check();
        if(settle){status.Clock+=second;control.Check();}
    }
}
class ReturnTests {
    static int count;
    static void Test(bool ok,string label) {
        if(!ok)throw new Exception(label);
        count++;Console.WriteLine("PASS "+label);
    }
    static void DirectTests(){
        var d=new MockDesktop();var calls=new List<uint>();
        using(var share=new DesktopSharing(d,delegate(uint f){calls.Add(f);return 1;},d.events.Add,false)){
            d.Start();
            bool refused=false;try{share.Start();}catch(InvalidOperationException){refused=true;}
            Test(refused && calls.Count==0 && !share.Active,"direct mode unavailable in RDP");
            d.Land(false);
            refused=false;try{share.Start();}catch(InvalidOperationException){refused=true;}
            Test(refused && !share.Active,"direct mode requires an unlocked console");
            d.Land(true);d.Local=false;
            Test(share.Current!=DesktopKind.Local,"protocol zero alone cannot start sharing");
            d.Local=true;share.Start();share.Start();
            for(int i=0;i<50;i++)share.Check(0);
            Test(share.Active && calls.Count==1 && calls[0]==0x80000003u && d.calls==0,
                 "direct mode keeps system and display awake without handoff or repeat");
            share.Stop("stop");share.Stop("duplicate");
            Test(!share.Active && calls.Count==2 && calls[1]==0x80000000u,"direct stop releases once");
            foreach(int notice in new int[]{2,3,4,5,6,7}){
                share.Start();share.Check(notice);share.Check(8);
                Test(!share.Active && calls[calls.Count-1]==0x80000000u,"direct session release "+notice+" without auto restart");
            }
            share.Start();d.status.Lock=0;share.Check(0);
            Test(!share.Active && d.calls==0,"direct lock missed by notifications, no unlock action");
            d.Land(true);share.Start();d.Start();share.Check(0);
            Test(!share.Active && d.calls==0,"direct to RDP releases without transfer");
            d.Land(true);share.Start();d.status=null;share.Check(0);
            Test(!share.Active,"direct unknown state fails closed");
            d.Land(true);share.Start();
        }
        Test(calls[calls.Count-1]==0x80000000u && d.calls==0,"direct exit releases only the local request");
        using(var share=new DesktopSharing(d,f=>0,d.events.Add,false)) {
            bool refused=false;try{share.Start();}catch(InvalidOperationException){refused=true;}
            Test(refused && !share.Active,"direct power failure is never reported as enabled");
        }
    }
    static void Main() {
        DirectTests();
        MockDesktop d=new MockDesktop();
        d.Gone();d.control.Check();Test(d.calls==0,"already disconnected at launch");
        d=new MockDesktop(false);d.Start();d.Gone();Test(d.calls==0,"off");
        d.control.Enable(true);d.Gone();Test(d.calls==0,"enable after disconnect");
        d=new MockDesktop();d.Start();d.status.Lock=0;d.control.Notice(7);d.Gone();
        Test(d.calls==0,"manual lock before disconnect");
        d=new MockDesktop();d.Start();d.status.Lock=0;d.control.Check();d.Gone();
        Test(d.calls==0,"locked sample even when LOCK message missing");
        d=new MockDesktop();d.Start();d.Away();d.control.Check();Test(d.calls==0,"state alone cannot trigger");
        d.control.Notice(7);d.control.Notice(4);d.control.Check();d.control.Notice(4);d.control.Check();
        Test(d.calls==1 && d.control.Waiting && !d.control.LocalOpen,"normal system lock on detach, duplicate notice suppressed");
        d.Land(false);Test(!d.control.LocalOpen,"console transfer alone is not unlock proof");
        d.Land(true);Test(d.control.LocalOpen && d.control.PreservePower,"verified handoff keeps power");
        d.status.Lock=0;d.control.Notice(7);d.control.Check();
        Test(!d.control.PreservePower && !d.control.LocalOpen && d.calls==1,"new manual lock on console");
        d=new MockDesktop();d.Start();d.Away();d.status.Clock+=10*MockDesktop.second;d.control.Notice(4);d.control.Check();
        Test(!d.control.Waiting && d.calls==0,"late event");
        d=new MockDesktop();d.Start();d.Away();d.status.Connect++;d.control.Notice(4);d.control.Check();
        Test(d.calls==0,"connection replaced");
        d=new MockDesktop();d.Start();d.Away();d.status.Login++;d.control.Notice(4);d.control.Check();Test(d.calls==0,"login replaced");
        d=new MockDesktop();d.Start();d.Away();d.control.Notice(4);d.Start();d.Away();d.control.Check();Test(d.calls==0,"reconnect before processing");
        d=new MockDesktop();d.Start();d.Away();d.control.Notice(4);d.control.Enable(false);d.control.Check();Test(d.calls==0,"disabled before processing");
        d=new MockDesktop();d.Start();d.status.Protocol=0;d.control.Check();d.Gone();Test(d.calls==0,"console session");
        d=new MockDesktop();d.Start();d.status=null;d.control.Check();d.control.Notice(4);d.control.Check();
        Test(d.calls==0,"missing WTS state never starts a transfer");
        d=new MockDesktop();d.Start();Test(d.control.Ready,"confirmed active before disconnect");
        d.Away();d.status.Disconnect=0;d.control.Check();d.control.Notice(4);d.control.Check();
        Test(d.calls==0 && !d.control.Ready,"wait for disconnect timestamp");
        d.Away();d.control.Check();Test(d.calls==1,"poll ahead of WTS notification");
        d=new MockDesktop();d.Start();d.status=new SessionSample{State=0,Protocol=0,Lock=1,Login=16,Connect=MockDesktop.second,Clock=27*MockDesktop.second/10};
        d.control.Check();d.Gone();Test(d.calls==1,"transport reset while RDP detaches");
        d=new MockDesktop();d.Start();d.status=new SessionSample{State=0,Protocol=2,Lock=1,Login=16,Connect=MockDesktop.second,Clock=3*MockDesktop.second};
        d.control.Check();d.Gone();Test(d.calls==1,"late sample after recorded disconnect");
        d=new MockDesktop();d.Start();d.status=null;d.control.Check();d.Gone();
        Test(d.calls==1,"one transient read lost before fresh verified disconnect");
        d=new MockDesktop();d.Start();d.status=null;d.control.Notice(7);d.Gone();Test(d.calls==0,"lock with no simultaneous telemetry");
        d=new MockDesktop();d.Start();d.status.Lock=0;d.control.Notice(7);d.status.Lock=1;d.control.Notice(8);d.Gone();
        Test(d.calls==1,"user unlocked again before disconnect");
        // Windows 11 detached the RDP transport about 230 ms before publishing
        // State=4, then signalled REMOTE_DISCONNECT before the automatic lock.
        d=new MockDesktop();d.Start();
        d.status=new SessionSample{State=0,Protocol=0,Lock=1,Login=16,Connect=MockDesktop.second,Clock=3*MockDesktop.second};
        d.control.Check();d.Away();d.status.Clock=3*MockDesktop.second+2930000;
        d.status.Disconnect=3*MockDesktop.second+2290000;d.status.Lock=1;
        d.control.Notice(4);d.control.Check();d.status.Lock=0;d.control.Notice(7);d.control.Check();
        Test(d.calls==1 && d.control.Waiting,"transport detaches 229 ms before disconnect, then automatic lock");
        // Reproduce the Windows 11 console transient measured on hardware.
        // At +30 ms the console locks. At +189 ms it unlocks again.
        d=new MockDesktop();d.Start();d.Gone();d.Land(true,false);
        Test(d.control.Waiting && !d.control.LocalOpen,"console connect alone is tentative");
        d.status.Clock+=30*TimeSpan.TicksPerMillisecond;d.status.Lock=0;d.control.Notice(7);d.control.Check();
        Test(d.control.Waiting && d.control.PreservePower && !d.control.LocalOpen,"transient console lock preserves power but not success");
        d.status.Clock+=159*TimeSpan.TicksPerMillisecond;d.status.Lock=1;d.control.Notice(8);d.control.Check();
        d.status.Clock+=950*TimeSpan.TicksPerMillisecond;d.control.Check();
        Test(d.control.Waiting && !d.control.LocalOpen,"stable interval restarts after transient lock");
        d.status.Clock+=50*TimeSpan.TicksPerMillisecond;d.control.Check();
        Test(d.calls==1 && d.control.LocalOpen && d.control.PreservePower,"verified console remains awake after transient lock");
        d.status.Lock=0;d.control.Notice(7);d.control.Check();
        Test(d.calls==1 && !d.control.PreservePower && !d.control.LocalOpen,"manual lock after verification ends power immediately");
        d=new MockDesktop();d.Start();d.Gone();d.Land(true,false);
        d.status.Lock=0;d.control.Notice(7);d.control.Check();d.status.Clock+=9*MockDesktop.second;d.control.Check();
        Test(d.calls==1 && !d.control.PreservePower && !d.control.LocalOpen && d.control.Warning!=null,"persistent console lock times out without another request");
        d=new MockDesktop();d.Start();d.Gone();d.Land(true,false);d.Start();
        Test(!d.control.PreservePower && !d.control.LocalOpen && d.control.Ready,"RDP reconnect cancels pending confirmation");
        d=new MockDesktop();d.Start();d.Gone();d.Land(true,false);
        d.status.Clock+=10*MockDesktop.second;d.control.Check();
        Test(d.calls==1 && !d.control.PreservePower && !d.control.LocalOpen,"late unlocked sample is not success");
        foreach(int reply in new int[]{-1,-2,5,1314,7022}){
            d=new MockDesktop();d.Start();d.reply=reply;d.Gone();d.Gone();d.control.Check();
            Test(d.calls==1 && !d.control.PreservePower && !d.control.LocalOpen && d.control.Warning!=null,"refusal "+reply+" without retry");
        }
        d=new MockDesktop();d.Start();d.reply=5;d.Gone();
        Test(d.control.Warning.Contains("检查本机权限"),"missing listener grant reported");
        d=new MockDesktop();d.configured=true;d.Start();d.reply=5;d.Gone();d.Gone();
        Test(d.calls==1 && !d.control.LocalOpen && !d.control.Waiting && d.events[d.events.Count-1].Contains("无需重复授权"),
             "listener grant plus access denied does not count as unlock or prompt again");
        d.Start();d.reply=0;d.Gone();d.Land(true);
        Test(d.calls==2 && d.control.Warning==null && d.control.LocalOpen,
             "new connection can succeed after previous refusal");
        d=new MockDesktop();d.Start();d.Gone();d.Land(false);d.status.Clock+=9*MockDesktop.second;d.control.Check();
        Test(!d.control.PreservePower && !d.control.LocalOpen && d.control.Warning!=null,"desktop still locked");
        d=new MockDesktop();
        for(int i=1;i<=3;i++){
            d.Start();d.Gone();d.control.Notice(7);d.control.Check();d.Land(true);d.control.Notice(4);d.control.Check();
            Test(d.control.LocalOpen && d.calls==i,"cycle "+i);
            d.control.Notice(3);Test(!d.control.PreservePower,"release "+i);
        }
        var real=new WindowsDesktop().Own();
        if(real!=null)Console.WriteLine("Read-only local WTS sample: state="+real.State+" protocol="+real.Protocol+" lock="+real.Lock);
        Console.WriteLine(count+" checks passed");
    }
}
}
