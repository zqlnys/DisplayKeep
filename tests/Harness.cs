using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using System.Threading;
using System.Xml;

class Harness {
    const BindingFlags stat=BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Public;
    const BindingFlags inst=BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Public;
    static Window w;
    static object view;
    static void Call(string fn,params object[] a){view.GetType().GetMethod(fn,inst).Invoke(view,a);}
    static T Obj<T>(string name) where T:class{return (T)w.FindName(name);}
    static void Click(string name){
        var b=Obj<ButtonBase>(name);
        if(b==null||!b.IsEnabled)throw new Exception(name);
        b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }
    static void Wait(int ms){
        DateTime end=DateTime.Now.AddMilliseconds(ms);
        while(DateTime.Now<end){ Dispatcher.CurrentDispatcher.Invoke((Action)delegate{},DispatcherPriority.ApplicationIdle); Thread.Sleep(20); }
    }
    static void Snapshot(string file){
        var root=(Border)w.Content;
        w.Content=null;Wait(80);
        root.Resources=w.Resources;
        root.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty,w.FontFamily);
        root.SetValue(System.Windows.Documents.TextElement.FontSizeProperty,w.FontSize);
        root.SetValue(System.Windows.Documents.TextElement.ForegroundProperty,w.Foreground);
        root.UseLayoutRounding=true;TextOptions.SetTextFormattingMode(root,TextFormattingMode.Display);
        root.Measure(new Size(w.Width,w.Height));root.Arrange(new Rect(0,0,w.Width,w.Height));root.UpdateLayout();Wait(80);
        root.InvalidateVisual();root.UpdateLayout();
        Proof.Render(root,(int)w.Width,(int)w.Height,file+".png");
        w.Content=root;
        Console.WriteLine("Rendered "+file+" "+root.ActualWidth+" x "+root.ActualHeight);
    }
    static void CheckCycles(Assembly a){
        Type c=a.GetType("DisplayKeep.SessionCycle");
        object v=Activator.CreateInstance(c,true);
        int extra=0,start=0;
        foreach(int state in new int[]{0,0,4,4,-1,4,0,4,4,1,0,4,0}) {
            bool changed=(bool)c.GetMethod("Read",inst).Invoke(v,new object[]{state});
            if(changed&&state==4)++start;
            if((bool)c.GetMethod("TakeExtra",inst).Invoke(v,new object[]{state==4}))++extra;
        }
        if(start!=3 || extra!=3 || (bool)c.GetField("Away",inst).GetValue(v))throw new Exception("Repeat event");
        Console.WriteLine("PASS three disconnect cycles with repeated and uncertain states");
        var notify=c.GetMethod("Notice",inst);
        var power=c.GetMethod("PowerState",inst);
        notify.Invoke(v,new object[]{2});
        notify.Invoke(v,new object[]{7});
        if((int)power.Invoke(v,new object[]{4})!=0)throw new Exception("Console departure ran a hook");
        notify.Invoke(v,new object[]{3});
        if((int)power.Invoke(v,new object[]{0})!=0)throw new Exception("Remote attach ran a hook");
        notify.Invoke(v,new object[]{4});
        if((int)power.Invoke(v,new object[]{4})!=4)throw new Exception("Real disconnect suppressed");
        Console.WriteLine("PASS console to RDP transition does not count as remote departure");
    }
    static void CheckAssets(Assembly a){
        string[] resources={"Panel.xaml","AwakeCmd","VddLicense","app.ico","live.ico","app.png","live.png",
                            "MttVDD.cat","MttVDD.dll","MttVDD.inf","vdd_settings.xml"};
        foreach(string name in resources) {
            using(var s=a.GetManifestResourceStream(name)){
                if(s==null || s.Length==0)throw new Exception("Missing embedded resource: "+name);
            }
        }
        Console.WriteLine("PASS embedded resources, driver hashes and three display profiles");
    }
    static void CheckPermissionEdit(Assembly a){
        // Exercise descriptor transforms in memory. No OS security write in tests.
        var f=a.GetType("DisplayKeep.ConsoleAccess").GetMethod("Edit",stat);
        var sid=new System.Security.Principal.SecurityIdentifier("S-1-5-21-1-2-3-1001");
        const string original="O:SYG:SYD:(A;;CC;;;IU)(A;;0xf03bf;;;SY)(A;;CCWPCR;;;RD)S:NO_ACCESS_CONTROL";
        string updated=(string)f.Invoke(null,new object[]{original,sid,true});
        var sd=new System.Security.AccessControl.RawSecurityDescriptor(updated);
        var acl=sd.DiscretionaryAcl;
        var addition=(System.Security.AccessControl.CommonAce)acl[acl.Count-1];
        if(acl.Count!=4 || addition.SecurityIdentifier!=sid || addition.AccessMask!=512 ||
           addition.AceType!=System.Security.AccessControl.AceType.AccessAllowed)
            throw new Exception("Authorization is not scoped to one account and one right.");
        string restored=(string)f.Invoke(null,new object[]{updated,sid,false});
        if(restored!=original)throw new Exception("Revoke changed an existing entry.");
        const string audit="S:(AU;FA;CCWPCR;;;WD)";
        string audited=original.Replace("S:NO_ACCESS_CONTROL",audit);
        string withRule=(string)f.Invoke(null,new object[]{audited,sid,true});
        if(!withRule.EndsWith(audit,StringComparison.Ordinal) ||
           (string)f.Invoke(null,new object[]{withRule,sid,false})!=audited)
            throw new Exception("System audit rules changed.");
        bool refused=false;
        try{f.Invoke(null,new object[]{updated,sid,true});}
        catch(TargetInvocationException e){refused=e.InnerException is InvalidOperationException;}
        if(!refused)throw new Exception("Duplicate grant.");
        string custom=original.Replace("S:NO_ACCESS_CONTROL","(A;;CC;;;"+sid.Value+")S:NO_ACCESS_CONTROL");
        foreach(bool add in new[]{false,true}){
            refused=false;
            try{f.Invoke(null,new object[]{custom,sid,add});}
            catch(TargetInvocationException e){refused=e.InnerException is InvalidOperationException;}
            if(!refused)throw new Exception("Unexpected change to a third-party rule.");
        }
        Console.WriteLine("PASS scoped permission, rollback, audit preservation, duplicate and custom rules (in memory)");
    }
    [STAThread]static int Main(string[] args){
      try {
        var ass=Assembly.LoadFrom(Path.GetFullPath("DisplayKeep.exe"));
        var md=ass.GetType("DisplayKeep.MonitorDriver");
        md.GetMethod("Verify",stat).Invoke(null,null);
        foreach(int width in new[]{1920,2560,3840}){
            var x=new XmlDocument();x.Load(new MemoryStream((byte[])md.GetMethod("Profile",stat).Invoke(null,new object[]{width})));
            if(x.SelectSingleNode("//resolution/width").InnerText!=width.ToString()||x.SelectNodes("//resolution").Count!=1)throw new Exception("Invalid mode");
        }
        CheckAssets(ass);
        CheckPermissionEdit(ass);
        CheckCycles(ass);
        var client=ass.GetType("DisplayKeep.SharingClient");
        var parse=client.GetMethod("ParseId",stat);
        if((string)parse.Invoke(null,new object[]{" 123 456 789\r\n"})!="123456789")throw new Exception("ID format");
        foreach(var value in new[]{"","my alias","0123","123456\nOther","123456789012345","１２３４５６７８９"}){
            if(parse.Invoke(null,new object[]{value})!=null)throw new Exception("Non-numeric ID accepted");
        }
        var validate=client.GetMethod("Validate",stat);
        foreach(string value in new[]{@"\\invalid\example.exe",Path.GetFullPath("DisplayKeep.exe"),@"C:\client.cmd","client.exe"}){
            bool rejected=false;
            try{validate.Invoke(null,new object[]{value,false});}catch(TargetInvocationException e){rejected=e.InnerException is IOException;}
            if(!rejected)throw new Exception("Client path must be rejected");
        }
        bool untrusted=false;
        try{validate.Invoke(null,new object[]{Path.GetFullPath("Harness.exe"),true});}catch(TargetInvocationException e){untrusted=e.InnerException is InvalidOperationException;}
        if(!untrusted)throw new Exception("Unsigned executable accepted as vendor client");
        Console.WriteLine("PASS direct client ID, path restrictions and publisher rejection");
        if(args.Length==1 && args[0]=="--headless")return 0;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var t=ass.GetType("DisplayKeep.Dashboard");view=Activator.CreateInstance(t,true);
        w=(Window)t.GetField("Panel",inst).GetValue(view);
        Call("Refresh",true);
        var combo=Obj<ComboBox>("Resolution");
        for(int i=2;i>=0;i--){combo.SelectedIndex=i;if(combo.SelectedIndex!=i)throw new Exception("Mode change");}
        Call("ApplyTheme",false);
        Obj<ToggleButton>("ReturnDesktop").IsChecked=true;
        Obj<TextBlock>("ReturnNote").Text="交回后，电脑旁的人可以直接操作桌面";
        Call("RenderStatus",false,"已就绪，等待断开","远程断开后保活并尝试交回本机",TimeSpan.Zero);
        Snapshot("ready");
        Click("OpenShare");
        if(Obj<Grid>("SharePage").Visibility!=Visibility.Visible)throw new Exception("Sharing navigation failed");
        var kind=ass.GetType("DisplayKeep.DesktopKind");
        var providers=Obj<ComboBox>("ShareProvider");
        providers.SelectedIndex=0;
        Call("RenderSharing",Enum.Parse(kind,"Remote"),false);
        if(Obj<Button>("LocalToggle").IsEnabled|| (Obj<Button>("StartClient").IsEnabled &&
           !Obj<Button>("StartClient").Content.ToString().Contains("官网")))throw new Exception("RDP sharing guard failed");
        Call("RenderSharing",Enum.Parse(kind,"Local"),false);
        Obj<TextBlock>("ClientFile").Text="AnyDesk.exe";
        Obj<Button>("StartClient").Content="打开 AnyDesk 并保活";
        Obj<Button>("ShareWeb").Visibility=Visibility.Visible;
        Obj<Button>("ClientId").Visibility=Visibility.Visible;
        Obj<Button>("StartClient").IsEnabled=true;
        Obj<Button>("ClientId").IsEnabled=true;
        Obj<Button>("UnlinkClient").Visibility=Visibility.Collapsed;
        Obj<TextBlock>("IdlePolicy").Text="";
        Snapshot("sharing");
        providers.SelectedIndex=1;
        Call("RenderSharing",Enum.Parse(kind,"Local"),true);
        if(Obj<Button>("ClientId").Visibility!=Visibility.Collapsed || (string)Obj<Button>("LocalToggle").Content!="停止保活")
            throw new Exception("Generic sharing controls");
        Call("ApplyTheme",true);
        Obj<TextBlock>("ClientFile").Text="可选，关联常用远控程序";
        Obj<Button>("StartClient").Visibility=Visibility.Collapsed;
        Obj<Button>("StartClient").IsEnabled=false;
        Obj<Button>("UnlinkClient").Visibility=Visibility.Collapsed;
        Obj<TextBlock>("IdlePolicy").Text="";
        Snapshot("generic");
        providers.SelectedIndex=2;
        Call("RenderSharing",Enum.Parse(kind,"Local"),false);
        if(Obj<Grid>("FileRow").Visibility!=Visibility.Collapsed || !Obj<Button>("StartClient").IsEnabled)
            throw new Exception("Quick Assist controls");
        Call("ApplyTheme",false);Click("Back");
        Console.WriteLine("PASS direct UI, RDP guard, generic mode and Quick Assist (no connection)");
        Call("RenderStatus",true,"本机桌面已解锁","正在保活，远程重连后自动结束",new TimeSpan(0,6,53));
        Snapshot("awake");
        Call("ApplyTheme",true);Snapshot("dark");
        Call("ApplyTheme",false);
        Click("GoLog");
        if(args.Length==1&&args[0]=="--resident"){
            Click("Test");Wait(4000);
            if(!Obj<Button>("Test").IsEnabled)throw new Exception("Test incomplete");
        }
        // The records page may show personal log data. Never save a copy of it.
        if(Obj<Grid>("Records").Visibility!=Visibility.Visible)throw new Exception("History failed");
        Click("Help");Snapshot("guide");Click("Back");
        if(Obj<Grid>("Home").Visibility!=Visibility.Visible)throw new Exception("Back failed");
        if(args.Length==1 && args[0]=="--resident") {
            Call("Show",false,false); Wait(500); if(!w.IsVisible)throw new Exception("Did not show");
            if(Obj<Button>("Driver").ActualWidth<120 || combo.ActualWidth<160 || combo.ActualHeight<30)throw new Exception("Display controls missing");
            combo.IsDropDownOpen=true; Wait(200);
            var pop=(Popup)combo.Template.FindName("PART_Popup",combo);
            if(pop==null || !pop.IsOpen || pop.Child.RenderSize.Width<160)throw new Exception("Mode menu missing");
            combo.IsDropDownOpen=false;
            Click("Pin"); if(!w.Topmost)throw new Exception("Pin");Click("Pin");
            Click("Dismiss");Wait(120);if(w.IsVisible) throw new Exception("Window did not hide");
            Call("Show",false,true); Wait(180);if(!w.IsVisible) throw new Exception("Window did not return");
            w.Close();Wait(150);if(w.IsVisible)throw new Exception("Close did not hide");
            Console.WriteLine("PASS mode menu, pin, show, hide, show and close to tray");
        }
        w.Close();app.Shutdown();return 0;
      } catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
