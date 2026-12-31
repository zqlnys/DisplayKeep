using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace DisplayKeep {
internal sealed partial class Dashboard {
    ComboBox Providers {get{return Get<ComboBox>("ShareProvider");}}
    string clientPath;
    bool clientBusy,addressShown;
    int shareRevision;
    DateTime addressUntil;

    void BindSharing() {
        Btn("OpenShare").Click+=delegate{Go(3);};
        Providers.SelectedIndex=SharingClient.Preferred;
        Providers.SelectionChanged+=delegate{
            if(page!=3)return;
            EnterSharing();
            if(tray!=null && Panel.IsVisible)try{SharingClient.Preferred=Providers.SelectedIndex;}
                catch(Exception){Feedback("本次选择有效，未能保存偏好。");}
        };
        Btn("LocalToggle").Click+=delegate{
            if(tray==null)return;
            try{
                if(tray.Sharing.Active)tray.Sharing.Stop("手动停止");
                else tray.Sharing.Start();
                Feedback(tray.Sharing.Active?"已开启本机保活。请在远控软件中确认连接。":
                    (App.Held?"共享保活已停止，原有 RDP 保活仍在运行。":"共享保活已停止，连接由远控软件管理。"));
            }catch(Exception e){Feedback(Why(e));}
            tray.RefreshIcon();Refresh(false);
        };
        Btn("ShareWeb").Click+=delegate {
            Open(Providers.SelectedIndex==2?"ms-windows-store://pdp/?ProductId=9P7BP5VNWKX5":SharingClient.Site,null);
        };
        Btn("SelectClient").Click+=async delegate{await ChooseClient();};
        Btn("StartClient").Click+=async delegate{
            if(Providers.SelectedIndex==0 && !File.Exists(clientPath)){Open(SharingClient.Site,null);return;}
            await LaunchClient();
        };
        Btn("ClientId").Click+=async delegate{await ShowClientId();};
        Btn("UnlinkClient").Click+=delegate{
            try{
                SharingClient.Save(Providers.SelectedIndex==0,null,null);
                EnterSharing();Feedback("已移除手动关联，原程序不受影响。");
            }catch(Exception ex){Feedback(Why(ex));}
        };
        Panel.IsVisibleChanged+=delegate{if(!Panel.IsVisible)ForgetAddress();};
        Panel.Activated+=delegate{if(page==3 && !clientBusy)UpdateClientFile();};
    }
    void Feedback(string message){
        addressShown=false;
        var line=Text("ClientFeedback");
        line.Text=message;line.Visibility=String.IsNullOrEmpty(message)?Visibility.Collapsed:Visibility.Visible;
    }
    void ForgetAddress() {
        ++shareRevision;
        if(addressShown)Feedback("");
    }
    void EnterSharing(){
        ForgetAddress();Feedback("");
        int mode=Providers.SelectedIndex;
        Text("IdlePolicy").Text=DesktopSharing.IdleWarning();
        Text("ProviderHint").Text=mode==0?
            "在另一台设备打开 AnyDesk，输入本机 ID。核对请求后，在本机选择「接受」。":
            mode==1?"适用于 ToDesk、向日葵、RustDesk 等共享当前桌面的软件。已在运行时直接点「开启保活」。":
            "另一台 Windows 电脑打开快速助手并生成安全码。在本机输入安全码，再确认共享和控制权限。";
        Btn("ShareWeb").Visibility=mode==1?Visibility.Collapsed:Visibility.Visible;
        Text("WebLabel").Text=mode==2?"应用商店":"官网下载";
        Get<Grid>("FileRow").Visibility=mode==2?Visibility.Collapsed:Visibility.Visible;
        Btn("ClientId").Visibility=mode==0?Visibility.Visible:Visibility.Collapsed;
        UpdateClientFile();RefreshSharing();
    }
    void UpdateClientFile(){
        int mode=Providers.SelectedIndex;
        try {
            clientPath=mode==2?null:mode==0?SharingClient.FindAnyDesk():SharingClient.Selected;
            bool exists=!String.IsNullOrEmpty(clientPath) && File.Exists(clientPath);
            Text("ClientFile").Text=exists?Path.GetFileName(clientPath):clientPath!=null?"找不到文件，请重新选择":
                mode==0?"请先下载或选择 AnyDesk.exe":"可选，关联常用远控程序";
            Text("ClientFile").ToolTip=clientPath;
            Btn("UnlinkClient").Visibility=mode!=2 && SharingClient.IsSelected(mode==0)?Visibility.Visible:Visibility.Collapsed;
        }catch(Exception e){clientPath=null;Feedback(Why(e));}
    }
    void RefreshSharing(){
        var kind=tray==null?DesktopSharing.Read(new WindowsDesktop()):tray.Sharing.Current;
        RenderSharing(kind,tray!=null && tray.Sharing.Active);
    }
    internal void RenderSharing(DesktopKind kind,bool activeNow) {
        bool local=kind==DesktopKind.Local, remote=kind==DesktopKind.Remote;
        bool found=!String.IsNullOrEmpty(clientPath) && File.Exists(clientPath);
        if(addressShown && (!local || DateTime.UtcNow>=addressUntil))ForgetAddress();
        Text("LocalState").Text=activeNow?"共享保活中":local?"本机桌面已解锁":remote?"当前通过 RDP 连接":"等待本机解锁";
        Text("LocalHint").Text=activeNow?"退出远控后，电脑和屏幕继续保持唤醒。":local?
            "直接共享这个桌面，连接时无需切换会话。":remote?
            "请先回到本机桌面，再从这里开启共享。":"请在电脑本机登录并解锁当前账户。";
        Btn("LocalToggle").Content=activeNow?"停止保活":"开启保活";
        Btn("LocalToggle").IsEnabled=!clientBusy && (activeNow || local);
        int mode=Providers.SelectedIndex;
        string verb=mode==0?"打开 AnyDesk":mode==1?"打开远控程序":"打开快速助手";
        bool obtain=mode==0 && !found;
        Btn("StartClient").Content=obtain?"前往官网获取 AnyDesk":activeNow?verb:verb+" 并保活";
        Btn("StartClient").Visibility=mode==1 && !found?Visibility.Collapsed:Visibility.Visible;
        Btn("StartClient").IsEnabled=!clientBusy && (obtain || (local && (found || mode==2)));
        Btn("ClientId").Visibility=mode==0 && found?Visibility.Visible:Visibility.Collapsed;
        Btn("ClientId").IsEnabled=!clientBusy && local && found;
        Btn("ShareWeb").Visibility=(mode==0 && found) || mode==2?Visibility.Visible:Visibility.Collapsed;
        Providers.IsEnabled=!clientBusy;
        foreach(string name in new[]{"SelectClient","UnlinkClient","ShareWeb"})Btn(name).IsEnabled=!clientBusy;
    }
    async Task ChooseClient() {
        bool official=Providers.SelectedIndex==0;
        var box=new OpenFileDialog{Title=official?"选择官方 AnyDesk 程序":"选择你信任的远控程序",
            CheckFileExists=true,Multiselect=false,Filter="Windows 应用程序 (*.exe)|*.exe"};
        if(box.ShowDialog(Panel)!=true)return;
        int rev=shareRevision;
        clientBusy=true;Feedback("正在检查程序…");RefreshSharing();
        try {
            string path=box.FileName;
            string hash=await Task.Run(()=>SharingClient.Validate(path,official));
            if(rev!=shareRevision || quitting || !Panel.IsVisible)return;
            if(!official && !Confirm("关联这个远控程序？\n\n"+path+"\n\n只选择可信软件。每次需点击打开，文件变化后需重新确认。")){
                Feedback("");return;
            }
            SharingClient.Save(official,path,hash);
            UpdateClientFile();Feedback("已关联，点击打开后再确认远程连接。");
        }catch(Exception ex){Feedback(Why(ex));}
        finally{clientBusy=false;RefreshSharing();}
    }
    async Task LaunchClient(){
        if(clientBusy || tray==null || tray.Sharing.Current!=DesktopKind.Local)return;
        int mode=Providers.SelectedIndex,rev=shareRevision;
        string file=clientPath;
        bool startedHere=false;
        clientBusy=true;Feedback("正在检查远控软件…");RefreshSharing();
        try {
            string hash=mode==2?null:await Task.Run(()=>SharingClient.Validate(file,mode==0));
            // Checking a signature can take a few seconds. Only act on a
            // still-visible, current request from the unlocked local desktop.
            if(rev!=shareRevision || quitting || !Panel.IsVisible || tray.Sharing.Current!=DesktopKind.Local)return;
            if(!tray.Sharing.Active){tray.Sharing.Start();startedHere=true;}
            if(mode==2)SharingClient.OpenAssist();
            else SharingClient.Open(file,mode==0,hash);
            Feedback("本机保活已开启，请在远控软件中确认连接。");
        }catch(System.ComponentModel.Win32Exception e) {
            if(startedHere)tray.Sharing.Stop("程序未打开");
            Feedback(e.NativeErrorCode==1223?"已取消打开。":Why(e));
        }catch(Exception e){
            if(startedHere)tray.Sharing.Stop("程序未打开");
            Feedback(Why(e));
        }finally{
            clientBusy=false;
            if(!quitting){tray.RefreshIcon();Refresh(false);}
        }
    }
    async Task ShowClientId(){
        if(clientBusy || tray==null || tray.Sharing.Current!=DesktopKind.Local)return;
        int rev=shareRevision;
        string path=clientPath;
        clientBusy=true;Feedback("正在读取 AnyDesk 设备 ID…");RefreshSharing();
        try{
            string number=await Task.Run(()=>SharingClient.Address(path));
            if(quitting || rev!=shareRevision || !Panel.IsVisible || tray.Sharing.Current!=DesktopKind.Local)return;
            if(number==null){Feedback("请在已打开的 AnyDesk 窗口中查看本机地址。");return;}
            Feedback("本机 ID　"+number+"　·　30 秒后隐藏");
            addressShown=true;addressUntil=DateTime.UtcNow.AddSeconds(30);
        }catch(Exception e){Feedback(Why(e));}
        finally{clientBusy=false;if(!quitting)RefreshSharing();}
    }
}
}
