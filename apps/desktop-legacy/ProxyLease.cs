using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace DicodePing.Legacy {
    // Optional Windows Internet Settings lease. Only user-selected use; recover after a crash on next launch.
    internal sealed class ProxyLease {
        const string Key=@"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
        readonly string file;
        internal ProxyLease(string data){file=Path.Combine(data,"proxy-recovery.bin");}
        internal bool Exists {get{return File.Exists(file);}}
        [DllImport("wininet.dll",SetLastError=true)]
        static extern bool InternetSetOption(IntPtr handle,int option,IntPtr buffer,int size);
        static void Notify(){InternetSetOption(IntPtr.Zero,39,IntPtr.Zero,0);InternetSetOption(IntPtr.Zero,37,IntPtr.Zero,0);}
        internal void Acquire(int port) {
            if(Exists)throw new InvalidOperationException("Recover the previous proxy settings before connecting.");
            string address="127.0.0.1:"+port;
            using(var k=Registry.CurrentUser.OpenSubKey(Key,true)) {
                if(k==null)throw new InvalidOperationException("Windows Internet Settings are unavailable.");
                if(!String.IsNullOrEmpty(Convert.ToString(k.GetValue("AutoConfigURL",""))))throw new InvalidOperationException("A PAC script is configured. Use the local proxy manually instead of replacing managed settings.");
                object enable=k.GetValue("ProxyEnable"),server=k.GetValue("ProxyServer");
                if(enable!=null && !(enable is int) || server!=null && !(server is string))throw new InvalidOperationException("Unexpected existing Windows proxy settings; use the local proxy manually.");
                var record=LegacyConfig.Obj("oldEnable",enable,"oldServer",server,"address",address);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                var bytes=ProtectedData.Protect(Encoding.UTF8.GetBytes(LegacyConfig.Json.Serialize(record)),null,DataProtectionScope.CurrentUser);
                using(var f=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(bytes,0,bytes.Length);f.Flush(true);}
                try {
                    k.SetValue("ProxyServer",address,RegistryValueKind.String);
                    k.SetValue("ProxyEnable",1,RegistryValueKind.DWord);
                    Notify();
                } catch {
                    // This is an incomplete operation in this process, so restore the exact saved values.
                    Restore(k,"ProxyEnable",enable,RegistryValueKind.DWord);
                    Restore(k,"ProxyServer",server,RegistryValueKind.String);
                    Notify();File.Delete(file);throw;
                }
            }
        }
        static void Restore(RegistryKey k,string name,object value,RegistryValueKind kind){
            if(value==null)k.DeleteValue(name,false);
            else k.SetValue(name,value,kind);
        }
        internal bool Release() {
            if(!Exists)return true;
            var bytes=ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser);
            var record=LegacyConfig.Json.DeserializeObject(Encoding.UTF8.GetString(bytes)) as Dictionary<string,object>;
            if(record==null)throw new InvalidDataException("Invalid proxy recovery record.");
            using(var k=Registry.CurrentUser.OpenSubKey(Key,true)) {
                if(k==null)throw new InvalidOperationException("Windows Internet Settings are unavailable.");
                string current=Convert.ToString(k.GetValue("ProxyServer",""));
                object currentEnable=k.GetValue("ProxyEnable");
                int enabled=Convert.ToInt32(currentEnable??0);
                if(!String.Equals(current,(string)record["address"],StringComparison.OrdinalIgnoreCase) || (enabled!=1 && !Object.Equals(currentEnable,record["oldEnable"]))) {
                    // Another application or the user changed proxy settings. Never overwrite them.
                    File.Delete(file); return false;
                }
                Restore(k,"ProxyEnable",record["oldEnable"],RegistryValueKind.DWord);
                Restore(k,"ProxyServer",record["oldServer"],RegistryValueKind.String);
                Notify(); File.Delete(file); return true;
            }
        }
    }
}
