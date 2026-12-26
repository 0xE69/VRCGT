using System.Windows;
using System.Windows.Media;
using VRCGroupTools.Services;

namespace VRCGroupTools.Views;

public sealed class MemberHistoryChart : FrameworkElement
{
    private (Point Point, MemberHistoryPoint Value)[] _targets = [];
    private readonly System.Windows.Controls.ToolTip _hover = new();
    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_targets.Length == 0) return;
        var x = e.GetPosition(this).X;
        var target = _targets.MinBy(p => Math.Abs(p.Point.X - x));
        if (Math.Abs(target.Point.X - x) > 18) { _hover.IsOpen = false; return; }
        _hover.Content = $"{DateTimeOffset.FromUnixTimeSeconds(target.Value.Timestamp).LocalDateTime:dd MMM HH:mm}   ·   {target.Value.Members:N0}";
        _hover.PlacementTarget = this;
        _hover.Placement = System.Windows.Controls.Primitives.PlacementMode.Relative;
        _hover.HorizontalOffset = target.Point.X;
        _hover.VerticalOffset = target.Point.Y - 36;
        _hover.IsOpen = true;
    }

    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover.IsOpen = false;
    }

    public static readonly DependencyProperty HistoryProperty = DependencyProperty.Register(
        nameof(History), typeof(VrcMemberHistory), typeof(MemberHistoryChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public VrcMemberHistory? History
    {
        get => (VrcMemberHistory?)GetValue(HistoryProperty);
        set => SetValue(HistoryProperty, value);
    }

    internal static HashSet<int> Breaks(IReadOnlyList<MemberHistoryPoint> ordered, bool hourly)
    {
        var starts = new HashSet<int>();
        // Public scans may be weekly. Infer cadence only from a series, never one isolated gap.
        var intervals = ordered.Zip(ordered.Skip(1), (a, b) => b.Timestamp - a.Timestamp)
            .Where(seconds => seconds > 0).Order().ToArray();
        long gap = hourly ? 7200 : 36 * 3600;
        if (!hourly && intervals.Length >= 3)
            gap = Math.Max(gap, 2 * intervals[(intervals.Length - 1) / 2]);
        long? previous = null;
        var index = 0;
        foreach (var sample in ordered)
        {
            if (sample.Members is null or < 0) { previous = null; continue; }
            if (previous == null || sample.Timestamp - previous > gap)
                starts.Add(index);
            previous = sample.Timestamp;
            index++;
        }
        return starts;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        _hover.IsOpen = false;
        _targets = [];
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        _hover.IsOpen = false;
        var ordered = History?.Points?.Where(p => p.Timestamp is >= 0 and <= 253402300799)
            .OrderBy(p => p.Timestamp).ToList() ?? [];
        var starts = Breaks(ordered, DataContext is ViewModels.DashboardViewModel { Metric: 3 });
        var samples = ordered.Where(p => p.Members >= 0).ToList();
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var muted = (Brush)FindResource("VrcMuted");
        FormattedText Label(string text) => new(text, System.Globalization.CultureInfo.CurrentCulture,
            System.Windows.FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, muted, dpi);
        if (samples.Count == 0)
        {
            drawing.DrawText(Label(DataContext is ViewModels.DashboardViewModel dashboard ? dashboard.Empty : "No member history available."), new Point(0, 10));
            return;
        }

        int min = samples.Min(p => p.Members!.Value), max = samples.Max(p => p.Members!.Value);
        long first = samples[0].Timestamp, last = samples[^1].Timestamp;
        double left = Label(max.ToString("N0")).Width + 12, right = ActualWidth - 4;
        double top = 10, bottom = ActualHeight - 24;
        if (right <= left || bottom <= top) return;

        var guide = new Pen((Brush)FindResource("VrcBorder"), 1);
        var color = (Brush)FindResource("VrcAccent");
        var pen = new Pen(color, 2) { LineJoin = PenLineJoin.Round };
        foreach (var value in new[] { max, min + (max - min) / 2, min }.Distinct())
        {
            double y = Y(value);
            drawing.DrawText(Label(value.ToString("N0")), new Point(0, y - 8));
            drawing.DrawLine(guide, new Point(left, y), new Point(right, y));
        }
        double Y(int value) => max == min ? (top + bottom) / 2 : bottom - (value - min) * (bottom - top) / (max - min);
        var points = samples.Select(sample => new Point(
            last == first ? (left + right) / 2 : left + (sample.Timestamp - first) * (right - left) / (last - first),
            Y(sample.Members!.Value))).ToArray();
        _targets = points.Zip(samples, (point, sample) => (point, sample)).ToArray();
        if (points.Length > 1)
        {
            var area = new StreamGeometry();
            using (var path = area.Open())
            {
                for (int i = 0; i < points.Length; i++)
                {
                    if (starts.Contains(i))
                    {
                        path.BeginFigure(new Point(points[i].X, bottom), true, false);
                        path.LineTo(points[i], false, false);
                    }
                    else path.LineTo(points[i], true, false);
                    if (i == points.Length - 1 || starts.Contains(i + 1))
                        path.LineTo(new Point(points[i].X, bottom), false, false);
                }
            }
            var accent = (color as SolidColorBrush)?.Color ?? Colors.Transparent;
            var fill = new LinearGradientBrush(Color.FromArgb(54, accent.R, accent.G, accent.B),
                Color.FromArgb(0, accent.R, accent.G, accent.B), 90);
            drawing.DrawGeometry(fill, pen, area);
        }
        foreach (var point in points) drawing.DrawEllipse(color, null, point, 2, 2);
        drawing.DrawEllipse(color, new Pen((Brush)FindResource("VrcSurface"), 1.5), points[^1], 4, 4);
        FormattedText Date(long ts) => Label(DateTimeOffset.FromUnixTimeSeconds(ts).LocalDateTime.ToString(last - first < 86400 ? "dd MMM HH:mm" : "dd MMM yyyy"));
        drawing.DrawText(Date(first), new Point(left, bottom + 6));
        var end = Date(last);
        if (last != first && right - end.Width > left + Date(first).Width + 8)
            drawing.DrawText(end, new Point(right - end.Width, bottom + 6));
    }
}
