using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace DicodePing.Legacy {
    internal sealed class CoreSession : IDisposable {
        internal readonly string Root, Data;
        Process process;
        string runDirectory;
        internal CoreSession(string root,string data) {Root=root;Data=data;}
        internal bool IsRunning {get { try{return process!=null && !process.HasExited;}catch{return false;} }}
        internal static string Hash(string path) {
            using(var f=File.OpenRead(path)) using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(f)).Replace("-","").ToLowerInvariant();
        }
        internal string VerifiedCore() {
            string exe=Path.Combine(Root,"core","sing-box.exe");
            string expected=File.ReadAllText(Path.Combine(Root,"core","sing-box.sha256")).Trim();
            if(expected.Length!=64 || !String.Equals(expected,Hash(exe),StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("The legacy core is missing or its checksum changed. Reinstall the complete package.");
            return exe;
        }
        static Process StartProcess(string exe,string args,string cwd) {
            var p=new Process();
            p.StartInfo=new ProcessStartInfo(exe,args) {WorkingDirectory=cwd,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            // Do not display or persist credential-bearing native logs. Exit status is retained.
            p.OutputDataReceived+=delegate{}; p.ErrorDataReceived+=delegate{};
            if(!p.Start())throw new InvalidOperationException("Could not launch the connection engine.");
            p.BeginOutputReadLine(); p.BeginErrorReadLine();
            return p;
        }
        internal void Check(Dictionary<string,object> outbound,int port) {
            string exe=VerifiedCore();
            Directory.CreateDirectory(Data);
            string temp=Path.Combine(Data,"check-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try {
                File.WriteAllText(Path.Combine(temp,"config.json"),LegacyConfig.Config(outbound,port),new UTF8Encoding(false));
                using(var checker=StartProcess(exe,"check -c config.json",temp)) {
                    if(!checker.WaitForExit(15000)) {checker.Kill();checker.WaitForExit();throw new InvalidOperationException("Core configuration validation timed out.");}
                    if(checker.ExitCode!=0) throw new InvalidOperationException("sing-box rejected this profile. Verify the protocol, credentials and options, or import a compatible outbound JSON. Exit "+checker.ExitCode+".");
                }
            } finally { Cleanup(temp); }
        }
        internal void Start(Dictionary<string,object> outbound,int port) {
            Stop(); Check(outbound,port);
            string exe=VerifiedCore();
            // The test only checks whether this port is already in use, without changing any OS settings.
            using(var probe=new TcpClient()) {
                var ar=probe.BeginConnect(IPAddress.Loopback,port,null,null);
                if(ar.AsyncWaitHandle.WaitOne(350)) {
                    try {probe.EndConnect(ar); throw new InvalidOperationException("The local port is already occupied. Choose another port.");}
                    catch(SocketException){}
                }
            }
            runDirectory=Path.Combine(Data,"session-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(runDirectory);
            try {
                File.WriteAllText(Path.Combine(runDirectory,"config.json"),LegacyConfig.Config(outbound,port),new UTF8Encoding(false));
                process=StartProcess(exe,"run -c config.json",runDirectory);
                Stopwatch timer=Stopwatch.StartNew();
                while(timer.ElapsedMilliseconds<12000) {
                    if(process.HasExited)throw new InvalidOperationException("Connection engine stopped before opening the proxy (exit "+process.ExitCode+").");
                    if(Ready(port)) return;
                    Thread.Sleep(150);
                }
                throw new InvalidOperationException("Local proxy did not become ready.");
            } catch {Stop();throw;}
        }
        static bool Ready(int port) {
            try {
                using(var client=new TcpClient()) {
                    IAsyncResult pending=client.BeginConnect(IPAddress.Loopback,port,null,null);
                    if(!pending.AsyncWaitHandle.WaitOne(350)) return false;
                    client.EndConnect(pending); client.ReceiveTimeout=400;client.SendTimeout=400;
                    var stream=client.GetStream(); stream.Write(new byte[]{5,1,0},0,3);
                    return stream.ReadByte()==5 && stream.ReadByte()==0;
                }
            } catch(SocketException){return false;}catch(IOException){return false;}
        }
        internal void Stop() {
            var p=process; process=null;
            if(p!=null) {
                try {if(!p.HasExited){p.Kill();p.WaitForExit(5000);}}
                catch(InvalidOperationException){} catch(System.ComponentModel.Win32Exception){}
                finally {p.Dispose();}
            }
            if(runDirectory!=null){Cleanup(runDirectory);runDirectory=null;}
        }
        static void Cleanup(string ownedDirectory) {
            try {
                string config=Path.Combine(ownedDirectory,"config.json");
                if(File.Exists(config))File.Delete(config);
                Directory.Delete(ownedDirectory,false);
            } catch(IOException){}catch(UnauthorizedAccessException){}
        }
        public void Dispose(){Stop();}
    }
}
