using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DicodePing.Legacy {
 internal sealed class FoxProtocolException:Exception {
    internal readonly string Code;
    internal FoxProtocolException(string code):base(FoxProtocol.ErrorMessage(code)){Code=code;}
 }
 internal static class FoxProtocol {
    internal static string ErrorMessage(string code) {
        switch(code){
           case "account_not_found":return "No Mozilla account for this email. Create it on the official Mozilla page.";
           case "credentials":return "Incorrect Mozilla email or password.";
           case "login_required":return "Mozilla session expired. Sign in again.";
           case "verification_required":case "session_unconfirmed":return "Mozilla requires additional verification. Complete available verification on the official Mozilla page and retry; this legacy client cannot transfer embedded browser sessions.";
           case "quota_exceeded":return "Mozilla VPN allowance exhausted.";
           case "region_unavailable":return "Mozilla does not serve the region.";
           case "port_in_use":return "The local Fox proxy port is in use.";
           case "unreachable":return "No Fox route passed the provider's traffic test. No direct fallback.";
           case "cancelled":return "Cancelled.";
           case "activation_required":return "Mozilla rejected VPN activation.";
           case "input":return "Invalid Fox input.";
           case "trust":return "The trust store could not be loaded.";
           default:return "Fox could not complete the request. Check the connection or try again.";
        }
    }
    internal static string Get(Dictionary<string,object> d,string key) {
        object value;return d!=null&&d.TryGetValue(key,out value)&&value!=null?Convert.ToString(value,System.Globalization.CultureInfo.InvariantCulture):"";
    }
    internal static Dictionary<string,object> Child(Dictionary<string,object> d,string key) {
        object value;return d!=null&&d.TryGetValue(key,out value)?value as Dictionary<string,object>:null;
    }
    internal static bool True(Dictionary<string,object> d,string key) {return String.Equals(Get(d,key),"True",StringComparison.OrdinalIgnoreCase);}
    internal static Dictionary<string,object> ParseResponse(string line) {
        if(String.IsNullOrEmpty(line)||line.Length>1024*1024)throw new IOException("Missing or invalid private Fox response.");
        Dictionary<string,object> response;
        try{response=LegacyConfig.Json.DeserializeObject(line) as Dictionary<string,object>;}
        catch(ArgumentException){throw new IOException("Invalid private Fox response.");}
        if(response==null)throw new IOException("Invalid private Fox response.");
        if(!True(response,"ok"))throw new FoxProtocolException(Get(response,"error"));
        return response;
    }
    internal static Dictionary<string,object> ValidateState(Dictionary<string,object> state) {
        if(state==null)throw new InvalidDataException("Mozilla did not return account state.");
        string email=Get(state,"email"),access=Get(state,"access_token"),refresh=Get(state,"refresh_token"),session=Get(state,"session_token");
        if(email.Length>254||!email.Contains("@")||access.Length>32768||refresh.Length>32768||session.Length>64)
            throw new InvalidDataException("Invalid private account state.");
        if(session.Length>0) {
            if(session.Length!=64||!session.All(Uri.IsHexDigit))throw new InvalidDataException("Invalid private verification state.");
        } else {
            long expires; if(access.Length==0||!Int64.TryParse(Get(state,"expires_at"),out expires)||expires<=0)
                throw new InvalidDataException("Mozilla did not issue an account grant.");
        }
        // Only permit the helper's explicit state schema, never an arbitrary response field.
        var clean=LegacyConfig.Obj("email",email);
        foreach(string key in new[]{"access_token","refresh_token","session_token","verification_method","expires_at"}) {
            object value;if(state.TryGetValue(key,out value)&&value!=null)clean[key]=value;
        }
        return clean;
    }
    internal static int ReadyPort(Dictionary<string,object> d) {
        if(Get(d,"event")!="ready"||Get(d,"entry_route")!="fox-direct")throw new InvalidDataException("Fox helper did not confirm the requested route.");
        string address=Get(d,"listen");
        int port;
        if(!address.StartsWith("127.0.0.1:",StringComparison.Ordinal)||!Int32.TryParse(address.Substring(10),out port)||port<1||port>65535)
            throw new InvalidDataException("Fox helper returned a non-loopback or invalid endpoint.");
        return port;
    }
 }
 internal sealed class FoxVault {
    readonly string file;
    readonly object gate=new object();
    internal FoxVault(string data){file=Path.Combine(data,"fox-account.dpapi");}
    internal Dictionary<string,object> Read() {
        lock(gate){
          if(!File.Exists(file))return null;
          byte[] clear=ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser);
          try{return FoxProtocol.ValidateState(LegacyConfig.Json.DeserializeObject(Encoding.UTF8.GetString(clear)) as Dictionary<string,object>);}
          finally{Array.Clear(clear,0,clear.Length);}
        }
    }
    internal void Save(Dictionary<string,object> state) {
        lock(gate) {
            var clean=FoxProtocol.ValidateState(state);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            byte[] clear=Encoding.UTF8.GetBytes(LegacyConfig.Json.Serialize(clean));
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                byte[] encrypted=ProtectedData.Protect(clear,null,DataProtectionScope.CurrentUser);
                using(var writer=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){writer.Write(encrypted,0,encrypted.Length);writer.Flush(true);}
                if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
            }finally{Array.Clear(clear,0,clear.Length);if(File.Exists(temp))File.Delete(temp);}
        }
    }
    internal void Remove(){lock(gate){if(File.Exists(file))File.Delete(file);}}
 }
 internal sealed class FoxSession:IDisposable {
    readonly string root,data;
    readonly FoxVault vault;
    readonly object gate=new object();
    Process helper;
    Thread monitor;
    internal Dictionary<string,object> Account {get;private set;}
    internal FoxSession(string root,string data){this.root=root;this.data=data;vault=new FoxVault(data);}
    internal FoxVault Vault{get{return vault;}}
    internal bool IsRunning {get{lock(gate){try{return helper!=null&&!helper.HasExited;}catch{return false;}}}}
    internal string VerifiedHelper() {
        string exe=Path.Combine(root,"fox","dicode-fox.exe");
        string pin=Path.Combine(root,"fox","dicode-fox.sha256");
        if(!File.Exists(exe)||!File.Exists(pin))throw new InvalidOperationException("The verified Fox helper is not included in this package.");
        string expected=File.ReadAllText(pin).Trim();
        if(expected.Length!=64||!String.Equals(expected,CoreSession.Hash(exe),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Fox helper checksum mismatch. Reinstall the complete package.");
        return exe;
    }
    Process Begin(Dictionary<string,object> request,CancellationToken token) {
        token.ThrowIfCancellationRequested();string exe=VerifiedHelper();
        var p=new Process();
        p.StartInfo=new ProcessStartInfo(exe,""){WorkingDirectory=Path.GetDirectoryName(exe),UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        p.ErrorDataReceived+=delegate{}; // Private helper stderr can contain upstream metadata; do not persist/display.
        try{
            if(!p.Start())throw new IOException("The Fox helper could not start.");
            p.BeginErrorReadLine();
            // Always direct Fox. There is no automatic WARP or direct internet fallback.
            request["automatic_warp"]=false;
            request["config_cache"]=Path.Combine(data,"fox-cache");
            request["state"]=request.ContainsKey("state")?request["state"]:LegacyConfig.Obj();
            byte[] payload=Encoding.UTF8.GetBytes(LegacyConfig.Json.Serialize(request)+"\n");
            try{p.StandardInput.BaseStream.Write(payload,0,payload.Length);p.StandardInput.BaseStream.Flush();}
            finally{Array.Clear(payload,0,payload.Length);request.Remove("password");request.Remove("code");}
            lock(gate)helper=p;token.ThrowIfCancellationRequested();
            return p;
        }catch{lock(gate){if(helper==p)helper=null;}StopProcess(p);throw;}
    }
    static string ReadResponse(Process p,int timeout) {
        var task=p.StandardOutput.ReadLineAsync();
        if(!task.Wait(timeout))throw new TimeoutException("Fox helper timed out.");
        return task.Result;
    }
    internal Dictionary<string,object> Request(Dictionary<string,object> request,CancellationToken token) {
        Stop();Process p=Begin(request,token);
        try {
            var response=FoxProtocol.ParseResponse(ReadResponse(p,160000));token.ThrowIfCancellationRequested();
            var state=FoxProtocol.Child(response,"state");
            if(state!=null) vault.Save(state);
            return response;
        }finally{Stop();}
    }
    internal int Start(string country,CancellationToken token) {
        Stop();var state=vault.Read();
        if(state==null||FoxProtocol.Get(state,"session_token")!="")throw new InvalidOperationException("Sign in and verify the Mozilla account first.");
        Process p=Begin(LegacyConfig.Obj("operation","serve","state",state,"country",country,"listen","127.0.0.1:0"),token);
        try{
            var response=FoxProtocol.ParseResponse(ReadResponse(p,200000));token.ThrowIfCancellationRequested();
            int port=FoxProtocol.ReadyPort(response);
            vault.Save(FoxProtocol.Child(response,"state"));
            Account=FoxProtocol.Child(response,"account");
            monitor=new Thread(delegate(){
                try{
                    string line;while((line=p.StandardOutput.ReadLine())!=null) {
                        var update=FoxProtocol.ParseResponse(line);
                        if(FoxProtocol.Get(update,"event")=="state")vault.Save(FoxProtocol.Child(update,"state"));
                        if(FoxProtocol.Get(update,"event")=="quota")Account=FoxProtocol.Child(update,"account");
                    }
                }catch{try{if(!p.HasExited)p.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}}
            });monitor.IsBackground=true;monitor.Start();
            return port;
        }catch{Stop();throw;}
    }
    static void StopProcess(Process p) {
        if(p==null)return;
        try{
            try{p.StandardInput.Close();}catch(InvalidOperationException){}catch(IOException){}
            if(!p.WaitForExit(2500)){p.Kill();p.WaitForExit(3000);}
        }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        finally{p.Dispose();}
    }
    internal void Stop() {
        Process p;lock(gate){p=helper;helper=null;}
        StopProcess(p);
        if(monitor!=null&&monitor!=Thread.CurrentThread)monitor.Join(3500);
        monitor=null;Account=null;
    }
    public void Dispose(){Stop();}
 }
}
