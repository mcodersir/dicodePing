using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Security.Cryptography;
using System.Text;
using System.Collections.Generic;
using System.Reflection;

[assembly: AssemblyTitle("DicodePing Legacy")]
[assembly: AssemblyProduct("DicodePing Legacy")]

namespace DicodePing.Legacy {
    static class Program {
        [STAThread]
        static void Main(string[] args) {
            string root=AppDomain.CurrentDomain.BaseDirectory;
            if(args.Length==1 && args[0]=="--self-test") { Environment.ExitCode=SelfTest.Run(root);return; }
            if(args.Length==1 && args[0]=="--fox-self-test") { Environment.ExitCode=FoxSelfTest.Run(root);return; }
            if(args.Length==1 && (args[0]=="--ui-smoke" || args[0]=="--fox-ui-smoke")) {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var temp=Path.Combine(Path.GetTempPath(),"DicodePingLegacyUI-"+Guid.NewGuid().ToString("N"));
                try {if(args[0]=="--fox-ui-smoke"){using(var f=new FoxForm(root,temp,true))Application.Run(f);}else{using(var f=new MainForm(root,temp,true))Application.Run(f);}}
                finally {if(Directory.Exists(temp) && Directory.GetFileSystemEntries(temp).Length==0)Directory.Delete(temp);}
                return;
            }
            bool first; using(var mutex=new Mutex(true,@"Local\DicodePing.Legacy",out first)) {
                if(!first){MessageBox.Show("DicodePing Legacy is already running.");return;}
                string data=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DicodePingLegacy");
                try {
                    Directory.CreateDirectory(data);
                    Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                    Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                    Application.ThreadException+=delegate(object sender,ThreadExceptionEventArgs e){ShowFatal(data,e.Exception);};
                    AppDomain.CurrentDomain.UnhandledException+=delegate(object sender,UnhandledExceptionEventArgs e){ShowFatal(data,e.ExceptionObject as Exception);};
                    using(var f=new MainForm(root,data,false))Application.Run(f);
                } catch(Exception ex) {
                    ShowFatal(data,ex);
                    Environment.ExitCode=1;
                }
            }
        }
        static void ShowFatal(string data,Exception ex) {
            string msg=ex==null?"Unknown error":ex.ToString();
            try{Directory.CreateDirectory(data);File.WriteAllText(Path.Combine(data,"startup-error.log"),DateTime.UtcNow.ToString("o")+"\r\n"+msg+"\r\n");}catch{}
            try{MessageBox.Show("DicodePing Legacy encountered an error and could not continue.\n\nEnsure .NET Framework 4.8 is installed and extract the entire ZIP folder before running.\n\nDetails saved to startup-error.log in:\n"+data+"\n\n"+(ex==null?"":ex.Message),"DicodePing Legacy",MessageBoxButtons.OK,MessageBoxIcon.Error);}catch{}
        }
        }
    }
    sealed class MainForm : Form {
        readonly TextBox profile,endpoint;
        readonly NumericUpDown port;
        readonly Button connect,disconnect,check,save,recover,copy,foxButton;
        readonly CheckBox system;
        readonly Label status;
        readonly CoreSession core;
        readonly ProxyLease lease;
        readonly string profileFile;
        readonly bool smoke,foxPackaged;
        readonly System.Windows.Forms.Timer timer;
        bool busy;
        public MainForm(string root,string data,bool smokeMode) {
            smoke=smokeMode;foxPackaged=File.Exists(Path.Combine(root,"fox","dicode-fox.exe"))&&File.Exists(Path.Combine(root,"fox","dicode-fox.sha256")); core=new CoreSession(root,data);lease=new ProxyLease(data);
            profileFile=Path.Combine(data,"profile.dpapi");
            Text="DicodePing Legacy | دیکد پینگ";Size=new Size(650,520);MinimumSize=new Size(520,440);
            StartPosition=FormStartPosition.CenterScreen;
            Font=new Font("Tahoma",9F);AutoScaleMode=AutoScaleMode.Dpi;BackColor=Color.FromArgb(245,247,250);
            var grid=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(16),ColumnCount=1,RowCount=8};
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));for(int i=3;i<8;i++)grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(grid);
            var title=new Label{Text="DicodePing Legacy",Font=new Font("Tahoma",16F,FontStyle.Bold),AutoSize=true,Margin=new Padding(0,0,0,8)};grid.Controls.Add(title);
            grid.Controls.Add(new Label{Text="Windows 7 SP1+ • .NET Framework 4.8 • sing-box\nلینک کانفیگ یا JSON خروجی sing-box را وارد کنید.",AutoSize=true,Margin=new Padding(0,0,0,6)});
            profile=new TextBox{Multiline=true,AcceptsReturn=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,MaxLength=65536,Font=new Font("Consolas",10F)};grid.Controls.Add(profile);
            var options=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,WrapContents=true};
            options.Controls.Add(new Label{Text="Local port / پورت:",AutoSize=true,Margin=new Padding(0,7,0,0)});
            port=new NumericUpDown{Minimum=1024,Maximum=65535,Value=10808,Width=80};options.Controls.Add(port);
            system=new CheckBox{Text="Use Windows system proxy / پراکسی سیستم",AutoSize=true,Checked=false};options.Controls.Add(system);grid.Controls.Add(options);
            var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,WrapContents=true};
            connect=new Button{Text="Connect / اتصال",AutoSize=true};disconnect=new Button{Text="Disconnect / قطع",AutoSize=true};
            check=new Button{Text="Check profile / بررسی",AutoSize=true};save=new Button{Text="Save locally / ذخیره",AutoSize=true};
            recover=new Button{Text="Restore proxy / بازیابی پراکسی",AutoSize=true};
            foxButton=new Button{Text=foxPackaged?"Fox / روباه":"Fox unavailable",AutoSize=true};actions.Controls.AddRange(new Control[]{connect,disconnect,check,save,recover,foxButton});grid.Controls.Add(actions);
            var proxy=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true};
            endpoint=new TextBox{ReadOnly=true,Width=150,Text="127.0.0.1:10808"};copy=new Button{Text="Copy / کپی",AutoSize=true};
            proxy.Controls.Add(new Label{Text="HTTP/SOCKS5:",AutoSize=true,Margin=new Padding(0,7,0,0)});proxy.Controls.Add(endpoint);proxy.Controls.Add(copy);grid.Controls.Add(proxy);
            status=new Label{AutoSize=true,MaximumSize=new Size(590,0),ForeColor=Color.FromArgb(24,56,89),Text="Ready / آماده",Margin=new Padding(0,6,0,6)};grid.Controls.Add(status);
            grid.Controls.Add(new Label{Text="Legacy: local proxy and Fox account route; no TUN, WARP, subscription sync or automatic update.\nنسخه ویژه ویندوز قدیمی؛ اتصال محلی بدون قابلیت‌های نسخه جدید.",AutoSize=true,ForeColor=Color.DimGray});
            if(!smoke && File.Exists(profileFile)) {
                try{profile.Text=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(profileFile),null,DataProtectionScope.CurrentUser));}
                catch{status.Text="Saved profile could not be decrypted. Paste a new profile.";}
            }
            foxButton.Click+=delegate{if(busy||core.IsRunning||lease.Exists)return;using(var f=new FoxForm(root,data,false))f.ShowDialog(this);ShowState();};
            connect.Click+=async delegate{await Work(true);};
            check.Click+=async delegate{await Work(false);};
            disconnect.Click+=delegate{Stop();};
            recover.Click+=delegate{Restore();};
            save.Click+=delegate{
                try{
                    LegacyConfig.Parse(profile.Text);
                    var encrypted=ProtectedData.Protect(Encoding.UTF8.GetBytes(profile.Text),null,DataProtectionScope.CurrentUser);
                    File.WriteAllBytes(profileFile,encrypted);status.Text="Profile saved encrypted for this Windows account.";
                }catch(Exception ex){status.Text=ex.Message;}
            };
            copy.Click+=delegate{try{Clipboard.SetText(endpoint.Text);}catch{status.Text="Clipboard unavailable.";}};
            port.ValueChanged+=delegate{endpoint.Text="127.0.0.1:"+port.Value;};
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(busy){e.Cancel=true;return;}Stop();};
            FormClosed+=delegate{timer.Stop();core.Dispose();};
            timer=new System.Windows.Forms.Timer{Interval=1000};
            timer.Tick+=delegate{if(!busy && !core.IsRunning && disconnect.Enabled){Stop();status.Text="Local proxy stopped; Windows proxy restored when owned.";}};timer.Start();
            if(!smoke && lease.Exists)Restore();
            if(smoke) Shown+=delegate{BeginInvoke((Action)delegate{if(!IsHandleCreated || !profile.IsHandleCreated){Environment.ExitCode=1;}Close();});};
            ShowState();
        }
        void ShowState() {
            bool running=core.IsRunning;
            connect.Enabled=!busy&&!running&&!lease.Exists;
            disconnect.Enabled=!busy&&running;
            check.Enabled=!busy&&!running;
            profile.Enabled=!busy&&!running;port.Enabled=!busy&&!running;system.Enabled=!busy&&!running;
            foxButton.Enabled=foxPackaged&&!busy&&!running&&!lease.Exists;save.Enabled=!busy&&!running;recover.Enabled=!busy&&!running&&lease.Exists;
        }
        async Task Work(bool launch) {
            if(busy)return;
            Dictionary<string,object> d;
            try{d=LegacyConfig.Parse(profile.Text);}catch(Exception ex){status.Text="Invalid profile: "+ex.Message;return;}
            int selected=(int)port.Value;bool useSystem=system.Checked;
            busy=true;status.Text=launch?"Starting local proxy...":"Checking profile...";ShowState();
            try{
                if(launch) {
                    await Task.Run(delegate{core.Start(d,selected);});
                    if(useSystem)lease.Acquire(selected);
                    status.Text="Local proxy ready at "+endpoint.Text+(useSystem?"; Windows proxy enabled for this account.":"; set this proxy in your browser/app.");
                } else {
                    await Task.Run(delegate{core.Check(d,selected);});
                    status.Text="Profile format accepted by sing-box. Remote connection was not tested.";
                }
            }catch(Exception ex){if(launch){try{lease.Release();}catch{}core.Stop();}status.Text="Error: "+ex.Message;}
            finally{busy=false;ShowState();}
        }
        void Restore(){try {status.Text=lease.Release()?"Previous Windows proxy restored.":"Proxy was changed elsewhere; existing settings left unchanged.";}catch{status.Text="Could not restore Windows proxy; press Restore proxy to retry."; }ShowState();}
        void Stop(){if(busy)return;bool ok=true;try{ok=lease.Release();}catch{ok=false;}core.Stop();status.Text=ok?"Disconnected / قطع":"Disconnected; verify Windows proxy settings.";ShowState();}
    }
}
