namespace v2rayN.Desktop.Base;

public class WindowBase<TViewModel> : ReactiveWindow<TViewModel> where TViewModel : class
{
    public WindowBase()
    {
        Loaded += OnLoaded;
        Loaded += (s, e) =>
        {
            if (Owner != null && !ShowInTaskbar)
            {
                CanMinimize = false;
            }
        };

        // Respect the selected script, including Arabic, Pashto and Bakhtiari Luri.
        try
        {
            var language = AppManager.Instance.Config?.UiItem?.CurrentLanguage;
            FlowDirection = language is not null && (new System.Globalization.CultureInfo(language).TextInfo.IsRightToLeft
                || language.Split('-')[0] is "fa" or "ar" or "ps" or "bqi" or "ckb")
                ? FlowDirection.RightToLeft
                : FlowDirection.LeftToRight;
        }
        catch
        {
            FlowDirection = FlowDirection.LeftToRight;
        }
    }

    private void ReactiveWindowBase_Closed(object? sender, EventArgs e)
    {
        throw new NotImplementedException();
    }

    protected virtual void OnLoaded(object? sender, RoutedEventArgs e)
    {
        try
        {
            var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            var scaling = screen?.Scaling > 0 ? screen.Scaling : 1.0;
            var workingArea = screen?.WorkingArea ?? new PixelRect(0, 0, 1280, 720);
            var maxLogicalWidth = Math.Max(MinWidth, (workingArea.Width / scaling) - 16);
            var maxLogicalHeight = Math.Max(MinHeight, (workingArea.Height / scaling) - 16);

            var sizeItem = ConfigHandler.GetWindowSizeItem(AppManager.Instance.Config, GetType().Name);
            var targetWidth = sizeItem is not null && sizeItem.Width > 0 ? sizeItem.Width : Width;
            var targetHeight = sizeItem is not null && sizeItem.Height > 0 ? sizeItem.Height : Height;

            var width = double.IsNaN(targetWidth) || targetWidth <= 0
                ? maxLogicalWidth
                : Math.Clamp(targetWidth, MinWidth, maxLogicalWidth);
            var height = double.IsNaN(targetHeight) || targetHeight <= 0
                ? maxLogicalHeight
                : Math.Clamp(targetHeight, MinHeight, maxLogicalHeight);

            Width = width;
            Height = height;

            var frameDiff = (FrameSize ?? ClientSize) - ClientSize;
            var totalWidth = (width + Math.Max(0, frameDiff.Width)) * scaling;
            var totalHeight = (height + Math.Max(0, frameDiff.Height)) * scaling;

            var x = (int)Math.Round(workingArea.X + Math.Max(0, (workingArea.Width - totalWidth) / 2));
            var y = (int)Math.Round(workingArea.Y + Math.Max(0, (workingArea.Height - totalHeight) / 2));
            Position = new PixelPoint(
                Math.Clamp(x, workingArea.X, workingArea.X + Math.Max(0, workingArea.Width - (int)totalWidth)),
                Math.Clamp(y, workingArea.Y, workingArea.Y + Math.Max(0, workingArea.Height - (int)totalHeight)));
        }
        catch { }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        try
        {
            ConfigHandler.SaveWindowSizeItem(AppManager.Instance.Config, GetType().Name, Width, Height);
        }
        catch { }
    }
}
