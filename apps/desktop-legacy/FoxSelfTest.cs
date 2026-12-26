using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.IO;
using System.Threading;
using System.Text;
using System.Linq;
namespace DicodePing.Legacy {
 internal static class FoxSelfTest {
    static void Assert(bool condition,string message){if(!condition)throw new Exception(message);}
    static byte[] Read(Stream s,int n){var result=new byte[n];int pos=0;while(pos<n){int got=s.Read(result,pos,n-pos);if(got==0)throw new EndOfStreamException();pos+=got;}return result;}
    static void Write(Stream s,params byte[] bytes){s.Write(bytes,0,bytes.Length);}
    static int Free(){var l=new TcpListener(IPAddress.Loopback,0);l.Start();int port=((IPEndPoint)l.LocalEndpoint).Port;l.Stop();return port;}
    internal static int Run(string root) {
        string log=Path.Combine(root,"fox-self-test.log");
        string data=Path.Combine(Path.GetTempPath(),"DicodeFoxLegacyTest-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(data);
        try {
            if(File.Exists(Path.Combine(root,"fox","dicode-fox.exe"))){
                using(var fox=new FoxSession(root,data)){
                    bool rejected=false;try{fox.Request(LegacyConfig.Obj("operation","invalid","tls_fragmentation","invalid"),CancellationToken.None);}
                    catch(FoxProtocolException ex){rejected=ex.Code=="input";}
                    Assert(rejected&&!fox.IsRunning,"Real helper private-input rejection and stop");
                }
            }
            var response=FoxProtocol.ParseResponse("{\"ok\":true,\"event\":\"ready\",\"entry_route\":\"fox-direct\",\"listen\":\"127.0.0.1:12345\",\"state\":{\"email\":\"fixture@example.test\",\"access_token\":\"fixture-token\",\"expires_at\":1800000000}}");
            Assert(FoxProtocol.ReadyPort(response)==12345,"Ready parsing");
            var vault=new FoxVault(data);vault.Save(FoxProtocol.Child(response,"state"));Assert(FoxProtocol.Get(vault.Read(),"access_token")=="fixture-token","DPAPI roundtrip");
            Assert(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(data,"fox-account.dpapi"))).Contains("fixture-token"),"Unencrypted account");
            vault.Remove();Assert(vault.Read()==null,"Remove account");
            foreach(string address in new[]{"0.0.0.0:123","127.0.0.1:0","127.0.0.1:65536","127.0.0.1.example:99"}){
                response["listen"]=address;bool denied=false;try{FoxProtocol.ReadyPort(response);}catch(InvalidDataException){denied=true;}Assert(denied,"Invalid helper endpoint accepted");
            }
            response["listen"]="127.0.0.1:12345";response["entry_route"]="fox-via-warp";
            bool routeDenied=false;try{FoxProtocol.ReadyPort(response);}catch(InvalidDataException){routeDenied=true;}Assert(routeDenied,"Unexpected route accepted");
            bool errorDenied=false;try{FoxProtocol.ParseResponse("{\"ok\":false,\"error\":\"credentials\",\"message\":\"private-secret\"}");}catch(FoxProtocolException ex){errorDenied=!ex.Message.Contains("private-secret");}Assert(errorDenied,"Private error leaked");
            var server=new TcpListener(IPAddress.Loopback,0);server.Start();int upstream=((IPEndPoint)server.LocalEndpoint).Port;
            Exception serverError=null;
            var thread=new Thread(delegate(){
                try{using(var c=server.AcceptTcpClient()){
                    c.ReceiveTimeout=10000;c.SendTimeout=10000;var s=c.GetStream();
                    var greet=Read(s,2);Assert(greet[0]==5,"Mock SOCKS version");Read(s,greet[1]);Write(s,5,0);
                    var req=Read(s,4);Assert(req[0]==5&&req[1]==1&&req[3]==3,"Mock SOCKS domain command");
                    int size=s.ReadByte();Assert(Encoding.ASCII.GetString(Read(s,size))=="example.invalid","Domain should reach remote Fox SOCKS, not local DNS");Assert(Read(s,2).SequenceEqual(new byte[]{31,144}),"Mock target port");
                    Write(s,5,0,0,1,127,0,0,1,0,0);
                    Assert(Encoding.ASCII.GetString(Read(s,4))=="PING","Mock tunnel payload");Write(s,80,79,78,71);
                }}catch(Exception ex){serverError=ex;}
            });thread.IsBackground=true;thread.Start();
            try{
                using(var bridge=new CoreSession(root,data)){
                    int port=Free();bridge.Start(LegacyConfig.Parse("socks5://127.0.0.1:"+upstream),port);
                    using(var c=new TcpClient("127.0.0.1",port)){
                        c.ReceiveTimeout=10000;c.SendTimeout=10000;var s=c.GetStream();
                        Write(s,5,1,0);Assert(Read(s,2).SequenceEqual(new byte[]{5,0}),"Bridge greet");
                        var host=Encoding.ASCII.GetBytes("example.invalid");Write(s,5,1,0,3,(byte)host.Length);Write(s,host);Write(s,31,144);var result=Read(s,4);
                        Assert(result[1]==0,"Bridge connect");int tail=result[3]==1?4:result[3]==4?16:s.ReadByte();Read(s,tail+2);
                        Write(s,80,73,78,71);Assert(Encoding.ASCII.GetString(Read(s,4))=="PONG","Bridge payload");
                    }
                    Assert(thread.Join(10000),"Mock upstream timed out");if(serverError!=null)throw serverError;bridge.Stop();
                }
            }finally{server.Stop();}
            File.WriteAllText(log,"PASS "+(Environment.Is64BitProcess?"x64":"x86")+" Fox private response validation, DPAPI vault, redaction, real sing-box local bridge to mock SOCKS upstream. No provider or proxy settings touched.");return 0;
        }catch(Exception ex){File.WriteAllText(log,"FAIL "+ex.ToString());return 1;}
        finally{try{if(Directory.Exists(data)&&Directory.GetFileSystemEntries(data).Length==0)Directory.Delete(data);}catch(IOException){}}
    }
 }
}
