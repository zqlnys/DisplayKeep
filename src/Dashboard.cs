using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

namespace DisplayKeep {
internal sealed partial class Dashboard {
    internal readonly Window Panel;
    internal Trigger tray;
    readonly DispatcherTimer timer=new DispatcherTimer();
    static readonly int[] widths={1920,2560,3840};
    readonly BitmapImage idle, active;
    int page,ticks;
    bool installed,own,quitting,installing,testing;
    DateTime stamp=DateTime.MinValue;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd,ref Margins margin);
    [StructLayout(LayoutKind.Sequential)]struct Margins {public int Left,Right,Top,Bottom;}
    static string Why(Exception e){return e.GetBaseException().Message;}
    T Get<T>(string name) where T:class{return (T)Panel.FindName(name);}
    TextBlock Text(string name){return Get<TextBlock>(name);}
    Button Btn(string name){return Get<Button>(name);}
    ToggleButton Switch(string name){return Get<ToggleButton>(name);}
    ComboBox Modes { get{return Get<ComboBox>("Resolution");}}
    Brush ColorOf(string name){return (Brush)Panel.Resources[name];}
    static BitmapImage Art(string name){
        var icon=new BitmapImage();
        using(var data=new MemoryStream(App.Data(name))){
            icon.BeginInit();icon.CacheOption=BitmapCacheOption.OnLoad;icon.StreamSource=data;icon.EndInit();
        }
        icon.Freeze();return icon;
    }
    internal static int Run(bool hidden) {
        bool first;
        using(var single=new Mutex(false,App.Key+"tray.v2",out first)) {
            if(!first) {
                if(!hidden)for(int i=0;i<35 && !Trigger.Signal("show");i++)Thread.Sleep(80);
                return 0;
            }
            var application=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var view=new Dashboard();
            application.MainWindow=view.Panel;
            application.SessionEnding+=delegate{view.quitting=true;};
            using(var host=new Trigger(view.Show,view.Quit,delegate{view.Show(false,true);view.Go(3);})) {
                view.tray=host;
                view.timer.Start();
                if(!hidden)view.Show(false,false);
                else if(!host.HasIcon && App.State()==0)view.Show(false,false);
                try{return application.Run();}
                finally{view.timer.Stop();}
            }
        }
    }
    internal Dashboard() {
        using(var mem=new MemoryStream(App.Data("Panel.xaml")))Panel=(Window)System.Windows.Markup.XamlReader.Load(mem);
        idle=Art("app.png");active=Art("live.png");Panel.Icon=idle;
        ApplyTheme(null);
        Panel.SourceInitialized+=delegate {
            var hwnd=new WindowInteropHelper(Panel).Handle;
            int corner=2; DwmSetWindowAttribute(hwnd,33,ref corner,4);
            var m=new Margins{Top=1};DwmExtendFrameIntoClientArea(hwnd,ref m);
        };
        Panel.Closing+=(s,e)=>{if(!quitting){e.Cancel=true;Panel.Hide();}};
        Panel.StateChanged+=delegate{if(Panel.WindowState==WindowState.Minimized){Panel.Hide();Panel.WindowState=WindowState.Normal;}};
        Panel.Activated+=delegate{Refresh(true);};
        Panel.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape && !Modes.IsDropDownOpen && !Providers.IsDropDownOpen) {if(page!=0)Go(0);else Panel.Hide(); e.Handled=true;}
            else if(e.Key==Key.F5){Refresh(true);e.Handled=true;}
            else if(e.Key==Key.F1){Go(2);e.Handled=true;}
            else if(e.Key==Key.L&&Keyboard.Modifiers==ModifierKeys.Control){Go(1);e.Handled=true;}
        };
        Get<Grid>("Caption").MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed)Panel.DragMove();};
        Btn("Pin").Click+=delegate{
            Panel.Topmost=!Panel.Topmost;Text("PinGlyph").Text=Panel.Topmost?"\uE77A":"\uE718";
            Btn("Pin").ToolTip=Panel.Topmost?"取消置顶":"窗口置顶";
        };
        Btn("Minimize").Click+=delegate{Panel.Hide();};
        Btn("Dismiss").Click+=delegate{Panel.Hide();};
        Btn("Back").Click+=delegate{Go(0);};
        Btn("Exit").Click+=delegate{Quit();};
        Btn("GoLog").Click+=delegate{Go(page==1?0:1);};
        Btn("Help").Click+=delegate{Go(page==2?0:2);};
        Btn("Test").Click+=delegate{Test();};
        Btn("OpenLog").Click+=delegate{Open(Path.Combine(Environment.SystemDirectory,"notepad.exe"),"\""+App.LogFile+"\"");};
        Btn("Driver").Click+=delegate{Device();};
        Btn("Settings").Click+=delegate{Open("ms-settings:display",null);};
        Btn("Choose").Click+=delegate{Choose();};
        Btn("ConsolePermission").Click+=async delegate{await SetupConsole(false);};
        BindSharing();
        Switch("Login").Click+=delegate{
            try{Trigger.Startup=Switch("Login").IsChecked==true;}
            catch(Exception ex){Error(Why(ex));}Refresh(true);
        };
        Switch("KeepDisplay").Click+=delegate{
            try{App.ScreenOn=Switch("KeepDisplay").IsChecked==true;}
            catch(Exception ex){Error(Why(ex));}Refresh(true);
        };
        Switch("ReturnDesktop").Click+=async delegate{
            try {
                bool on=Switch("ReturnDesktop").IsChecked==true;
                if(on && !await SetupConsole(true)){
                    Refresh(true);return;
                }
                App.AutoReturn=on;
                if(tray!=null)tray.Return.Enable(on);
                App.Log(on?"已开启自动交回本机，仅处理之后的远程断开。":"已关闭自动交回本机。");
            }catch(Exception ex){Error(Why(ex));}
            Refresh(true);
        };
        timer.Interval=TimeSpan.FromSeconds(1);
        timer.Tick+=delegate{
            if(Panel.IsVisible)Refresh(++ticks%12==0);
        };
    }
    bool changingAccess;
    async Task<bool> SetupConsole(bool switching) {
        if(changingAccess)return false;
        changingAccess=true;
        Btn("ConsolePermission").IsEnabled=false;
        Switch("ReturnDesktop").IsEnabled=false;
        try {
            var right=await Task.Run(()=>ConsoleAccess.Inspect());
            bool remove=!switching && right==ConsoleRight.Managed;
            string note="交回成功后，电脑旁的人可以直接使用你的账户。网络中断也可能触发。只在安全的环境开启。";
            if(right==ConsoleRight.Available || (right==ConsoleRight.Managed && switching)) {
                if(switching)return Confirm("开启远程断开后保持本机解锁？\n\n"+note);
                MessageBox.Show(Panel,"当前账户已有权限，助手不会更改系统原有授权。",App.Title);
                return true;
            }
            if(right!=ConsoleRight.Missing && !remove){
                Error(right==ConsoleRight.Denied?"管理员已限制该权限，助手会保留原设置。":"未能读取控制台授权，请检查 Windows 远程桌面服务。");return false;
            }
            string account=System.Security.Principal.WindowsIdentity.GetCurrent().Name;
            string message=remove?"撤销助手为 "+account+" 添加的控制台断开权限？\n\n自动交回将同时关闭。不会改变系统其他权限。":
                (switching?"开启自动交回并进行一次管理员授权？":"为当前账户进行一次管理员授权？")+
                "\n\n"+note+"\n\n只给 "+account+" 增加本机控制台的「断开连接」权限。同账户的其他程序也可以使用它，助手退出后仍生效。可在「使用说明」里撤销。不会修改 UAC 或管理员组。";
            if(!Confirm(message))return false;
            var request=new ProcessStartInfo(App.Exe,remove?"--revoke-console":"--authorize-console"){
                UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory};
            int result=await Task.Run(delegate{using(var p=Process.Start(request)){p.WaitForExit();return p.ExitCode;}});
            var verified=await Task.Run(()=>ConsoleAccess.Inspect());
            if(result!=0 || (remove?verified==ConsoleRight.Managed:verified!=ConsoleRight.Managed)){
                App.Log("控制台权限 · Windows 未确认操作成功。");return false;
            }
            if(remove) {App.AutoReturn=false;if(tray!=null)tray.Return.Enable(false);}
            if(!remove && !switching && App.AutoReturn && tray!=null && !tray.Return.PreservePower)
                tray.Return.Enable(true);
            App.Log(remove?"控制台权限 · 已撤销助手添加的授权并关闭自动交回。":"控制台权限 · 已写入本机授权。下次远程断开时将单独核实交回结果。");
            return !remove;
        }catch(System.ComponentModel.Win32Exception ex){
            if(ex.NativeErrorCode==1223)App.Log("已取消控制台授权。");else Error(Why(ex));
            return false;
        }catch(Exception ex){Error(Why(ex));return false;}
        finally{
            changingAccess=false;Btn("ConsolePermission").IsEnabled=true;Switch("ReturnDesktop").IsEnabled=true;
            if(page==2)UpdatePermissionLabel();Refresh(true);
        }
    }
    async void UpdatePermissionLabel(){
        var status=await Task.Run(()=>ConsoleAccess.Inspect());
        Btn("ConsolePermission").Content=status==ConsoleRight.Managed?"撤销本机授权":status==ConsoleRight.Available?"查看已有权限":"首次授权";
    }
    internal void ApplyTheme(bool? forced) {
        bool dark=forced??Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1)??1)==0;
        string[] keys={"Paper","Band","Line","Rim","Ink","Sub","Accent","Over","Down","PrimaryOver","OnAccent","Off","Focus"};
        string[] palette=dark ?
            new[]{"262729","202123","393A3D","484B50","F5F5F6","BABDC1","65BEF4","373A40","41454D","87D0FA","0A1C2A","BFC1C6","81C7FF"} :
            new[]{"FFFFFF","F5F7FA","E6E9EC","CCD2D7","1A1D22","5E6570","0067BC","E9EEF5","D9E4EF","005BA9","FFFFFF","626872","2156A6"};
        for(int i=0;i<keys.Length;i++)Panel.Resources[keys[i]]=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#"+palette[i]));
        if(Panel.IsInitialized) {
            var hwnd=new WindowInteropHelper(Panel).Handle;
            int mode=dark?1:0;if(hwnd!=IntPtr.Zero)DwmSetWindowAttribute(hwnd,20,ref mode,4);
        }
    }
    internal void Show(bool log,bool fromTray) {
        bool visible=Panel.IsVisible;
        if(!visible){
            var area=Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
            var source=HwndSource.FromHwnd(new WindowInteropHelper(Panel).EnsureHandle());
            var mat=source.CompositionTarget.TransformFromDevice;
            var rect=Rect.Transform(new Rect(area.X,area.Y,area.Width,area.Height),mat);
            double scale=Math.Min(1,Math.Min((rect.Width-18)/442,(rect.Height-18)/584));
            Get<Border>("Shell").LayoutTransform=new ScaleTransform(scale,scale);
            Panel.Width=442*scale;Panel.Height=584*scale;
            Panel.WindowStartupLocation=WindowStartupLocation.Manual;
            Panel.Left=fromTray ? rect.Right-Panel.Width-9:rect.Left+(rect.Width-Panel.Width)/2;
            Panel.Top=fromTray ? rect.Bottom-Panel.Height-9:rect.Top+(rect.Height-Panel.Height)/2;
            ApplyTheme(null);
            Panel.Show();
        }
        Go(log?1:0);Panel.Activate();Panel.Focus();
    }
    void Quit(){
        if(installing || changingAccess){Error("请等 Windows 完成操作后再退出。");return;}
        quitting=true;timer.Stop();Application.Current.Shutdown();
    }
    void Go(int next) {
        page=next;
        string[] pages={"Home","Records","Guide","SharePage"};
        foreach(string n in pages)Get<Grid>(n).Visibility=Visibility.Collapsed;
        Get<Grid>(pages[page]).Visibility=Visibility.Visible;
        Text("PageTitle").Text=new[]{App.Title,"运行记录","使用说明","共享本机桌面"}[page];
        Btn("Back").Visibility=page==0?Visibility.Collapsed:Visibility.Visible;
        foreach(string name in new[]{"Help","GoLog"}) {
            bool selected=(name=="Help"?2:1)==page;
            Btn(name).SetResourceReference(Control.BackgroundProperty,selected?"Down":"Band");
        }
        if(page==1)Get<ScrollViewer>("LogScroll").ScrollToTop();
        if(page==2)UpdatePermissionLabel();
        if(page==3)EnterSharing();
        else ForgetAddress();
        Refresh(true);
    }
    internal void Refresh(bool full){
        int state=App.State();bool held=App.Held;
        bool failed=tray!=null && tray.Failed;
        var returning=tray==null?null:tray.Return;
        bool requested=App.AutoReturn,local=returning!=null && returning.LocalOpen;
        bool waiting=returning!=null && returning.Waiting;
        string warning=returning==null?null:!tray.Registered?"会话通知不可用，暂时只防休眠":returning.Warning;
        bool armed=returning!=null && returning.Ready && tray.Registered;
        string headline=waiting?"正在交回本机":local?"本机桌面已解锁":held?"正在保持唤醒":failed?"唤醒请求失败":state==4?"正在启动保活":
            armed?(warning==null?"已就绪，等待断开":"上次未能交回本机"):"正在监听远程桌面";
        string detail=waiting?"正在核实本机桌面状态":local?(held?"正在保活，远程重连后自动结束":"已交回本机，按 Win + L 可锁屏"):
            held?(requested?(warning!=null?"交回未完成，继续防休眠":"当前仅保活，下一次断开时交回"):"远程桌面已断开，重连后自动结束"):
            failed?"将自动重试，可查看运行记录":state==4?"正在运行 不休眠.cmd":
            armed && warning!=null?"已恢复监听，下次断开时再尝试":
            state==0?(requested && tray!=null && tray.Registered?"远程断开后保活并尝试交回本机":"断开后自动运行 不休眠.cmd"):"正在检测连接状态";
        Text("ReturnNote").Text=!requested?"关闭时仅防休眠，保留 Windows 锁屏":warning??"交回后，电脑旁的人可以直接操作桌面";
        Switch("ReturnDesktop").IsChecked=requested;
        TimeSpan span=held&&tray!=null&&tray.Since!=DateTime.MinValue?DateTime.UtcNow-tray.Since:TimeSpan.Zero;
        bool sharing=tray!=null && tray.Sharing.Active;
        if(sharing) {
            headline="共享保活中";detail="本机和屏幕保持唤醒";
            held=true;span=DateTime.UtcNow-tray.Sharing.Since;
        }
        Text("ShareNote").Text=sharing?"保活已开启，点击管理":"手机、平板或 Mac 连接同一桌面";
        if(page==3)RefreshSharing();
        RenderStatus(held,headline,detail,span);
        if(full) {
            if(!installing)ReadDevice();
            Switch("Login").IsChecked=Trigger.Startup;
            Switch("KeepDisplay").IsChecked=App.ScreenOn;
            string cmd=App.Extra;
            Text("Extra").Text=cmd==null?"选择 CMD 文件…":Path.GetFileName(cmd);
            Text("ExtraGlyph").Text=cmd==null?"\uE8E5":"\uE711";
            Btn("Choose").ToolTip=cmd==null?"可选。每次断开时额外运行一次。":"移除附加命令\n"+cmd;
        }
        if(page==1)History(full);
    }
    internal void RenderStatus(bool held,string headline,string detail,TimeSpan span) {
        Get<Image>("DeviceArt").Source=held?active:idle;
        Text("State").Text=headline;Text("Connection").Text=detail;
        if(span<TimeSpan.Zero)span=TimeSpan.Zero;
        Text("Elapsed").Text=held?String.Format("{0:00}:{1:00}:{2:00}",(long)span.TotalHours,span.Minutes,span.Seconds):"";
    }
    void ReadDevice() {
        try {
            var d=MonitorDriver.Inspect();installed=d.Present;own=d.Mine;
            Modes.Visibility=installed&&!own?Visibility.Collapsed:Visibility.Visible;
            Modes.IsEnabled=!installed;
            if(own&&Array.IndexOf(widths,d.Width)>=0)Modes.SelectedIndex=Array.IndexOf(widths,d.Width);
            Text("External").Visibility=installed&&!own?Visibility.Visible:Visibility.Collapsed;
            Text("External").Text="其他程序已安装虚拟屏";
            Text("DriverLabel").Text=!installed?"安装虚拟屏":own?"移除虚拟屏":"已安装";
            Btn("Driver").IsEnabled=!installed||own;
            Btn("Driver").ToolTip=d.Summary+"。安装和移除驱动需要管理员权限。";
            Text("DriverInfo").Text="DisplayKeep 2.3.0\nVirtual Display Driver 26.12.3   "+d.Summary;
        }catch(Exception ex){
            Btn("Driver").IsEnabled=false;Text("DriverLabel").Text="检测失败";
            Btn("Driver").ToolTip=Why(ex);Text("DriverInfo").Text=Why(ex);
        }
    }
    void History(bool force) {
        try {
            DateTime t=File.GetLastWriteTimeUtc(App.LogFile);
            if(!force && t==stamp)return;
            var panel=Get<StackPanel>("History");
            string[] lines=File.Exists(App.LogFile)?File.ReadAllLines(App.LogFile,Encoding.UTF8).Reverse().Where(x=>x.Length>20).Take(60).ToArray():new string[0];
            panel.Children.Clear();Btn("OpenLog").IsEnabled=lines.Length>0;
            if(lines.Length==0)panel.Children.Add(new TextBlock{Text="暂无运行记录",Foreground=ColorOf("Sub"),Margin=new Thickness(5,17,0,0)});
            string date="";
            foreach(string line in lines) {
                if(line.Substring(0,10)!=date) {
                    date=line.Substring(0,10);
                    panel.Children.Add(new TextBlock{Text=date,FontSize=12,FontWeight=FontWeights.SemiBold,Foreground=ColorOf("Sub"),Margin=new Thickness(2,8,0,6)});
                }
                var row=new DockPanel{Margin=new Thickness(2,5,2,6)};
                row.Children.Add(new TextBlock{Text=line.Substring(11,8),Width=72,FontFamily=new FontFamily("Consolas"),FontSize=12,Margin=new Thickness(0,3,0,0),Foreground=ColorOf("Sub")});
                row.Children.Add(new TextBlock{Text=line.Substring(20).Trim(),LineHeight=19,FontSize=13,TextWrapping=TextWrapping.Wrap});
                panel.Children.Add(row);
            }
            stamp=t;
        }catch(IOException){}catch(UnauthorizedAccessException){Btn("OpenLog").IsEnabled=false;}
    }
    void Error(string message){MessageBox.Show(Panel,message,App.Title,MessageBoxButton.OK,MessageBoxImage.Warning);}
    bool Confirm(string message){return MessageBox.Show(Panel,message,App.Title,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;}
    void Open(string path,string args){
        try{var info=new ProcessStartInfo(path){UseShellExecute=true};if(args!=null)info.Arguments=args;using(var process=Process.Start(info)){}}
        catch(Exception e){Error(Why(e));}
    }
    async void Test(){
        if(testing)return;
        testing=true;Btn("Test").IsEnabled=false;Btn("Test").Content="正在测试…";
        try {
            int result=await Task.Run(()=>App.Dispatch(true));
            App.Log(result==0?"内置命令测试通过。":"内置命令测试失败，返回代码 "+result);
        }catch(Exception ex){App.Log("测试失败 · "+Why(ex));}
        finally {
            testing=false;Btn("Test").IsEnabled=true;Btn("Test").Content="测试内置命令";
            Refresh(true);Get<ScrollViewer>("LogScroll").ScrollToTop();
        }
    }
    void Choose() {
        try {
            if(App.Extra!=null){
                if(Confirm("移除这个附加命令？\n\n"+App.Extra+"\n\n原文件和内置的不休眠命令会保留。"))App.SetExtra(null);
            } else {
                var dlg=new OpenFileDialog{Filter="Windows 命令文件 (*.cmd)|*.cmd",Multiselect=false,CheckFileExists=true,Title="选择附加脚本"};
                if(dlg.ShowDialog(Panel)!=true)return;
                if(Confirm("每次远程断开时自动执行这个脚本？\n\n"+dlg.FileName+"\n\n只选择可信、无需管理员权限或手动输入的脚本。"))App.SetExtra(dlg.FileName);
            }
            Refresh(true);
        }catch(Exception e){Error(Why(e));}
    }
    async void Device(){
        bool add=!installed;
        if(installing || (!add && !own))return;
        int width=widths[Math.Max(0,Modes.SelectedIndex)];
        if(!Confirm(add?"安装一台 "+width+" × "+(width*9/16)+"、60 Hz 的虚拟显示器？\n\nWindows 会请求管理员授权，以安装 Virtual Display Driver 26.12.3。屏幕可能短暂闪烁。":"移除由远程显示助手创建的虚拟屏？\n\n其他显示器及自动唤醒设置将保留。"))return;
        installing=true;Btn("Driver").IsEnabled=false;Modes.IsEnabled=false;
        Text("DriverLabel").Text=add?"正在安装":"正在移除";
        try{
            var start=new ProcessStartInfo(App.Exe,add?"--add-display "+width:"--remove-display"){UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory};
            int result=await Task.Run(delegate{using(var p=Process.Start(start)){p.WaitForExit();return p.ExitCode;}});
            string status=result==0?(add?"已安装虚拟显示器。":"已移除虚拟显示器。"):
                result==10?"Windows 需要重启才能完成操作，请先保存工作。":
                result==11?"驱动已启动，尚未检测到子显示器。请在显示设置中核对。":
                result==12?"已添加设备，但驱动尚未启动。请查看设备管理器。":"没有完成设备操作。";
            App.Log(status);if(result>=10)Error(status);
        } catch(System.ComponentModel.Win32Exception e){
            if(e.NativeErrorCode==1223)App.Log("已取消驱动授权。");else Error(Why(e));
        } catch(Exception e){Error(Why(e));}
        finally {installing=false;Refresh(true);}
    }
}
}
