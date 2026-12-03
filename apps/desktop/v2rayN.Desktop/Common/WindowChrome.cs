using Avalonia.Automation;
using Path = Avalonia.Controls.Shapes.Path;
using v2rayN.Desktop.Views;
using Avalonia.Layout;

namespace v2rayN.Desktop.Common;

internal static class WindowChrome
{
    internal static void ApplyGlassBackdrop(Window window)
    {
        if (!OperatingSystem.IsWindows())
            return;

        var appearance = window.GetResourceObservable("DicodeGlassEnabled").Subscribe(enabled =>
        {
            window.TransparencyLevelHint = enabled is true
                ? [WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur, WindowTransparencyLevel.None]
                : [WindowTransparencyLevel.None];
        });
        var transparency = window.GetObservable(TopLevel.ActualTransparencyLevelProperty).Subscribe(level =>
        {
            window.Classes.Set("DicodeBackdropBlurred",
                level == WindowTransparencyLevel.AcrylicBlur || level == WindowTransparencyLevel.Blur);
        });
        window.Closed += (_, _) =>
        {
            appearance.Dispose();
            transparency.Dispose();
        };
    }

    internal static void Attach(Window window)
    {
        if (window.WindowDecorations != WindowDecorations.Full || window.Content is not Control content)
            return;

        window.Content = null;
        window.WindowDecorations = WindowDecorations.BorderOnly;

        var title = new TextBlock
        {
            Margin = new Thickness(12, 0), VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12,
        };
        title.Bind(TextBlock.TextProperty, window.GetObservable(Window.TitleProperty));
        var titleArea = new Border { Background = Brushes.Transparent, Child = title };
        titleArea.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(titleArea).Properties.IsLeftButtonPressed)
                return;
            if (e.ClickCount == 2 && window.CanResize)
            {
                ToggleMaximize(window);
            }
            else
            {
                window.BeginMoveDrag(e);
            }
            e.Handled = true;
        };

        var minimize = CaptionButton("M2,6 H10", FoxUi.T("کوچک‌کردن", "Minimize"),
            () => window.WindowState = WindowState.Minimized);
        var maximize = CaptionButton("M2,2 H10 V10 H2 Z", FoxUi.T("بزرگ‌کردن یا بازگرداندن", "Maximize or restore"),
            () => ToggleMaximize(window));
        ((Path)maximize.Content!).Bind(Path.DataProperty, window.GetObservable(Window.WindowStateProperty)
            .Select(state => Geometry.Parse(state == WindowState.Maximized
                ? "M4,2 H10 V8 M2,4 H8 V10 H2 Z" : "M2,2 H10 V10 H2 Z")));

        var close = CaptionButton("M2,2 L10,10 M10,2 L2,10", FoxUi.T("بستن", "Close"), window.Close);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { minimize, maximize, close } };
        Grid.SetColumn(buttons, 1);
        var caption = new Grid { FlowDirection = FlowDirection.LeftToRight, ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { titleArea, buttons } };
        var surface = new Border { Child = caption };
        surface.Classes.Add("DicodeCaption");
        DockPanel.SetDock(surface, Dock.Top);
        var layout = new DockPanel { Children = { surface, content } };
        var tint = new Border { Classes = { "DicodeWindowTint" } };
        var wrapper = new Grid { Children = { tint, layout } };

        minimize.IsVisible = window.CanMinimize && window.ShowInTaskbar;
        maximize.IsVisible = window.CanResize && window.ShowInTaskbar;
        window.Content = wrapper;
    }

    private static void ToggleMaximize(Window window) =>
        window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private static Button CaptionButton(string geometry, string name, Action clicked)
    {
        var shape = new Path { Width = 12, Height = 12, Stretch = Stretch.Uniform, StrokeThickness = 1.15,
            Data = Geometry.Parse(geometry) };
        var button = new Button
        {
            Content = shape, Width = 44, MinHeight = 32, Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Classes.Add("DicodeCaptionButton");
        shape.Bind(Path.StrokeProperty, button.GetObservable(Button.ForegroundProperty));
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => clicked();
        return button;
    }
}
