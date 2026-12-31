// Compile Return.cs + ReturnTests.cs only. No tray, scripts or desktop switches.
using System;
using System.Collections.Generic;
namespace DisplayKeep {
internal static class App {
    internal static int Session {get{return System.Diagnostics.Process.GetCurrentProcess().SessionId;}}
    internal static bool AutoReturn {get{return false;}}
    internal static bool HasEvent(string name){return false;}
    internal static void NeedUser(){throw new InvalidOperationException("Native handoff forbidden in tests");}
    internal static int State(){throw new InvalidOperationException("Unexpected native query");}
}
internal sealed class MockDesktop : IDesktop {
    internal SessionSample status;
    internal int calls,reply;
    internal readonly List<string> events=new List<string>();
    internal readonly ReturnController control;
    internal const long second=TimeSpan.TicksPerSecond;
    public SessionSample Own(){return status;}
    public bool Local{get;set;}
    public int SendToLocal(SessionSample active){
        if(status==null||!status.Follows(active))throw new Exception("Unqualified request");
        calls++;return reply;
    }
    internal MockDesktop(bool enabled=true) {control=new ReturnController(this,events.Add,enabled);}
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
    internal void Land(bool unlocked){
        Local=true;status=new SessionSample{State=0,Protocol=0,Lock=unlocked?1:0,Login=16,Connect=4*second,Clock=4*second};
        control.Notice(1);control.Check();
    }
}
class ReturnTests {
    static int count;
    static void Test(bool ok,string label) {
        if(!ok)throw new Exception(label);
        count++;Console.WriteLine("PASS "+label);
    }
    static void Main() {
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
        d=new MockDesktop();d.Start();d.status=null;d.control.Check();d.Gone();Test(d.calls==0,"missing WTS state");
        foreach(int reply in new int[]{-1,-2,5,1314,7022}){
            d=new MockDesktop();d.Start();d.reply=reply;d.Gone();d.Gone();d.control.Check();
            Test(d.calls==1 && !d.control.PreservePower && !d.control.LocalOpen && d.control.Warning!=null,"refusal "+reply+" without retry");
        }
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
