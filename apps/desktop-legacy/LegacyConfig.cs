using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace DicodePing.Legacy {
    internal static class LegacyConfig {
        internal static JavaScriptSerializer Json { get { return new JavaScriptSerializer { MaxJsonLength = 1024 * 1024, RecursionLimit = 32 }; } }
        internal static Dictionary<string, object> Obj(params object[] entries) {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            for (int i = 0; i < entries.Length; i += 2) result.Add((string)entries[i], entries[i+1]);
            return result;
        }
        static readonly HashSet<string> Protocols = new HashSet<string>(new[] {"vless","vmess","trojan","shadowsocks","http","socks","hysteria2","tuic","anytls"});
        static string Dec(string v) { return Uri.UnescapeDataString(v ?? ""); }
        static string Get(Dictionary<string,string> q, string k, string fallback = "") { string v; return q.TryGetValue(k,out v) ? v : fallback; }
        static Dictionary<string,string> Query(string uri) {
            var result = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in uri.TrimStart('?').Split('&')) {
                if (part.Length == 0) continue;
                var pair = part.Split(new[] {'='},2);
                string key=Dec(pair[0]);
                if (result.ContainsKey(key)) throw new FormatException("Duplicate share-link option: " + key);
                result.Add(key, pair.Length == 2 ? Dec(pair[1]) : "");
            }
            return result;
        }
        static void ValidateKeys(Dictionary<string,string> q, params string[] accepted) {
            var allowed = new HashSet<string>(accepted,StringComparer.OrdinalIgnoreCase);
            foreach (string key in q.Keys) if (!allowed.Contains(key)) throw new FormatException("Unsupported share-link option: "+key+". Import an explicit sing-box outbound JSON instead.");
        }
        internal static string Base64(string text) {
            string s = text.Replace('-','+').Replace('_','/');
            s += new string('=', (4-s.Length%4)%4); return Encoding.UTF8.GetString(Convert.FromBase64String(s));
        }
        static string S(Dictionary<string,object> d,string key,string def="") {
            object v; return d.TryGetValue(key,out v) && v != null ? Convert.ToString(v,CultureInfo.InvariantCulture) : def;
        }
        static int Port(object value) {
            int p; if (!Int32.TryParse(Convert.ToString(value,CultureInfo.InvariantCulture),out p) || p<1 || p>65535) throw new FormatException("A valid server port is required.");
            return p;
        }
        static string Host(string s) {
            s=s.Trim().Trim('[',']');
            if (s.Length == 0 || Uri.CheckHostName(s)==UriHostNameType.Unknown) throw new FormatException("A valid server hostname or IP address is required.");
            return s;
        }
        static Dictionary<string,object> Basic(string type,string host,int port) {
            return Obj("type",type,"tag","upstream","server",Host(host),"server_port",Port(port));
        }
        static void NoUnsafeFields(object value) {
            var d=value as Dictionary<string,object>;
            if(d!=null) foreach(var kv in d) {
                if(kv.Key.EndsWith("_path",StringComparison.OrdinalIgnoreCase) || kv.Key=="detour" || kv.Key=="download_detour" || kv.Key=="bind_interface" || kv.Key=="domain_resolver")
                    throw new FormatException("This legacy import does not accept file paths, external resolver references or chained outbounds.");
                if(kv.Key=="insecure" && !String.Equals(Convert.ToString(kv.Value,CultureInfo.InvariantCulture),"False",StringComparison.OrdinalIgnoreCase))
                    throw new FormatException("TLS certificate verification cannot be disabled.");
                NoUnsafeFields(kv.Value);
            } else {
                var a=value as System.Collections.IEnumerable;
                if(a!=null && !(value is string)) foreach(var item in a) NoUnsafeFields(item);
            }
        }
        internal static Dictionary<string,object> Parse(string input) {
            input=(input??"").Trim();
            if(input.Length==0 || input.Length>65536) throw new FormatException("Paste one share link or sing-box outbound JSON (maximum 64 KB).");
            if(input.StartsWith("{",StringComparison.Ordinal)) {
                var d=Json.DeserializeObject(input) as Dictionary<string,object>;
                if(d==null || !Protocols.Contains(S(d,"type"))) throw new FormatException("Expected a supported single proxy outbound, not an entire config.");
                NoUnsafeFields(d);
                d["server"]=Host(S(d,"server")); d["server_port"]=Port(S(d,"server_port")); d["tag"]="upstream";
                return d;
            }
            if(input.StartsWith("vmess://",StringComparison.OrdinalIgnoreCase)) return Vmess(input.Substring(8));
            // SIP002 Shadowsocks can use an encoded userinfo or a legacy all-in-one base64 payload.
            if(input.StartsWith("ss://",StringComparison.OrdinalIgnoreCase)) {
                var original=input.Substring(5).Split('#')[0];
                if(!original.Contains("@")) {
                    if(original.Contains("?")) throw new FormatException("Shadowsocks plugins/options require outbound JSON.");
                    input="ss://"+Base64(original);
                }
            }
            Uri uri;
            if(!Uri.TryCreate(input,UriKind.Absolute,out uri)) throw new FormatException("Invalid share link.");
            string scheme=uri.Scheme.ToLowerInvariant();
            if(scheme!="ss" && scheme!="vless" && scheme!="trojan" && scheme!="http" && scheme!="https" && scheme!="socks5" && scheme!="socks")
                throw new FormatException("Unsupported link. Supported: VLESS, VMess, Trojan, Shadowsocks, HTTP(S), SOCKS; other supported protocols may use outbound JSON.");
            var q=Query(uri.Query);
            var dct=Basic(scheme=="ss"?"shadowsocks":scheme=="https"?"http":scheme=="socks5"?"socks":scheme,uri.IdnHost,uri.Port);
            string user=Dec(uri.UserInfo);
            if(scheme=="http"||scheme=="https"||scheme=="socks"||scheme=="socks5") {
                ValidateKeys(q);
                if(!String.IsNullOrEmpty(user)) {
                    var auth=user.Split(new[]{':'},2); if(auth.Length!=2) throw new FormatException("Provide both username and password.");
                    dct["username"]=auth[0]; dct["password"]=auth[1];
                }
                if(scheme=="https") dct["tls"]=Obj("enabled",true,"server_name",Host(uri.IdnHost));
                if(scheme=="socks"||scheme=="socks5") dct["version"]="5";
                return dct;
            }
            if(scheme=="ss") {
                ValidateKeys(q);
                if(!user.Contains(":")) user=Base64(user);
                var cred=user.Split(new[]{':'},2);
                if(cred.Length!=2 || cred[0].Length==0 || cred[1].Length==0) throw new FormatException("Invalid Shadowsocks credentials.");
                dct["method"]=cred[0]; dct["password"]=cred[1]; return dct;
            }

            ValidateKeys(q,"type","security","encryption","sni","fp","pbk","sid","flow","path","host","serviceName","alpn","allowInsecure");
            if(Get(q,"allowInsecure","0")!="0" && !String.Equals(Get(q,"allowInsecure"),"false",StringComparison.OrdinalIgnoreCase)) throw new FormatException("TLS certificate verification cannot be disabled.");
            if(scheme=="vless") {
                Guid uuid; if(!Guid.TryParse(user,out uuid)) throw new FormatException("Invalid VLESS UUID.");
                if(Get(q,"encryption","none")!="none") throw new FormatException("Unsupported VLESS encryption option.");
                dct["uuid"]=uuid.ToString();
                if(Get(q,"flow")!="") dct["flow"]=Get(q,"flow");
            } else {
                if(user.Length==0) throw new FormatException("Trojan password is required.");
                dct["password"]=user;
            }
            var sec=Get(q,"security",scheme=="trojan"?"tls":"none");
            Tls(dct,sec,Get(q,"sni",uri.IdnHost),Get(q,"fp"),Get(q,"pbk"),Get(q,"sid"),Get(q,"alpn"));
            Transport(dct,Get(q,"type","tcp"),Get(q,"path"),Get(q,"host"),Get(q,"serviceName"));
            return dct;
        }
        static Dictionary<string,object> Vmess(string body) {
            var obj=Json.DeserializeObject(Base64(body.Split('#')[0])) as Dictionary<string,object>;
            if(obj==null) throw new FormatException("Invalid VMess JSON.");
            var d=Basic("vmess",S(obj,"add"),Port(S(obj,"port")));
            Guid id; if(!Guid.TryParse(S(obj,"id"),out id)) throw new FormatException("Invalid VMess UUID.");
            d["uuid"]=id.ToString(); d["security"]=S(obj,"scy","auto");
            int aid; if(!Int32.TryParse(S(obj,"aid","0"),out aid) || aid<0) throw new FormatException("Invalid VMess alter id."); d["alter_id"]=aid;
            if(S(obj,"type","none")!="none" && S(obj,"net","tcp")=="tcp") throw new FormatException("Unsupported VMess TCP header.");
            string tls=S(obj,"tls",""); if(tls=="") tls="none";
            Tls(d,tls,S(obj,"sni",S(obj,"add")),S(obj,"fp"),"","",S(obj,"alpn"));
            Transport(d,S(obj,"net","tcp"),S(obj,"path"),S(obj,"host"),S(obj,"path"));
            return d;
        }
        static void Tls(Dictionary<string,object> d,string sec,string sni,string fp,string pbk,string sid,string alpn) {
            if(sec=="none" || sec=="") { if(fp!="" || pbk!="" || sid!="" || alpn!="") throw new FormatException("TLS options supplied without TLS."); return; }
            if(sec!="tls" && sec!="reality") throw new FormatException("Unsupported transport security.");
            var tls=Obj("enabled",true,"server_name",Host(sni));
            if(fp!="" && fp!="none") tls["utls"]=Obj("enabled",true,"fingerprint",fp);
            if(alpn!="") tls["alpn"]=alpn.Split(',');
            if(sec=="reality") {
                if(pbk=="") throw new FormatException("Reality public key is required.");
                tls["reality"]=Obj("enabled",true,"public_key",pbk,"short_id",sid);
                if(!tls.ContainsKey("utls")) tls["utls"]=Obj("enabled",true,"fingerprint","chrome");
            } else if(pbk!="" || sid!="") throw new FormatException("Reality options supplied without Reality.");
            d["tls"]=tls;
        }
        static void Transport(Dictionary<string,object> d,string type,string path,string host,string service) {
            if(type=="tcp" || type=="") {
                if(path!="" || host!="" || service!="") throw new FormatException("TCP transport headers/options require outbound JSON.");
                return;
            }
            if(type=="ws") {
                var t=Obj("type","ws","path",path==""?"/":path);
                if(host!="") t["headers"]=Obj("Host",host);
                d["transport"]=t; return;
            }
            if(type=="grpc") {d["transport"]=Obj("type","grpc","service_name",service); return;}
            if(type=="http" || type=="h2") {
                var t=Obj("type","http","path",path==""?"/":path);
                if(host!="")t["host"]=host.Split(',');
                d["transport"]=t; return;
            }
            throw new FormatException("Unsupported transport: "+type+". Use a supported sing-box outbound JSON.");
        }
        internal static string Config(Dictionary<string,object> outbound,int port) {
            return Json.Serialize(Obj("log",Obj("level","warn"),
                "inbounds",new[]{Obj("type","mixed","tag","local","listen","127.0.0.1","listen_port",Port(port))},
                "outbounds",new[]{outbound},
                "dns",Obj("servers",new[]{Obj("type","local","tag","local-dns")},"final","local-dns"), "route",Obj("final","upstream","default_domain_resolver","local-dns")));
        }
    }
}
