using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace DisplayKeep {
// Only the setup action is elevated. The running tray and the WTS connection
// request stay in the interactive user's process. Never accept a SID, session
// number, command line, executable path or security descriptor from the caller.
internal enum ConsoleRight { Unknown, Missing, Available, Managed, Denied }
internal static class ConsoleAccess {
    const int Disconnect = 0x200;
    const string Key = @"SOFTWARE\DisplayKeep\ConsolePermission";
    // WTS requires both ACL flags even when the only edit is in the DACL.
    const int AclParts=4|8;
    const string Terminal="Console";
    [DllImport("wtsapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool WTSGetListenerSecurity(IntPtr server,IntPtr reserved,int flags,string listener,
        int parts,byte[] buffer,int length,out int needed);
    [DllImport("wtsapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool WTSSetListenerSecurity(IntPtr server,IntPtr reserved,int flags,string listener,
        int parts,byte[] buffer);
    [DllImport("wtsapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool WTSQuerySessionInformation(IntPtr server,int session,int cls,out IntPtr data,out int length);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr data);

    static string Field(int info) {
        IntPtr p; int bytes;
        if(!WTSQuerySessionInformation(IntPtr.Zero,App.Session,info,out p,out bytes))
            throw new System.ComponentModel.Win32Exception();
        try {
            if(bytes<4 || p==IntPtr.Zero)throw new InvalidOperationException("无法识别当前登录账户。");
            return Marshal.PtrToStringUni(p,bytes/2).TrimEnd('\0');
        }finally {WTSFreeMemory(p);}
    }
    static SecurityIdentifier Owner() {
        // With over-the-shoulder UAC the administrator and the owner of this
        // Windows desktop are different. Use the actual session's identity.
        var sid=(SecurityIdentifier)new NTAccount(Field(7),Field(5)).Translate(typeof(SecurityIdentifier));
        if(App.Session<=0 || !sid.IsAccountSid())throw new InvalidOperationException("当前会话不属于交互式用户。");
        return sid;
    }
    static string Read() {
        byte[] data=new byte[8192];int n;
        if(!WTSGetListenerSecurity(IntPtr.Zero,IntPtr.Zero,0,Terminal,AclParts,data,data.Length,out n)){
            int code=Marshal.GetLastWin32Error();
            if(code!=122 || n<=0 || n>1024*1024)throw new Win32Exception(code);
            data=new byte[n];
            if(!WTSGetListenerSecurity(IntPtr.Zero,IntPtr.Zero,0,Terminal,AclParts,data,data.Length,out n))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        return new RawSecurityDescriptor(data,0).GetSddlForm(AccessControlSections.All);
    }
    static void Save(string text) {
        var sd=Parse(text);var data=new byte[sd.BinaryLength];sd.GetBinaryForm(data,0);
        if(!WTSSetListenerSecurity(IntPtr.Zero,IntPtr.Zero,0,Terminal,AclParts,data)){
            int code=Marshal.GetLastWin32Error();
            throw new InvalidOperationException("控制台权限未更新（Windows "+code+"）。"+new Win32Exception(code).Message);
        }
    }
    static RawSecurityDescriptor Parse(string text) {
        var sd=new RawSecurityDescriptor(text);
        if(sd.DiscretionaryAcl==null || sd.DiscretionaryAcl.Count==0)
            throw new InvalidOperationException("控制台权限不可用，未修改。");
        return sd;
    }
    static bool Marked(SecurityIdentifier sid){
        return Object.Equals(Registry.GetValue(@"HKEY_LOCAL_MACHINE\"+Key,sid.Value,null),Disconnect);
    }
    static bool Exact(GenericAce a,SecurityIdentifier sid) {
        var c=a as CommonAce;
        return c!=null && c.AceType==AceType.AccessAllowed && c.AceFlags==AceFlags.None &&
            c.SecurityIdentifier==sid && c.AccessMask==Disconnect;
    }
    internal static ConsoleRight Inspect() {
        try {
            using(var user=WindowsIdentity.GetCurrent())
            {
                var sid=user.User;
                if(Owner()!=sid)return ConsoleRight.Unknown;
                var membership=new HashSet<string>(StringComparer.OrdinalIgnoreCase){sid.Value};
                foreach(var g in user.Groups)membership.Add(g.Value);
                bool own=false,allowed=false;
                foreach(GenericAce a in Parse(Read()).DiscretionaryAcl) {
                    var entry=a as CommonAce;
                    if(entry==null || !membership.Contains(entry.SecurityIdentifier.Value) ||
                            (entry.AccessMask&Disconnect)==0)continue;
                    if(entry.AceType==AceType.AccessDenied)return ConsoleRight.Denied;
                    if(entry.AceType==AceType.AccessAllowed)allowed=true;
                    if(Exact(entry,sid))own=true;
                }
                if(own && Marked(sid))return ConsoleRight.Managed;
                return allowed?ConsoleRight.Available:ConsoleRight.Missing;
            }
        }catch{return ConsoleRight.Unknown;}
    }
    // A dedicated, single-bit entry can be removed without restoring an old
    // ACL over changes made later by the administrator.
    internal static string Edit(string text,SecurityIdentifier sid,bool add) {
        var sd=Parse(text);
        var rules=sd.DiscretionaryAcl;
        int slot=rules.Count,found=-1;
        for(int i=0;i<rules.Count;i++){
            if(rules[i].IsInherited)slot=Math.Min(slot,i);
            var ace=rules[i] as KnownAce;
            if(ace==null || ace.SecurityIdentifier!=sid)continue;
            if(!Exact(ace,sid)||found!=-1)throw new InvalidOperationException("此账户已有自定义控制台权限，已保留原设置。");
            found=i;
        }
        if(add) {
            if(found>=0)throw new InvalidOperationException("权限已存在。");
            rules.InsertAce(slot,new CommonAce(AceFlags.None,AceQualifier.AccessAllowed,Disconnect,sid,false,null));
        } else {
            if(found<0)throw new InvalidOperationException("未找到可撤销的授权。");
            rules.RemoveAce(found);
        }
        return sd.GetSddlForm(AccessControlSections.All);
    }
    static string Normalize(string sd){return Parse(sd).GetSddlForm(AccessControlSections.All);}
    internal static int Manage(bool add) {
        if(!App.Admin || App.Session<=0 || App.State()!=0)
            throw new InvalidOperationException("请在已连接的当前用户桌面完成管理员授权。");
        var sid=Owner();
        if(!add && !Marked(sid))throw new InvalidOperationException("没有由本工具添加的本机授权。");
        using(var key=Registry.LocalMachine.CreateSubKey(Key))
        {
            string before=Read();
            string next=Edit(before,sid,add);
            if(Normalize(before)!=Edit(next,sid,!add))throw new InvalidOperationException("无法无损保留原有权限，未修改。");
            if(App.State()!=0 || Owner()!=sid)throw new InvalidOperationException("登录会话已改变。");
            if(Read()!=before)throw new InvalidOperationException("权限已变化，请稍后再试。");
            Save(next);
            try {
                if(Read()!=next)throw new InvalidOperationException("Windows 未确认所请求的控制台权限更改。");
                if(add)key.SetValue(sid.Value,Disconnect,RegistryValueKind.DWord);
                else key.DeleteValue(sid.Value,false);
            } catch {
                if(Read()==next)Save(before);
                throw;
            }
        }
        return 0;
    }
}
}
