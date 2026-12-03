using Avalonia.Automation;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using ServiceLib.Services;
using v2rayN.Desktop.Base;

namespace v2rayN.Desktop.Views;

public sealed class XDriveEditorWindow : WindowBase<XDriveEditorViewModel>
{
    public XDriveEditorWindow()
    {
        string L(string fa, string en) => FoxUi.T(fa, en);
        Title = L("پروفایل خصوصی XDrive", "Private XDrive profile");
        Width = 560; Height = 680; MinWidth = 340; MinHeight = 370;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        TextBlock Text(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
        var body = new StackPanel { Spacing = 11, Margin = new Thickness(18) };
        var heading = Text("XDrive · Google Drive"); heading.FontSize = 23; body.Children.Add(heading);
        body.Children.Add(Text(L("تنظیمات خروجی رمزنگاری‌شدهٔ VLESS را از مدیر سرور بگیرید. اطلاعات فقط در فایل محلی خصوصی ذخیره می‌شوند، نه در لینک یا گزارش.",
            "Use the encrypted VLESS outbound settings from your server administrator. Credentials stay in a private local file, not in links or diagnostics.")));

        TextBox Field(string label, bool masked = false)
        {
            var input = new TextBox { MinHeight = 38 };
            if (masked) input.PasswordChar = '●';
            AutomationProperties.SetName(input, label);
            body.Children.Add(new StackPanel { Spacing = 4, Children = { Text(label), input } });
            return input;
        }

        var name = Field(L("نام پروفایل", "Profile name"));
        var address = Field(L("میزبان خروجی", "Outbound host"));
        var port = new NumericUpDown { Minimum = 1, Maximum = 65535, Value = 443, MinHeight = 38, FormatString = "0" };
        AutomationProperties.SetName(port, L("پورت خروجی", "Outbound port"));
        body.Children.Add(new StackPanel { Spacing = 4, Children = { Text(L("پورت خروجی", "Outbound port")), port } });
        var id = Field(L("شناسهٔ کاربر VLESS", "VLESS user UUID"), masked: true);
        var encryption = Field(L("مقدار رمزنگاری خروجی VLESS", "VLESS outbound encryption value"), masked: true);
        var folder = Field(L("شناسهٔ پوشهٔ Drive", "Drive folder ID"), masked: true);
        var client = Field(L("شناسهٔ کلاینت Google", "Google client ID"), masked: true);
        var secret = Field(L("کلید خصوصی کلاینت", "Google client secret"), masked: true);
        var refresh = Field(L("توکن نوسازی", "Google refresh token"), masked: true);
        var status = Text(""); status.IsVisible = false;
        var save = new Button { Content = L("اعتبارسنجی و ذخیره", "Validate and save"), MinHeight = 40, Classes = { "accent" } };
        var cancel = new Button { Content = L("انصراف", "Cancel"), MinHeight = 40 };
        var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { save, cancel } };
        var footer = new StackPanel { Margin = new Thickness(18, 8, 18, 14), Spacing = 6, Children = { status, actions } };
        var shell = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        shell.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = body });
        Grid.SetRow(footer, 1); shell.Children.Add(footer); Content = shell;

        CancellationTokenSource? active = null;
        void Status(string text) { status.Text = text; status.IsVisible = text.Length > 0; }
        cancel.Click += (_, _) => { active?.Cancel(); Close(false); };
        Closed += (_, _) => {
            active?.Cancel();
            foreach (var field in new[] { id, encryption, folder, client, secret, refresh }) field.Text = "";
        };
        Opened += (_, _) =>
        {
            try
            {
                var value = ViewModel?.Existing is { } existing ? XDriveProfileConfig.ReadManaged(existing) : new XDriveProfileConfig.Fields();
                name.Text = value.Name; address.Text = value.Address; port.Value = value.Port;
                id.Text = value.Id; encryption.Text = value.Encryption; folder.Text = value.Folder;
                client.Text = value.ClientId; secret.Text = value.ClientSecret; refresh.Text = value.RefreshToken;
                name.Focus();
            }
            catch
            {
                Status(L("این فایل را نمی‌توان در ویرایشگر مدیریت‌شده باز کرد.", "This file cannot be opened in the managed editor."));
                save.IsEnabled = false;
            }
        };
        save.Click += async (_, _) =>
        {
            if (active is not null) return;
            var value = new XDriveProfileConfig.Fields
            {
                Name = name.Text ?? "", Address = address.Text ?? "", Port = (int)(port.Value ?? 443),
                Id = id.Text ?? "", Encryption = encryption.Text ?? "", Folder = folder.Text ?? "",
                ClientId = client.Text ?? "", ClientSecret = secret.Text ?? "", RefreshToken = refresh.Text ?? "",
            };
            if (XDriveProfileConfig.Validate(value) is { } problem) { Status(problem); return; }
            using var request = new CancellationTokenSource();
            active = request; save.IsEnabled = false; body.IsEnabled = false;
            Status(L("در حال بررسی با هستهٔ Xray…", "Checking with the bundled Xray…"));
            try
            {
                await XDriveProfileConfig.SaveAsync(AppManager.Instance.Config, value, ViewModel?.Existing, request.Token);
                if (!request.IsCancellationRequested) Close(true);
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch
            {
                Status(L("ذخیره انجام نشد. نصب هستهٔ Xray و تنظیمات VLESS/XDrive را بررسی کنید.",
                    "Not saved. Check that the bundled Xray is installed and the VLESS/XDrive settings are valid."));
            }
            finally { active = null; save.IsEnabled = true; body.IsEnabled = true; }
        };
    }
}
