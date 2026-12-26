using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using System.Windows.Forms;

namespace DicodePing.Legacy {
 sealed class FoxForm:Form {
    readonly FoxSession fox;
    readonly CoreSession bridge;
    readonly ProxyLease lease;
    readonly TextBox email,password,code;
    readonly ComboBox country;
    readonly CheckBox system;
    readonly NumericUpDown port;
    readonly Button signIn,verify,refresh,connect,disconnect,forget,locations,accountPage,cancel;
    readonly Label stateLabel,status,quota;
    readonly System.Windows.Forms.Timer timer;
    Dictionary<string,object> state;
    bool busy;CancellationTokenSource current;Task cancelling;
    internal FoxForm(string root,string data,bool smokeMode) {
        fox=new FoxSession(root,data);bridge=new CoreSession(root,Path.Combine(data,"fox-bridge"));lease=new ProxyLease(data);
        Text="Fox / روباه · DicodePing Legacy";Size=new Size(650,495);MinimumSize=new Size(530,465);
        StartPosition=FormStartPosition.CenterParent;Font=new Font("Tahoma",9F);AutoScaleMode=AutoScaleMode.Dpi;BackColor=Color.FromArgb(245,247,250);
        var grid=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(16),ColumnCount=1,RowCount=8};
        for(int i=0;i<8;i++)grid.RowStyles.Add(new RowStyle(i==6?SizeType.Percent:SizeType.AutoSize,i==6?100:0));Controls.Add(grid);
        grid.Controls.Add(new Label{Text="Fox • Mozilla account / حساب موزیلا",Font=new Font("Tahoma",15F,FontStyle.Bold),AutoSize=true});
        var login=new TableLayoutPanel{ColumnCount=2,RowCount=3,Dock=DockStyle.Top,AutoSize=true};
        login.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));login.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        email=new TextBox{Dock=DockStyle.Fill,MaxLength=254};password=new TextBox{Dock=DockStyle.Fill,UseSystemPasswordChar=true,MaxLength=1024};code=new TextBox{Width=150,MaxLength=64};
        login.Controls.Add(new Label{Text="Email / ایمیل",AutoSize=true},0,0);login.Controls.Add(email,1,0);
        login.Controls.Add(new Label{Text="Password / رمز",AutoSize=true},0,1);login.Controls.Add(password,1,1);
        login.Controls.Add(new Label{Text="Verification code / کد",AutoSize=true},0,2);login.Controls.Add(code,1,2);
        grid.Controls.Add(login);
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true};
        signIn=new Button{Text="Sign in / ورود",AutoSize=true};verify=new Button{Text="Verify / تأیید",AutoSize=true};
        refresh=new Button{Text="Refresh account / اعتبار",AutoSize=true};forget=new Button{Text="Forget / خروج",AutoSize=true};
        accountPage=new Button{Text="Official Mozilla account page",AutoSize=true};
        buttons.Controls.AddRange(new Control[]{signIn,verify,refresh,forget,accountPage});grid.Controls.Add(buttons);
        stateLabel=new Label{AutoSize=true,MaximumSize=new Size(580,0),Text="Not signed in / وارد نشده"};grid.Controls.Add(stateLabel);
        var options=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill};
        options.Controls.Add(new Label{Text="Country / کشور",AutoSize=true,Margin=new Padding(0,7,0,0)});
        country=new ComboBox{Width=120,DropDownStyle=ComboBoxStyle.DropDown};country.Items.Add("REC");country.Text="REC";country.MaxLength=3;options.Controls.Add(country);
        locations=new Button{Text="Load locations",AutoSize=true};options.Controls.Add(locations);
        port=new NumericUpDown{Minimum=1024,Maximum=65535,Value=10808,Width=78};options.Controls.Add(new Label{Text="Local port",AutoSize=true,Margin=new Padding(0,7,0,0)});options.Controls.Add(port);
        system=new CheckBox{Text="Use Windows system proxy",Checked=false,AutoSize=true};options.Controls.Add(system);grid.Controls.Add(options);
        var actions=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill};
        connect=new Button{Text="Connect Fox / اتصال روباه",AutoSize=true};disconnect=new Button{Text="Disconnect / قطع",AutoSize=true};actions.Controls.Add(connect);actions.Controls.Add(disconnect);cancel=new Button{Text="Cancel / لغو",AutoSize=true};actions.Controls.Add(cancel);
        quota=new Label{Text="Allowance: unknown",AutoSize=true,Margin=new Padding(5,7,0,0)};actions.Controls.Add(quota);grid.Controls.Add(actions);
        status=new Label{Text="Account passwords are sent only to the local Fox helper over stdin. No WARP or internet fallback.",AutoSize=false,Dock=DockStyle.Fill,ForeColor=Color.FromArgb(24,56,89)};grid.Controls.Add(status);
        grid.Controls.Add(new Label{Text="Direct Fox with local HTTP/SOCKS5 bridge. Browser WebChannel and WARP are unavailable on this legacy candidate.",AutoSize=true,MaximumSize=new Size(580,0),ForeColor=Color.DimGray});
        signIn.Click+=async delegate{
            string user=email.Text.Trim(),secret=password.Text;password.Text="";
            if(!user.Contains("@")||secret.Length==0){status.Text="Enter Mozilla email and password.";return;}
            await Work(async delegate(CancellationToken token) {
                var response=await Task.Run(()=>fox.Request(LegacyConfig.Obj("operation","login","email",user,"password",secret),token));
                state=fox.Vault.Read();
                status.Text=FoxProtocol.True(response,"needs_verification")?"Enter the Mozilla verification code sent to your account.":"Mozilla login completed.";
            });
        };
        verify.Click+=async delegate{
            string otp=code.Text.Trim();code.Text="";
            if(otp.Length==0){status.Text="Enter the verification code.";return;}
            await Work(async delegate(CancellationToken token){
                await Task.Run(()=>fox.Request(LegacyConfig.Obj("operation","verify","state",state,"code",otp),token));
                state=fox.Vault.Read();status.Text="Mozilla verification completed.";
            });
        };
        refresh.Click+=async delegate{await Work(async delegate(CancellationToken token){
            var response=await Task.Run(()=>fox.Request(LegacyConfig.Obj("operation","status","state",state),token));
            state=fox.Vault.Read();RenderQuota(FoxProtocol.Child(response,"account"));status.Text="Account status updated.";
        });};
        locations.Click+=async delegate{await Work(async delegate(CancellationToken token){
            var response=await Task.Run(()=>fox.Request(LegacyConfig.Obj("operation","locations"),token));
            object raw;var list=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"REC"};
            if(response.TryGetValue("locations",out raw) && raw is System.Collections.IEnumerable)foreach(var entry in (System.Collections.IEnumerable)raw){
                var item=entry as Dictionary<string,object>;string value=FoxProtocol.Get(item,"country_code");
                if(value.Length==2&&AsciiLetters(value))list.Add(value.ToUpperInvariant());
            }
            country.Items.Clear();foreach(var value in list)country.Items.Add(value);
            country.Text="REC";status.Text="Mozilla locations loaded.";
        });};
        forget.Click+=delegate{
            if(MessageBox.Show(this,"Remove the locally stored Mozilla account?","Fox",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
            try{fox.Vault.Remove();state=null;email.Text="";code.Text="";password.Text="";RenderQuota(null);status.Text="Local account removed.";}catch{status.Text="Could not remove local account.";}Render();
        };
        accountPage.Click+=delegate{
            try{Process.Start(new ProcessStartInfo("https://accounts.firefox.com/"){UseShellExecute=true});}
            catch{status.Text="Open https://accounts.firefox.com/ in a supported browser.";}
        };
        connect.Click+=async delegate{
            string target=country.Text.Trim().ToUpperInvariant();int local=(int)port.Value;bool useSystem=system.Checked;
            if(target!="REC"&&(target.Length!=2||!AsciiLetters(target))){status.Text="Choose REC or a two-letter country code.";return;}
            await Work(async delegate(CancellationToken token){
                try{
                    int upstream=await Task.Run(()=>fox.Start(target,token));
                    token.ThrowIfCancellationRequested();await Task.Run(()=>bridge.Start(LegacyConfig.Parse("socks5://127.0.0.1:"+upstream),local));token.ThrowIfCancellationRequested();
                    if(!fox.IsRunning)throw new IOException("Fox helper stopped before the bridge started.");
                    if(useSystem)lease.Acquire(local);
                    state=fox.Vault.Read();RenderQuota(fox.Account);
                    status.Text="Fox route verified by helper; local proxy ready at 127.0.0.1:"+local+". "+(useSystem?"Windows proxy enabled for this account.":"Set this proxy in your browser/app.");
                }catch{Stop();throw;}
            });
        };
        disconnect.Click+=delegate{Stop();status.Text="Disconnected.";Render();};
        cancel.Click+=async delegate{if(current!=null){current.Cancel();cancel.Enabled=false;status.Text="Cancelling...";cancelling=Task.Run(()=>fox.Stop());await cancelling;}};
        timer=new System.Windows.Forms.Timer{Interval=1000};
        timer.Tick+=delegate{
            if(!busy&&(bridge.IsRunning||fox.IsRunning)){
                if(!bridge.IsRunning||!fox.IsRunning){Stop();status.Text="Fox connection stopped; bridge and owned system proxy closed.";Render();}
                else RenderQuota(fox.Account);
            }else if(!busy&&disconnect.Enabled){Stop();status.Text="Fox connection stopped.";Render();}
        };
        FormClosing+=delegate(object sender,FormClosingEventArgs e){if(busy){e.Cancel=true;status.Text="Wait for the current Fox request to complete.";return;}Stop();};
        FormClosed+=delegate{timer.Stop();fox.Dispose();bridge.Dispose();};
        if(!smokeMode)try{state=fox.Vault.Read();email.Text=FoxProtocol.Get(state,"email");}catch{status.Text="Could not open the local Fox vault. Forget it to sign in again.";}
        if(smokeMode)Shown+=delegate{BeginInvoke((Action)delegate{if(!IsHandleCreated||!email.IsHandleCreated)Environment.ExitCode=1;Close();});};
        timer.Start();Render();
    }
    static bool AsciiLetters(string text){foreach(char c in text)if(!(c>='a'&&c<='z'||c>='A'&&c<='Z'))return false;return true;}
    async Task Work(Func<CancellationToken,Task> action) {
        if(busy)return;busy=true;current=new CancellationTokenSource();status.Text="Fox request in progress...";Render();
        try{await action(current.Token);}
        catch(FoxProtocolException ex){status.Text=ex.Message;}
        catch(TimeoutException){status.Text="Fox request timed out.";}
        catch(Exception ex){status.Text=current!=null&&current.IsCancellationRequested?"Cancelled.":ex.Message;}
        if(cancelling!=null){try{await cancelling;}catch{}cancelling=null;}if(current!=null){current.Dispose();current=null;}busy=false;Render();
    }
    void RenderQuota(Dictionary<string,object> info) {
        if(FoxProtocol.True(info,"quota_unlimited")){quota.Text="Allowance: unlimited";return;}
        long remaining,max;
        if(Int64.TryParse(FoxProtocol.Get(info,"quota_remaining"),out remaining)&&Int64.TryParse(FoxProtocol.Get(info,"quota_max"),out max)&&remaining>=0&&max>=0)
            quota.Text=String.Format("Allowance: {0:0.##}/{1:0.##} GB",remaining/1e9,max/1e9);
        else quota.Text="Allowance: unknown";
    }
    void Stop(){try{lease.Release();}catch{status.Text="Could not restore the system proxy; use the main window Restore action.";}bridge.Stop();fox.Stop();}
    void Render(){
        bool running=bridge.IsRunning&&fox.IsRunning;bool idle=!busy&&!running;
        bool pending=state!=null&&FoxProtocol.Get(state,"session_token")!="";
        bool ready=state!=null&&!pending&&FoxProtocol.Get(state,"access_token")!="";
        stateLabel.Text=state==null?"Not signed in":FoxProtocol.Get(state,"email")+(pending?" · Verification pending":" · Local account saved");
        email.Enabled=idle;password.Enabled=idle;code.Enabled=idle&&pending;
        signIn.Enabled=idle;verify.Enabled=idle&&pending;refresh.Enabled=idle&&ready;
        connect.Enabled=idle&&ready&&!lease.Exists;disconnect.Enabled=!busy&&running;forget.Enabled=idle;
        country.Enabled=idle;locations.Enabled=idle;system.Enabled=idle;port.Enabled=idle;cancel.Enabled=busy&&current!=null&&!current.IsCancellationRequested;
    }
 }
}
