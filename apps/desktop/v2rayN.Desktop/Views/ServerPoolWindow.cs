using ServiceLib.Services;
using Avalonia.Automation;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using System.Collections.ObjectModel;

namespace v2rayN.Desktop.Views;

public sealed class ServerPoolWindow : Window
{
    private CancellationTokenSource? _stop;
    private CancellationTokenSource? _abort;
    private bool _testing;

    private static string StageDisplay(string stage) => stage switch
    {
        "Active route" => ResUI.DicodePoolStageActiveRoute,
        "Pool" => ResUI.DicodePoolStagePool,
        "Default subscription" => ResUI.DicodePoolStageDefaultSub,
        "Connection" => ResUI.DicodePoolStageConnection,
        "Channels" => ResUI.DicodePoolStageChannels,
        "Collecting" => ResUI.DicodePoolStageCollecting,
        "Test" => ResUI.DicodePoolStageTest,
        "Save" => ResUI.DicodePoolStageSave,
        "Stopped" => ResUI.DicodePoolStageStopped,
        "Done" => ResUI.DicodePoolStageDone,
        _ => stage,
    };

    public ServerPoolWindow(MainWindowViewModel main)
    {
        Title = ResUI.DicodeServerPool;
        FlowDirection = string.Equals(AppManager.Instance.Config?.UiItem?.CurrentLanguage, "fa", StringComparison.OrdinalIgnoreCase)
            ? FlowDirection.RightToLeft
            : FlowDirection.LeftToRight;
        Width = 850; Height = 680; MinWidth = 340; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var isPersian = FlowDirection == FlowDirection.RightToLeft;
        string Local(string fa, string en) => isPersian ? fa : en;
        TextBlock Text(string text, double size = 14) => new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
        TextBlock Heading(string text, double size = 16) => new() {
            Text = text, FontSize = size, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap
        };
        Border Card(string name, Control content, Thickness padding) => new() {
            Name = name, Child = content, Padding = padding, Classes = { "DicodeCard" }, ClipToBounds = true
        };
        Button Action(string name, string label) {
            var button = new Button { Name = name, MinHeight = 40, Content = Text(label) };
            AutomationProperties.SetName(button, label);
            return button;
        }
        Control NumberField(string label, NumericUpDown control) {
            AutomationProperties.SetName(control, label);
            return new StackPanel { Spacing = 5, Children = { Text(label, 13), control } };
        }
        WrapPanel Actions(params Control[] controls) {
            var panel = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
            foreach (var control in controls) panel.Children.Add(control);
            return panel;
        }
        ListBox ReportList(string name, bool mono = false) {
            var list = new ListBox {
                Name = name, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                ItemTemplate = new FuncDataTemplate<string>((value, _) => {
                    var item = new TextBlock { Text = value, FontSize = 13, TextWrapping = TextWrapping.Wrap };
                    if (mono) item.FontFamily = FontFamily.Parse("monospace");
                    return item;
                })
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            return list;
        }
        Grid ReportBody(Control list, TextBlock empty) {
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.VerticalAlignment = VerticalAlignment.Center;
            empty.TextAlignment = TextAlignment.Center;
            empty.Margin = new Thickness(20);
            empty.IsHitTestVisible = false;
            return new Grid { Children = { list, empty } };
        }
        var status = Text(ResUI.DicodePoolReady);
        var stage = Heading("", 15); stage.IsVisible = false;
        var counts = Text(ResUI.DicodePoolRequirement, 13);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var bar = new ProgressBar { Name = "PoolDeterminateProgress", Minimum = 0, Maximum = 100, Height = 6, IsVisible = false };
        var busyCue = new StaticBusyCue { Name = "PoolBusyCue", IsVisible = false };
        var runCounts = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8, Children = { busyCue, counts } };
        Grid.SetColumn(counts, 1);
        AutomationProperties.SetName(bar, Local("پیشرفت جمع‌آوری", "Collection progress"));
        var rows = ReportList("PoolSavedServers");
        var history = new ObservableCollection<string>();
        var logs = ReportList("PoolLiveLog", mono: true); logs.ItemsSource = history;
        var emptyLog = Text(Local("بعد از شروع جمع‌آوری، وضعیت هر مرحله اینجا دیده می‌شود.", "Start collection to see updates here."));
        var emptyRows = Text(Local("هنوز سروری در استخر ذخیره نشده است.", "No servers are saved to the pool yet."));
        var follow = new CheckBox { Content = Text(ResUI.DicodePoolFollowLog, 13), IsChecked = true };
        AutomationProperties.SetName(follow, ResUI.DicodePoolFollowLog);
        var start = Action("PoolStart", ResUI.DicodePoolStart);
        start.Classes.Add("accent");
        var cancel = Action("PoolStop", ResUI.DicodePoolStop); cancel.IsEnabled = false;
        var copy = Action("PoolCopyLog", ResUI.DicodePoolCopyLog); copy.Content = Text(Local("کپی", "Copy"), 13); copy.IsEnabled = false;
        var clear = Action("PoolClearLog", ResUI.DicodePoolClearLog); clear.Content = Text(Local("پاک کردن", "Clear"), 13); clear.IsEnabled = false;
        var target = new NumericUpDown { Name = "PoolTarget", Minimum = ServerPoolOptions.MinTargetCount,
            Maximum = ServerPoolOptions.MaxTargetCount, Increment = 1, Value = 20, HorizontalAlignment = HorizontalAlignment.Stretch };
        var rounds = new NumericUpDown { Name = "PoolRounds", Minimum = ServerPoolOptions.MinTestRounds,
            Maximum = ServerPoolOptions.MaxTestRounds, Increment = 1, Value = 3, HorizontalAlignment = HorizontalAlignment.Stretch };
        var fields = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 10 };
        var targetField = NumberField(ResUI.DicodePoolTarget, target);
        var roundsField = NumberField(ResUI.DicodePoolRounds, rounds);
        fields.Children.Add(targetField); Grid.SetColumn(roundsField, 1); fields.Children.Add(roundsField);
        var sourceCard = Card("PoolSources", new StackPanel { Spacing = 9, Children = {
            Heading(Local("منابع و تنظیمات", "Sources and settings")),
            Text(ResUI.DicodePoolPipeline, 13), fields
        } }, new Thickness(14));
        var runCard = Card("PoolRun", new StackPanel { Spacing = 8, Children = {
            Heading(Local("جمع‌آوری و آزمون", "Collect and test")),
            stage, status, runCounts, bar
        } }, new Thickness(14));
        var cards = new WrapPanel { ItemSpacing = 10, LineSpacing = 10, Children = { sourceCard, runCard } };
        var controlScroll = new ScrollViewer {
            Name = "PoolSettingsScroll", Content = cards, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 280
        };
        var liveTab = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 6 };
        liveTab.Children.Add(Actions(follow, copy, clear));
        var liveReport = ReportBody(logs, emptyLog); Grid.SetRow(liveReport, 1); liveTab.Children.Add(liveReport);
        var tabs = new TabControl {
            Name = "PoolReportTabs", HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch, ItemsSource = new[] {
                new TabItem { Header = Text(ResUI.DicodePoolLiveLog, 13), Content = liveTab },
                new TabItem { Header = Text(ResUI.DicodePoolSavedServers, 13), Content = ReportBody(rows, emptyRows) }
            }
        };
        var report = Card("PoolReport", tabs, new Thickness(12, 4, 12, 10));
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), Margin = new Thickness(16), RowSpacing = 10 };
        var headerTitle = Heading(Title, 24);
        headerTitle.VerticalAlignment = VerticalAlignment.Center;
        var runButtons = Actions(start, cancel);
        layout.Children.Add(Actions(headerTitle, runButtons));
        Grid.SetRow(controlScroll, 1); layout.Children.Add(controlScroll);
        Grid.SetRow(report, 2); layout.Children.Add(report);
        void Adapt(Size size) {
            var narrow = size.Width < 680;
            // Keep the report visible in a short window; the settings scroll separately.
            controlScroll.MaxHeight = Math.Clamp(size.Height * .44, 142, 290);
            // Reserve room for the scrollbar at narrow/short dimensions.
            var cardWidth = Math.Max(0, size.Width - (narrow ? 18 : 28));
            sourceCard.Width = runCard.Width = narrow ? cardWidth : (cardWidth - 10) / 2;
            if (narrow) {
                fields.RowDefinitions = new RowDefinitions("Auto,Auto"); fields.RowSpacing = 8;
                fields.ColumnDefinitions = new ColumnDefinitions("*"); Grid.SetColumn(roundsField, 0); Grid.SetRow(roundsField, 1);
            } else {
                fields.RowDefinitions = new RowDefinitions("Auto"); fields.RowSpacing = 0;
                fields.ColumnDefinitions = new ColumnDefinitions("*,*"); Grid.SetColumn(roundsField, 1); Grid.SetRow(roundsField, 0);
            }
        }
        Adapt(new Size(Width - 32, Height - 32));
        layout.SizeChanged += (_, e) => Adapt(e.NewSize);
        Content = layout;
        history.CollectionChanged += (_, _) => {
            emptyLog.IsVisible = history.Count == 0;
            copy.IsEnabled = clear.IsEnabled = history.Count > 0;
        };
        string? previousStage = null;
        void Log(string text)
        {
            history.Add($"{DateTime.Now:HH:mm:ss}  {text}");
            while (history.Count > 300) history.RemoveAt(0);
            if (follow.IsChecked == true && tabs.SelectedIndex == 0) logs.ScrollIntoView(history.Last());
        }
        void Update(PoolProgress update)
        {
            _testing = update.Stage.Equals("Test", StringComparison.OrdinalIgnoreCase);
            var changed = previousStage != update.Stage;
            previousStage = update.Stage;
            stage.Text = StageDisplay(update.Stage); stage.IsVisible = true; status.Text = update.Message;
            busyCue.IsVisible = update.Total <= 0 && _stop is { IsCancellationRequested: false };
            bar.IsVisible = update.Total > 0;
            runCounts.IsVisible = bar.IsVisible || busyCue.IsVisible;
            if (changed || update.Total <= 0) counts.Text = ResUI.DicodePoolRunning;
            if (update.Total > 0) {
                bar.Value = 100d * update.Completed / update.Total;
                counts.Text = update.Stage.Equals("Collecting", StringComparison.OrdinalIgnoreCase)
                    ? string.Format(ResUI.DicodePoolCountsCollecting, update.Completed, update.Total, update.Passed, update.Failed)
                    : string.Format(ResUI.DicodePoolCountsTest, update.Completed, update.Total, update.Passed + (update.Target > 0 ? $"/{update.Target}" : ""), update.Failed);
            }
            Log($"[{StageDisplay(update.Stage)}] {update.Message}" + (update.Total > 0 ? $" · {update.Completed}/{update.Total}" : ""));
        }
        async Task Refresh()
        {
            var delays = (await ProfileExManager.Instance.GetProfileExs()).ToDictionary(x => x.IndexId, x => x.Delay);
            rows.ItemsSource = (await AppManager.Instance.ProfileItems(ServerPoolService.PoolId) ?? [])
                .Select(p => $"{p.Remarks} · {delays.GetValueOrDefault(p.IndexId)} ms").ToList();
            emptyRows.IsVisible = rows.ItemCount == 0;
        }
        Opened += async (_, _) => {
            try { await main.ProfilesViewModel.RefreshSubscriptions(); await Refresh(); }
            catch (Exception ex) { Update(new(ResUI.DicodePoolError, ex.Message)); }
        };
        copy.Click += async (_, _) => { if (Clipboard != null) await Clipboard.SetTextAsync(string.Join(Environment.NewLine, history)); };
        clear.Click += (_, _) => history.Clear();
        cancel.Click += (_, _) => {
            _stop?.Cancel(); cancel.IsEnabled = false;
            status.Text = _testing
                ? ResUI.DicodePoolStopSaving
                : ResUI.DicodePoolStopping;
            busyCue.IsVisible = false;
            Log(status.Text);
        };
        Closing += (_, _) => { _abort?.Cancel(); _stop?.Cancel(); };
        start.Click += async (_, _) =>
        {
            start.IsEnabled = false; cancel.IsEnabled = true; target.IsEnabled = false; rounds.IsEnabled = false; tabs.SelectedIndex = 0;
            using var stop = new CancellationTokenSource(); using var abort = new CancellationTokenSource();
            _stop = stop; _abort = abort;
            previousStage = null; stage.IsVisible = false;
            status.Text = ResUI.DicodePoolRunning;
            busyCue.IsVisible = runCounts.IsVisible = true; bar.IsVisible = false;
            counts.Text = ResUI.DicodePoolRequirement;
            var options = new ServerPoolOptions(Convert.ToInt32(target.Value ?? 20), Convert.ToInt32(rounds.Value ?? 3)).Normalize();
            Log(string.Format(ResUI.DicodePoolNewRun, Utils.GetVersion(), options.TargetCount, options.TestRounds));
            try
            {
                var requestVersion = main.ProfilesViewModel.ConnectionRequestVersion;
                await new ServerPoolService().RunAsync((profile, token) => main.ConnectPoolProfileAsync(profile.IndexId, token, requestVersion),
                    new Progress<PoolProgress>(Update), options, stop.Token, abort.Token);
                await main.ProfilesViewModel.RefreshSubscriptions();
                await main.ProfilesViewModel.RefreshServers();
                await Refresh();
            }
            catch (OperationCanceledException) { Update(new(ResUI.DicodePoolStageStopped, ResUI.DicodePoolStoppedKeepPrev)); }
            catch (Exception ex) { Update(new(ResUI.DicodePoolError, ex.Message)); }
            finally {
                _stop = null; _abort = null; _testing = false; start.Content = Text(ResUI.DicodePoolRunAgain);
                AutomationProperties.SetName(start, ResUI.DicodePoolRunAgain);
                start.IsEnabled = true; target.IsEnabled = true; rounds.IsEnabled = true;
                cancel.IsEnabled = false; busyCue.IsVisible = false;
                runCounts.IsVisible = bar.IsVisible;
            }
        };
    }
}
