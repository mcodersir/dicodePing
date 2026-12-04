using Avalonia.Automation;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.VisualTree;
using v2rayN.Desktop.Common;
using Path = Avalonia.Controls.Shapes.Path;

namespace v2rayN.Desktop.Views;

public sealed class SubscriptionPickerWindow : Window
{
    public SubscriptionPickerWindow(Window owner, IReadOnlyList<SubItem> entries, SubItem? current)
    {
        Title = FoxUi.T("انتخاب اشتراک سرورها", "Choose a server subscription");
        FlowDirection = owner.FlowDirection;
        Width = Math.Clamp(owner.Bounds.Width - 24, 264, 500);
        Height = Math.Clamp(owner.Bounds.Height - 28, 282, 470);
        MinWidth = 264;
        MinHeight = 282;
        ShowInTaskbar = false;
        CanResize = false;
        CanMinimize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var search = new TextBox
        {
            Name = "DicodeSubscriptionSearch",
            PlaceholderText = FoxUi.T("جست‌وجو در نام اشتراک‌ها", "Search subscription names"),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(search, search.PlaceholderText);
        var list = new ListBox
        {
            Name = "DicodeSubscriptionChoices",
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            ItemTemplate = new FuncDataTemplate<SubItem>((item, _) =>
                new TextBlock
                {
                    Text = item?.Remarks,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center,
                    MinHeight = 36,
                }, true),
        };
        AutomationProperties.SetName(list, Title);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        var empty = new TextBlock
        {
            Name = "DicodeSubscriptionNoMatches",
            Text = FoxUi.T("اشتراکی با این نام پیدا نشد.", "No matching subscriptions."),
            TextWrapping = TextWrapping.Wrap, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        empty.Bind(TextBlock.ForegroundProperty, empty.GetResourceObservable("DicodeTextSecondary"));
        var cancel = new Button
        {
            Name = "DicodeSubscriptionCancel", Content = ResUI.TbCancel, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center, MinHeight = 40,
        };
        var confirm = new Button
        {
            Name = "DicodeSubscriptionConfirm",
            Content = FoxUi.T("انتخاب اشتراک", "Select subscription"),
            IsDefault = true, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center, MinHeight = 40,
        };
        confirm.Bind(Button.BackgroundProperty, confirm.GetResourceObservable("DicodeActionBackground"));
        confirm.Bind(Button.ForegroundProperty, confirm.GetResourceObservable("DicodeActionForeground"));
        void Apply()
        {
            if (list.SelectedItem is SubItem selected) Close(selected);
        }
        void Filter()
        {
            var query = SearchKey(search.Text);
            var results = entries.Where(item => SearchKey(item.Remarks).Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
            var preferred = (list.SelectedItem as SubItem) ?? current;
            list.ItemsSource = results;
            list.SelectedItem = results.FirstOrDefault(item => ReferenceEquals(item, preferred))
                ?? results.FirstOrDefault();
            empty.IsVisible = results.Length == 0;
            confirm.IsEnabled = list.SelectedItem is SubItem;
        }
        search.TextChanged += (_, _) => Filter();
        search.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Down || list.ItemCount == 0) return;
            list.ContainerFromIndex(Math.Max(0, list.SelectedIndex))?.Focus();
            e.Handled = true;
        };
        list.SelectionChanged += (_, _) => confirm.IsEnabled = list.SelectedItem is SubItem;
        list.DoubleTapped += (_, e) =>
        {
            if (e.Source is Visual source && (source is ListBoxItem || source.FindAncestorOfType<ListBoxItem>() is not null))
                Apply();
        };
        confirm.Click += (_, _) => Apply();
        cancel.Click += (_, _) => Close();
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8, Children = { cancel, confirm } };
        Grid.SetColumn(confirm, 1);
        var body = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 12,
            Children = { search, new Grid { Children = { list, empty } }, actions },
        };
        Grid.SetRow(body.Children[1], 1);
        Grid.SetRow(actions, 2);
        Content = new Border { Classes = { "DicodeCard" }, Margin = new Thickness(10), Padding = new Thickness(14), Child = body };
        Filter();
        Opened += (_, _) => search.Focus();
    }

    private static string SearchKey(string? text) => (text ?? "").Trim().Replace('ي', 'ی').Replace('ك', 'ک').Replace("\u200c", "", StringComparison.Ordinal);
}
