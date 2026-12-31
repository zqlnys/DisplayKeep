using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace DisplayKeep {
// No host service or incoming network listener. The selected client owns
// its visible connection prompts, authentication and disconnect controls.
internal static class SharingClient {
    internal const string Site="https://anydesk.com/zh/downloads/windows";
    const string Key=@"Software\DisplayKeep\Sharing";
    const string Publisher="AnyDesk Software GmbH";
    const string Assist="MicrosoftCorporationII.QuickAssist_8wekyb3d8bbwe!App";
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct TrustFile {
        internal int size;
        [MarshalAs(UnmanagedType.LPWStr)]internal string path;
        internal IntPtr file,subject;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct TrustData {
        internal int size;
        internal IntPtr policy,sip;
        internal int ui,revocation,choice;
        internal IntPtr info;
        internal int action;
        internal IntPtr state,url;
        internal int flags,context;
        internal IntPtr signature;
    }
    [DllImport("wintrust.dll",ExactSpelling=true)]
    static extern int WinVerifyTrust(IntPtr parent,ref Guid action,ref TrustData data);
    static bool TrustedPublisher(string path) {
        var action=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        var info=new TrustFile{size=Marshal.SizeOf(typeof(TrustFile)),path=path};
        IntPtr buffer=Marshal.AllocHGlobal(info.size);
        try{
            Marshal.StructureToPtr(info,buffer,false);
            try{
                var trust=new TrustData{size=Marshal.SizeOf(typeof(TrustData)),ui=2,choice=1,info=buffer};
                if(WinVerifyTrust(new IntPtr(-1),ref action,ref trust)!=0)return false;
                using(var certificate=X509Certificate.CreateFromSignedFile(path))
                using(var cert=new X509Certificate2(certificate))
                    return cert.GetNameInfo(X509NameType.SimpleName,false)==Publisher &&
                        FileVersionInfo.GetVersionInfo(path).ProductName=="AnyDesk";
            }finally{Marshal.DestroyStructure(buffer,typeof(TrustFile));}
        }finally{Marshal.FreeHGlobal(buffer);}
    }
    static string Read(string key) {
        return Registry.GetValue(@"HKEY_CURRENT_USER\"+Key,key,null) as string;
    }
    internal static string FindAnyDesk(){
        string selected=Read("AnyDesk");
        if(!String.IsNullOrEmpty(selected))return selected;
        foreach(string folder in new[]{Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                 Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)}) {
            if(String.IsNullOrEmpty(folder))continue;
            var file=Path.Combine(folder,"AnyDesk","AnyDesk.exe");
            if(File.Exists(file))return file;
        }
        var portable=Path.Combine(App.Home,"Clients","AnyDesk.exe");
        if(File.Exists(portable))return portable;
        string downloads=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var download=Path.Combine(downloads,"Downloads","AnyDesk.exe");
        return File.Exists(download)?download:null;
    }
    internal static string Selected {get{return Read("File");}}
    internal static bool IsSelected(bool anyDesk){return !String.IsNullOrEmpty(Read(anyDesk?"AnyDesk":"File"));}
    internal static int Preferred {
        get{
            try{
                var raw=Registry.GetValue(@"HKEY_CURRENT_USER\"+Key,"Provider",0);
                return raw is int && (int)raw>=0 && (int)raw<=2?(int)raw:0;
            }catch{return 0;}
        }
        set {
            if(value<0 || value>2)return;
            using(var key=Registry.CurrentUser.CreateSubKey(Key))
                key.SetValue("Provider",value,RegistryValueKind.DWord);
        }
    }
    internal static string Validate(string path,bool anyDesk) {
        if(String.IsNullOrEmpty(path) || path.Length<4 || path[1]!=':' || path[2]!='\\' ||
           path.IndexOf(':',2)>=0 || !String.Equals(Path.GetExtension(path),".exe",StringComparison.OrdinalIgnoreCase) ||
           !String.Equals(Path.GetFullPath(path),path,StringComparison.OrdinalIgnoreCase) ||
           new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed || !File.Exists(path) ||
           (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0 ||
           String.Equals(path,App.Exe,StringComparison.OrdinalIgnoreCase))
            throw new IOException("请重新选择本地硬盘上的远控程序（.exe）。");
        using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(input.Length<2 || input.Length>512L*1024*1024 || input.ReadByte()!='M' || input.ReadByte()!='Z')
                throw new IOException("文件不是有效的 Windows 程序，或超过了 512 MB。");
            if(anyDesk && !TrustedPublisher(path))
                throw new InvalidOperationException("无法确认 AnyDesk 官方数字签名。请从官网获取最新版。");
            input.Position=0;
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(input)).Replace("-","");
        }
    }
    internal static void Save(bool anyDesk,string path,string hash) {
        App.NeedUser();
        using(var key=Registry.CurrentUser.CreateSubKey(Key)) {
            string slot=anyDesk?"AnyDesk":"File";
            key.DeleteValue(slot,false);
            if(!anyDesk)key.DeleteValue("FileHash",false);
            if(!String.IsNullOrEmpty(path)){
                if(!anyDesk)key.SetValue("FileHash",hash,RegistryValueKind.String);
                key.SetValue(slot,path,RegistryValueKind.String);
            }
        }
    }
    // The generic path is selected and confirmed by the user. No arguments,
    // shell scripts or administrator verbs are accepted. Never auto-launch.
    internal static void Open(string path,bool anyDesk,string hash) {
        App.NeedUser();
        if(!String.Equals(path,anyDesk?FindAnyDesk():Selected,StringComparison.OrdinalIgnoreCase) ||
           (!anyDesk && (String.IsNullOrEmpty(hash) || hash!=Read("FileHash"))))
            throw new IOException("所选远控程序已更改，请重新选择并确认。");
        using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
        using(var sha=SHA256.Create()){
            if(BitConverter.ToString(sha.ComputeHash(file)).Replace("-","")!=hash)
                throw new IOException("远控程序已更新，请重新确认。");
            var info=new ProcessStartInfo(path){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(path)};
            using(var child=Process.Start(info)){}
        }
    }
    internal static void OpenAssist() {
        App.NeedUser();
        string explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
        using(var child=Process.Start(new ProcessStartInfo(explorer,"shell:AppsFolder\\"+Assist){UseShellExecute=false})){}
    }
    internal static string ParseId(string output) {
        string value=(output??"").Trim().Replace(" ","");
        return Regex.IsMatch(value,@"\A[0-9]{6,12}\z") ? value:null;
    }
    // Only requested by the address button, only for an already open copy
    // of the signed vendor binary. No device ID or secret is logged or saved.
    internal static string Address(string path) {
        App.NeedUser();
        if(String.IsNullOrEmpty(path))return null;
        bool open=false;
        foreach(var proc in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path))){
            using(proc)try{
                if(proc.SessionId==App.Session && String.Equals(proc.MainModule.FileName,path,StringComparison.OrdinalIgnoreCase))open=true;
            }catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
        }
        if(!open)return null;
        using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
            Validate(path,true);
            var info=new ProcessStartInfo(path,"--get-id"){
                UseShellExecute=false,RedirectStandardOutput=true,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(path)};
            using(var cmd=Process.Start(info)){
                var read=cmd.StandardOutput.ReadToEndAsync();
                if(!cmd.WaitForExit(4500) || !read.Wait(500) || cmd.ExitCode!=0)return null;
                return ParseId(read.Result);
            }
        }
    }
}
}
