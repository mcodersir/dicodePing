using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ServiceLib.Common;

namespace v2rayN.Desktop.Views;

/// <summary>Schematic offline atlas used only as a coordinate picker.</summary>
internal sealed class GpsLabMap : Control
{
    internal event Action<GpsLabPoint>? Picked;
    private GpsLabPoint? _selected;

    internal GpsLabMap(string accessibleDescription)
    {
        AutomationProperties.SetName(this, accessibleDescription);
        FlowDirection = FlowDirection.LeftToRight;
        HorizontalAlignment = HorizontalAlignment.Center;
        ClipToBounds = true;
    }

    internal void Select(GpsLabPoint? point)
    {
        _selected = point;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var point = e.GetPosition(this);
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        if (GpsLabPoint.FromMap(point.X / Bounds.Width, point.Y / Bounds.Height) is { } selected)
        {
            Select(selected);
            Picked?.Invoke(selected);
            e.Handled = true;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsFinite(availableSize.Width) ? Math.Clamp(availableSize.Width, 0, 480) : 480;
        return new Size(width, width / 2);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var mapBounds = new Rect(Bounds.Size);
        var ocean = new SolidColorBrush(Color.FromRgb(28, 47, 69));
        var land = new SolidColorBrush(Color.FromRgb(73, 110, 125));
        var border = new Pen(new SolidColorBrush(Color.FromRgb(145, 183, 184)), 1);
        var grid = new Pen(new SolidColorBrush(Color.FromArgb(95, 155, 181, 200)), 1);
        context.FillRectangle(ocean, mapBounds);
        for (int i = 1; i < 12; i++)
        {
            double x = Bounds.Width * i / 12;
            context.DrawLine(grid, new Point(x, 0), new Point(x, Bounds.Height));
        }
        for (int i = 1; i < 6; i++)
        {
            double y = Bounds.Height * i / 6;
            context.DrawLine(grid, new Point(0, y), new Point(Bounds.Width, y));
        }
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            foreach (int[] outline in Outlines)
            {
                path.BeginFigure(Screen(outline[0], outline[1]), true);
                for (int i = 2; i < outline.Length; i += 2)
                    path.LineTo(Screen(outline[i], outline[i + 1]));
                path.EndFigure(true);
            }
        }
        context.DrawGeometry(land, border, geometry);
        if (_selected is { } selected)
        {
            var p = Screen(selected.Longitude, selected.Latitude);
            context.DrawEllipse(Brushes.White, null, p, 7, 7);
            context.DrawEllipse(Brushes.MidnightBlue, null, p, 5, 5);
        }
    }

    private Point Screen(double longitude, double latitude) =>
        new((longitude + 180) * Bounds.Width / 360, (90 - latitude) * Bounds.Height / 180);

    private static readonly int[][] Outlines =
    [
        [-169, 63, -145, 71, -126, 69, -107, 73, -83, 73, -61, 61, -55, 49, -68, 44, -77, 34, -81, 25, -90, 29, -98, 20, -85, 16, -79, 8, -88, 14, -108, 24, -125, 48, -139, 57, -162, 60],
        [-81, 12, -69, 12, -48, 3, -34, -7, -42, -23, -54, -34, -66, -55, -72, -48, -75, -24, -81, -3],
        [-72, 60, -49, 61, -20, 73, -23, 81, -53, 84, -67, 78],
        [-10, 36, -11, 56, 1, 54, 21, 70, 40, 68, 61, 74, 105, 74, 138, 70, 166, 62, 179, 66, 175, 52, 153, 48, 142, 44, 131, 31, 123, 22, 107, 11, 109, 1, 96, 14, 85, 23, 79, 9, 70, 25, 58, 26, 45, 12, 36, 29, 28, 40, 19, 39, 15, 45, 6, 42],
        [-17, 35, 5, 37, 25, 32, 34, 31, 44, 11, 52, 10, 43, -13, 32, -28, 19, -35, 11, -28, 10, -15, -3, 4, -14, 11],
        [112, -12, 130, -11, 145, -15, 154, -27, 148, -40, 134, -35, 115, -33],
        [96, 4, 113, 6, 122, 1, 139, -3, 150, -8, 137, -9, 112, -7, 102, -4],
        [47, -13, 50, -14, 49, -24, 43, -26],
        [166, -34, 179, -37, 172, -48, 166, -46],
        [-180, -69, -138, -70, -116, -75, -78, -74, -58, -63, -51, -70, -17, -72, 23, -71, 57, -69, 87, -65, 126, -67, 160, -74, 180, -68, 180, -82, -180, -82],
    ];
}
