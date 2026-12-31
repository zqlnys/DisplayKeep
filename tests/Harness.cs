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
        root.Measure(new Size(442,522));root.Arrange(new Rect(0,0,442,522));root.UpdateLayout();Wait(80);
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
        CheckCycles(ass);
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
        Call("RenderStatus",false,"正在监听远程桌面","断开后自动交回本机并保活",TimeSpan.Zero);
        Snapshot("ready");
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
