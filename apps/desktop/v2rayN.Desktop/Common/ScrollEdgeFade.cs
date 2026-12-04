using Avalonia.Controls.Presenters;
using Avalonia.VisualTree;
using System.Runtime.CompilerServices;

namespace v2rayN.Desktop.Common;

/// <summary>Fades only clipped viewport edges, not scrollbars or content at the ends.</summary>
internal static class ScrollEdgeFade
{
    private static readonly ConditionalWeakTable<ScrollViewer, State> States = new();

    internal static void Register()
    {
        Control.LoadedEvent.AddClassHandler<ScrollViewer>((viewer, args) =>
        {
            if (States.TryGetValue(viewer, out _) || viewer.Classes.Contains("NoScrollEdgeFade"))
                return;
            var presenter = viewer.GetVisualChildren()
                .SelectMany(c => c is ScrollContentPresenter ? new[] { c } : c.GetVisualDescendants())
                .OfType<ScrollContentPresenter>().FirstOrDefault();
            if (presenter is null || presenter.OpacityMask is not null) return;
            var state = new State(viewer, presenter);
            States.Add(viewer, state);
            state.Attach();
        });
        Control.UnloadedEvent.AddClassHandler<ScrollViewer>((viewer, args) =>
        {
            if (!States.TryGetValue(viewer, out var state)) return;
            States.Remove(viewer);
            state.Dispose();
        });
    }

    private sealed class State(ScrollViewer viewer, ScrollContentPresenter presenter) : IDisposable
    {
        private (bool Left, bool Right, bool Top, bool Bottom, Size View)? _key;
        private IBrush? _mask;

        internal void Attach()
        {
            viewer.ScrollChanged += Change;
            Refresh();
        }

        public void Dispose()
        {
            viewer.ScrollChanged -= Change;
            if (ReferenceEquals(presenter.OpacityMask, _mask))
                presenter.ClearValue(Visual.OpacityMaskProperty);
        }

        private void Change(object? sender, ScrollChangedEventArgs e)
        {
            if (ReferenceEquals(e.Source, viewer)) Refresh();
        }

        private void Refresh()
        {
            var view = presenter.Viewport;
            var extent = presenter.Extent;
            var offset = presenter.Offset;
            var dx = extent.Width - offset.X - view.Width;
            var dy = extent.Height - offset.Y - view.Height;
            var key = (offset.X > 1, dx > 1, offset.Y > 1, dy > 1, view);
            if (_key == key) return;
            _key = key;
            if (view.Width < 30 || view.Height < 30 || !(key.Item1 || key.Item2 || key.Item3 || key.Item4))
            {
                presenter.ClearValue(Visual.OpacityMaskProperty);
                _mask = null;
                return;
            }
            _mask = Build(view, key.Item1, key.Item2, key.Item3, key.Item4);
            presenter.OpacityMask = _mask;
        }
    }

    private static IBrush Build(Size size, bool left, bool right, bool top, bool bottom)
    {
        const double edge = 9;
        var xs = new[] { 0, left ? edge : 0, size.Width - (right ? edge : 0), size.Width };
        var ys = new[] { 0, top ? edge : 0, size.Height - (bottom ? edge : 0), size.Height };
        var drawing = new DrawingGroup();
        for (var y = 0; y < 3; y++)
        for (var x = 0; x < 3; x++)
        {
            var rect = new Rect(xs[x], ys[y], xs[x + 1] - xs[x], ys[y + 1] - ys[y]);
            if (rect.Width <= 0 || rect.Height <= 0) continue;
            IBrush brush = Brushes.White;
            if (x != 1 || y != 1)
            {
                var minX = x == 0 ? 0 : x == 2 ? 1 : .5;
                var minY = y == 0 ? 0 : y == 2 ? 1 : .5;
                brush = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(minX, minY, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1 - minX, 1 - minY, RelativeUnit.Relative),
                    // Leave the clipped portion readable while softening the cut.
                    GradientStops =
                    {
                        new GradientStop(Color.FromArgb(78, 255, 255, 255), 0),
                        new GradientStop(Color.FromArgb(210, 255, 255, 255), .56),
                        new GradientStop(Colors.White, 1),
                    },
                };
            }
            drawing.Children.Add(new GeometryDrawing { Geometry = new RectangleGeometry(rect), Brush = brush });
        }
        return new DrawingBrush(drawing);
    }
}
