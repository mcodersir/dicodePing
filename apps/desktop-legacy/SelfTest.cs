using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Collections.Generic;

namespace DicodePing.Legacy {
 internal static class SelfTest {
  static void Assert(bool b,string msg){if(!b)throw new Exception(msg);}
  static int FreePort(){var l=new TcpListener(IPAddress.Loopback,0);l.Start();int port=((IPEndPoint)l.LocalEndpoint).Port;l.Stop();return port;}
  static byte[] ReadExact(Stream stream,int n) {
    var b=new byte[n]; int pos=0;while(pos<n){int got=stream.Read(b,pos,n-pos);if(got==0)throw new EndOfStreamException();pos+=got;}return b;
  }
  static string Header(Stream s) {
    var bytes=new List<byte>();while(bytes.Count<8192) {
      int n=s.ReadByte();if(n<0)throw new IOException("EOF");bytes.Add((byte)n);
      int c=bytes.Count;if(c>=4&&bytes[c-4]==13&&bytes[c-3]==10&&bytes[c-2]==13&&bytes[c-1]==10)return Encoding.ASCII.GetString(bytes.ToArray());
    }throw new IOException("Header limit");
  }
  static void Write(Stream s,string text){var b=Encoding.ASCII.GetBytes(text);s.Write(b,0,b.Length);}
  internal static int Run(string root) {
    string report=Path.Combine(root,"self-test.log");
    string temp=Path.Combine(Path.GetTempPath(),"DicodePingLegacyTest-"+Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(temp);
    try {
      using(var core=new CoreSession(root,temp)) {
        Assert(LegacyConfig.Parse("vless://11111111-1111-1111-1111-111111111111@127.0.0.1:443?security=tls&type=ws&path=%2Fa&sni=example.com")["type"].Equals("vless"),"VLESS parse");
        Assert(LegacyConfig.Parse("trojan://fake@127.0.0.1:443?sni=example.com")["type"].Equals("trojan"),"Trojan parse");
        Assert(LegacyConfig.Parse("ss://"+Convert.ToBase64String(Encoding.UTF8.GetBytes("aes-128-gcm:secret"))+"@127.0.0.1:443")["type"].Equals("shadowsocks"),"Shadowsocks parse");
        string vmess=Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"add\":\"127.0.0.1\",\"port\":\"443\",\"id\":\"11111111-1111-1111-1111-111111111111\",\"net\":\"tcp\",\"aid\":\"0\",\"tls\":\"\"}"));
        Assert(LegacyConfig.Parse("vmess://"+vmess)["type"].Equals("vmess"),"VMess parse");
        bool denied=false;try{LegacyConfig.Parse("trojan://fake@127.0.0.1:443?allowInsecure=1");}catch(FormatException){denied=true;}Assert(denied,"Unsafe TLS rejected");
        denied=false;try{LegacyConfig.Parse("{\"type\":\"direct\",\"server\":\"127.0.0.1\",\"server_port\":1}");}catch(FormatException){denied=true;}Assert(denied,"Direct fallback rejected");
        int port=FreePort();
        foreach(string testLink in new[]{
          "vless://11111111-1111-1111-1111-111111111111@127.0.0.1:443?security=tls&type=ws&path=%2Fa&sni=example.com",
          "trojan://fake@127.0.0.1:443?sni=example.com",
          "ss://"+Convert.ToBase64String(Encoding.UTF8.GetBytes("aes-128-gcm:secret"))+"@example.com:443",
          "vmess://"+vmess
        }) core.Check(LegacyConfig.Parse(testLink),port);
        var mock=new TcpListener(IPAddress.Loopback,0);mock.Start();int mockPort=((IPEndPoint)mock.LocalEndpoint).Port;
        Exception serverError=null;
        Thread server=new Thread(delegate(){
          try{using(var c=mock.AcceptTcpClient()){
            c.ReceiveTimeout=10000;c.SendTimeout=10000;
            var stream=c.GetStream();string header=Header(stream);
            Assert(header.StartsWith("CONNECT 192.0.2.1:8080 "),"Unexpected mock upstream request");
            Write(stream,"HTTP/1.1 200 Connection Established\r\n\r\n");
            Assert(Encoding.ASCII.GetString(ReadExact(stream,4))=="PING","Mock tunnel payload mismatch");
            Write(stream,"PONG");
          }}catch(Exception ex){serverError=ex;}
        });server.IsBackground=true;server.Start();
        try{
          var outbound=LegacyConfig.Parse("http://127.0.0.1:"+mockPort);
          core.Start(outbound,port);
          using(var c=new TcpClient("127.0.0.1",port)){
            c.ReceiveTimeout=10000;c.SendTimeout=10000;var s=c.GetStream();
            s.Write(new byte[]{5,1,0},0,3);var greet=ReadExact(s,2);Assert(greet[0]==5&&greet[1]==0,"SOCKS greeting");
            byte[] request={5,1,0,1,192,0,2,1,31,144};s.Write(request,0,request.Length);
            var reply=ReadExact(s,4);Assert(reply[1]==0,"SOCKS connect");
            int tail=reply[3]==1?4:reply[3]==4?16:s.ReadByte();ReadExact(s,tail+2);
            Write(s,"PING");Assert(Encoding.ASCII.GetString(ReadExact(s,4))=="PONG","End-to-end data via actual sing-box");
          }
          Assert(server.Join(10000),"Mock upstream timed out");if(serverError!=null)throw serverError;
          core.Stop();Assert(!core.IsRunning,"Core stopped");
        } finally {core.Stop();mock.Stop();}
      }
      File.WriteAllText(report,"PASS "+(Environment.Is64BitProcess?"x64":"x86")+" URI parsing, rejection, real core check + SOCKS5 loopback tunnel through mock HTTP upstream, stop. No Windows proxy or external endpoint touched.");
      return 0;
    } catch(Exception ex){File.WriteAllText(report,"FAIL "+ex.ToString());return 1;}
    finally {if(Directory.Exists(temp) && Directory.GetFileSystemEntries(temp).Length==0)Directory.Delete(temp);}
  }
 }
}
