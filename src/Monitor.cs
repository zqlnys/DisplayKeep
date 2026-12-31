using System;
using System.ComponentModel;
using System.Text;
using System.IO;
using System.Xml;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DisplayKeep {
internal static class MonitorDriver {
    const string Hardware=@"Root\MttVDD";
    const string OwnerKey=@"SOFTWARE\DisplayKeep";
    const string Config=@"C:\VirtualDisplayDriver\vdd_settings.xml";
    static readonly string[] Names={"MttVDD.inf","MttVDD.cat","MttVDD.dll","vdd_settings.xml"};
    static readonly string[] Hashes={
        "2CB2BBF71A3174BC37E5E12BE245EB8B767B6B3AAC0AB2B36DA55CCC61F943B9",
        "EE3501E3120210E16CF198B57CAC55B23F4AD41A58F597199D99C47D6A5F5AC8",
        "B0E39E6EA01171F1DCA7B047D09100400F40883CE6A4FE1B37EB80AC095D7828",
        "F2D9D56CB62AB7F406B47B0C351AEBE8B22486E7567953D591F69D439E03A535"};
    static readonly Guid Display=new Guid("4d36e968-e325-11ce-bfc1-08002be10318");
    static readonly IntPtr Bad=new IntPtr(-1);
    [StructLayout(LayoutKind.Sequential)]
    struct Device { public int Size; public Guid Class; public uint Node; public IntPtr Reserved; }
    static Device Blank() { return new Device{ Size=Marshal.SizeOf(typeof(Device)) }; }
    [DllImport("setupapi.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr SetupDiGetClassDevs(IntPtr cls,string enumerator,IntPtr hwnd,uint flags);
    [DllImport("setupapi.dll",SetLastError=true)] static extern bool SetupDiEnumDeviceInfo(IntPtr set,uint i,ref Device d);
    [DllImport("setupapi.dll",SetLastError=true)] static extern IntPtr SetupDiCreateDeviceInfoList(ref Guid cls,IntPtr hwnd);
    [DllImport("setupapi.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool SetupDiCreateDeviceInfo(IntPtr set,string name,ref Guid cls,string desc,IntPtr hwnd,uint flags,ref Device d);
    [DllImport("setupapi.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern bool SetupDiGetDeviceRegistryProperty(IntPtr set,ref Device d,uint prop,out uint type,byte[] buf,uint size,out uint needed);
    [DllImport("setupapi.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern bool SetupDiSetDeviceRegistryProperty(IntPtr set,ref Device d,uint prop,byte[] data,uint n);
    [DllImport("setupapi.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern bool SetupDiGetDeviceInstanceId(IntPtr set,ref Device d,StringBuilder id,int n,out int needed);
    [DllImport("setupapi.dll",SetLastError=true)] static extern bool SetupDiCallClassInstaller(uint action,IntPtr set,ref Device d);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("newdev.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern bool UpdateDriverForPlugAndPlayDevices(IntPtr win,string hw,string path,uint flags,[MarshalAs(UnmanagedType.Bool)] out bool reboot);
    [DllImport("newdev.dll",SetLastError=true)] static extern bool DiUninstallDevice(IntPtr win,IntPtr set,ref Device d,uint flags,[MarshalAs(UnmanagedType.Bool)] out bool reboot);
    [DllImport("cfgmgr32.dll")] static extern uint CM_Get_DevNode_Status(out uint status,out uint problem,uint node,uint flags);
    [DllImport("cfgmgr32.dll")] static extern uint CM_Get_Child(out uint child,uint parent,uint flags);
    [DllImport("cfgmgr32.dll")] static extern uint CM_Get_Sibling(out uint next,uint node,uint flags);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern uint CM_Get_Device_ID(uint node,StringBuilder id,int length,uint flags);

    internal sealed class Info {
        internal string Id;
        internal bool Started,HasMonitor,Mine;
        internal int Width;
        internal uint Problem;
        internal bool Present {get {return Id!=null;}}
        internal string Summary {
            get {
                if (!Present) return "未安装";
                if (!Started) return Problem==0 ? "正在启动" : "设备异常 · "+Problem;
                return HasMonitor ? "已识别虚拟屏" : "驱动已启动";
            }
        }
    }
    static string IdOf(IntPtr list,ref Device d) {
        var id=new StringBuilder(512); int n;
        if (!SetupDiGetDeviceInstanceId(list,ref d,id,id.Capacity,out n)) throw new Win32Exception();
        return id.ToString();
    }
    static bool HasDisplay(uint parent) {
        uint ch;
        if (CM_Get_Child(out ch,parent,0)!=0) return false;
        for(int i=0;i<32;i++) {
            var id=new StringBuilder(512);
            if (CM_Get_Device_ID(ch,id,id.Capacity,0)==0 && id.ToString().StartsWith("DISPLAY\\",StringComparison.OrdinalIgnoreCase)) return true;
            uint next; if (CM_Get_Sibling(out next,ch,0)!=0) break; ch=next;
        }
        return false;
    }
    internal static Info Inspect() { bool unused; return Find(false,out unused); }
    internal static string Describe() { return Inspect().Summary; }
    static Info Find(bool remove,out bool restart) {
        restart=false;
        string owner=Registry.GetValue(@"HKEY_LOCAL_MACHINE\"+OwnerKey,"DeviceInstance",null) as string;
        var result=new Info();
        IntPtr set=SetupDiGetClassDevs(IntPtr.Zero,"ROOT",IntPtr.Zero,6);
        if (set==Bad) throw new Win32Exception();
        try {
            byte[] buf=new byte[4096];
            for(uint i=0;;i++) {
                Device d=Blank();
                if (!SetupDiEnumDeviceInfo(set,i,ref d)) {
                    int err=Marshal.GetLastWin32Error();
                    if (err!=259) throw new Win32Exception(err);
                    break;
                }
                uint type,needed;
                if(!SetupDiGetDeviceRegistryProperty(set,ref d,1,out type,buf,(uint)buf.Length,out needed)) continue;
                string[] ids=Encoding.Unicode.GetString(buf,0,(int)needed).Split('\0');
                if (!Array.Exists(ids,s=>String.Equals(s,Hardware,StringComparison.OrdinalIgnoreCase) || String.Equals(s,"MttVDD",StringComparison.OrdinalIgnoreCase))) continue;
                result.Id=IdOf(set,ref d);
                result.Mine=String.Equals(result.Id,owner,StringComparison.OrdinalIgnoreCase);
                if (remove && !result.Mine) continue;
                uint status,problem;
                result.Started=CM_Get_DevNode_Status(out status,out problem,d.Node,0)==0 && (status&8)!=0;
                result.Problem=problem; result.HasMonitor=HasDisplay(d.Node);
                if(result.Mine) result.Width=Convert.ToInt32(Registry.GetValue(@"HKEY_LOCAL_MACHINE\"+OwnerKey,"Width",0));
                if (remove) {
                    if (!DiUninstallDevice(IntPtr.Zero,set,ref d,0,out restart)) throw new Win32Exception();
                    return result;
                }
                if(result.Mine) break;
            }
            if(remove) throw new InvalidOperationException("找不到由本工具创建的虚拟显示器，已保留其他设备。");
            return result;
        } finally { SetupDiDestroyDeviceInfoList(set); }
    }
    internal static void Verify() {
        for(int i=0;i<Names.Length;i++) if (App.Hash(App.Data(Names[i]))!=Hashes[i]) throw new IOException("驱动包完整性校验失败，已取消。");
    }
    internal static byte[] Profile(int width) {
        if (width!=1920 && width!=2560 && width!=3840) throw new ArgumentOutOfRangeException("width");
        var xml=new XmlDocument(); xml.XmlResolver=null;
        using(var s=new MemoryStream(App.Data(Names[3]))) xml.Load(s);
        string use=width.ToString();
        XmlNode res=xml.SelectSingleNode("/vdd_settings/resolutions");
        XmlNode chosen=res.SelectSingleNode("resolution[width='"+use+"']");
        if(chosen==null) throw new IOException("所选模式不受驱动支持。");
        res.RemoveAll(); res.AppendChild(chosen);
        xml.SelectSingleNode("/vdd_settings/monitors/count").InnerText="1";
        foreach(XmlNode n in xml.SelectNodes("/vdd_settings/global/g_refresh_rate[text()!='60']")) n.ParentNode.RemoveChild(n);
        xml.SelectSingleNode("/vdd_settings/auto_resolutions/preferred_mode/fallback_width").InnerText=use;
        xml.SelectSingleNode("/vdd_settings/auto_resolutions/preferred_mode/fallback_height").InnerText=(width*9/16).ToString();
        using(var b=new MemoryStream()){xml.Save(b);return b.ToArray();}
    }
    static void CleanProfile(string hash) {
        if (String.IsNullOrEmpty(hash) || !File.Exists(Config)) return;
        if ((File.GetAttributes(Config)&FileAttributes.ReparsePoint)!=0 ||
             (File.GetAttributes(Path.GetDirectoryName(Config))&FileAttributes.ReparsePoint)!=0) return;
        if(new FileInfo(Config).Length<50000 && App.Hash(File.ReadAllBytes(Config))==hash) File.Delete(Config);
    }
    static bool Add(int width) {
        Verify();
        if (Inspect().Present) throw new InvalidOperationException("已检测到虚拟显示驱动，未创建重复设备。");
        if (Directory.Exists(Path.GetDirectoryName(Config)) && (File.GetAttributes(Path.GetDirectoryName(Config))&FileAttributes.ReparsePoint)!=0)
            throw new IOException("虚拟屏配置目录是链接，已取消。");
        if (File.Exists(Config)) throw new IOException("检测到已有 VDD 配置，已保留原文件。\n"+Config);
        byte[] settings=Profile(width);
        string digest=App.Hash(settings);
        string stage=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"DisplayKeep-"+Guid.NewGuid().ToString("N"));
        IntPtr set=Bad; bool added=false,written=false;
        Device d=Blank();
        Directory.CreateDirectory(stage);
        try {
            for(int i=0;i<3;i++) App.WriteNew(Path.Combine(stage,Names[i]),App.Data(Names[i]));
            Directory.CreateDirectory(Path.GetDirectoryName(Config));
            App.WriteNew(Config,settings); written=true;
            Guid cls=Display; set=SetupDiCreateDeviceInfoList(ref cls,IntPtr.Zero);
            if(set==Bad) throw new Win32Exception();
            if(!SetupDiCreateDeviceInfo(set,"Display",ref cls,null,IntPtr.Zero,1,ref d)) throw new Win32Exception();
            byte[] hw=Encoding.Unicode.GetBytes(Hardware+"\0\0");
            if(!SetupDiSetDeviceRegistryProperty(set,ref d,1,hw,(uint)hw.Length)) throw new Win32Exception();
            if(!SetupDiCallClassInstaller(0x19,set,ref d)) throw new Win32Exception();
            added=true; string id=IdOf(set,ref d);
            bool restart;
            if (!UpdateDriverForPlugAndPlayDevices(IntPtr.Zero,Hardware,Path.Combine(stage,Names[0]),0,out restart)) throw new Win32Exception();
            using (var k=Registry.LocalMachine.CreateSubKey(OwnerKey)) {
                k.SetValue("DeviceInstance",id);
                k.SetValue("ConfigSHA256",digest);
                k.SetValue("Width",width,RegistryValueKind.DWord);
            }
            return restart;
        } catch {
            bool reboot;
            if (added && !DiUninstallDevice(IntPtr.Zero,set,ref d,0,out reboot)) throw new IOException("驱动安装未完成。请在设备管理器检查 Virtual Display Driver。");
            if (written) CleanProfile(digest);
            throw;
        } finally {
            if (set!=Bad) SetupDiDestroyDeviceInfoList(set);
            try { for (int i=0;i<3;i++) File.Delete(Path.Combine(stage,Names[i])); Directory.Delete(stage,false); } catch(IOException) { }
        }
    }
    static bool Remove() {
        bool restart;
        Find(true,out restart);
        using(var k=Registry.LocalMachine.OpenSubKey(OwnerKey,true)) {
            if (k!=null) {
                CleanProfile(k.GetValue("ConfigSHA256") as string);
                foreach(string v in new[]{"DeviceInstance","Width","ConfigSHA256"}) k.DeleteValue(v,false);
            }
        }
        return restart;
    }
    internal static int Manage(bool add) {
        if(App.State()!=0 || !App.Admin) throw new InvalidOperationException("请在已连接的桌面操作，并允许 Windows 管理员提示。");
        string[] args=Environment.GetCommandLineArgs();
        bool restart=add ? Add(args.Length==3 ? Int32.Parse(args[2]) : 1920) : Remove();
        if (restart) return 10;
        if(add) {
            for(int i=0;i<14;i++) { var state=Inspect(); if(state.Started && state.HasMonitor) return 0; Thread.Sleep(500); }
            return Inspect().Started ? 11 : 12;
        }
        return 0;
    }
}
}
