using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace AIUsageMonitor.Controls;

public sealed class PieSliceViewModel
{
    public string Label { get; init; } = "";
    public string PercentDisplay { get; init; } = "";
    public string Tooltip { get; init; } = "";
    public double Percent { get; init; }
    public Brush SliceBrush { get; init; } = Brushes.Gray;
    public Brush LabelTextBrush { get; init; } = Brushes.White;
}

public partial class PieChartControl : UserControl
{
    public static readonly DependencyProperty SlicesProperty =
        DependencyProperty.Register(
            nameof(Slices),
            typeof(IEnumerable<PieSliceViewModel>),
            typeof(PieChartControl),
            new PropertyMetadata(null, OnSlicesChanged));

    public IEnumerable<PieSliceViewModel>? Slices
    {
        get => (IEnumerable<PieSliceViewModel>?)GetValue(SlicesProperty);
        set => SetValue(SlicesProperty, value);
    }

    private INotifyCollectionChanged? _subscribed;

    public PieChartControl()
    {
        InitializeComponent();
    }

    private static void OnSlicesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not PieChartControl ctrl)
            return;

        if (ctrl._subscribed is not null)
        {
            ctrl._subscribed.CollectionChanged -= ctrl.OnCollectionChanged;
            ctrl._subscribed = null;
        }

        if (e.NewValue is INotifyCollectionChanged incc)
        {
            ctrl._subscribed = incc;
            incc.CollectionChanged += ctrl.OnCollectionChanged;
        }

        ctrl.RenderPie();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RenderPie();

    private void RenderPie()
    {
        PieCanvas.Children.Clear();
        var items = Slices?.Where(s => s.Percent > 0).ToList() ?? new List<PieSliceViewModel>();
        LegendList.ItemsSource = items;

        double size = Math.Min(PieCanvas.Width, PieCanvas.Height);
        double cx = size / 2.0;
        double cy = size / 2.0;
        double radius = size / 2.0 - 2.0;

        if (items.Count == 0)
        {
            var emptyBrush = new SolidColorBrush(Color.FromRgb(17, 21, 32));
            emptyBrush.Freeze();
            var emptyStroke = new SolidColorBrush(Color.FromRgb(45, 55, 72));
            emptyStroke.Freeze();
            var emptyTextBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            emptyTextBrush.Freeze();

            var emptyCircle = new Ellipse
            {
                Width = radius * 2,
                Height = radius * 2,
                Fill = emptyBrush,
                Stroke = emptyStroke,
                StrokeThickness = 1.2
            };
            Canvas.SetLeft(emptyCircle, cx - radius);
            Canvas.SetTop(emptyCircle, cy - radius);
            PieCanvas.Children.Add(emptyCircle);

            var label = new TextBlock
            {
                Text = "No data",
                FontSize = 11,
                Foreground = emptyTextBrush
            };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(label, cx - label.DesiredSize.Width / 2.0);
            Canvas.SetTop(label, cy - label.DesiredSize.Height / 2.0);
            PieCanvas.Children.Add(label);
            return;
        }

        var separatorStroke = new SolidColorBrush(Color.FromRgb(5, 5, 7));
        separatorStroke.Freeze();

        if (items.Count == 1 || items[0].Percent >= 99.95)
        {
            var s = items[0];
            var circle = new Ellipse
            {
                Width = radius * 2,
                Height = radius * 2,
                Fill = s.SliceBrush,
                Stroke = separatorStroke,
                StrokeThickness = 1.2,
                ToolTip = s.Tooltip
            };
            Canvas.SetLeft(circle, cx - radius);
            Canvas.SetTop(circle, cy - radius);
            PieCanvas.Children.Add(circle);

            AddSliceText(cx, cy, "100%", s.LabelTextBrush);
            return;
        }

        double total = items.Sum(s => s.Percent);
        double currentAngleDeg = -90.0;

        foreach (var slice in items)
        {
            double sweepDeg = (slice.Percent / total) * 360.0;
            if (sweepDeg <= 0.1)
                continue;

            // Clamp slightly below 360 for ArcSegment safety
            double clampedSweep = Math.Min(sweepDeg, 359.9);
            double startRad = currentAngleDeg * Math.PI / 180.0;
            double endRad = (currentAngleDeg + clampedSweep) * Math.PI / 180.0;

            var startPt = new Point(cx + radius * Math.Cos(startRad), cy + radius * Math.Sin(startRad));
            var endPt = new Point(cx + radius * Math.Cos(endRad), cy + radius * Math.Sin(endRad));

            var figure = new PathFigure { StartPoint = new Point(cx, cy), IsClosed = true, IsFilled = true };
            figure.Segments.Add(new LineSegment(startPt, true));
            figure.Segments.Add(new ArcSegment(
                endPt,
                new Size(radius, radius),
                0,
                clampedSweep > 180.0,
                SweepDirection.Clockwise,
                true));

            var geom = new PathGeometry();
            geom.Figures.Add(figure);

            var path = new Path
            {
                Data = geom,
                Fill = slice.SliceBrush,
                Stroke = separatorStroke,
                StrokeThickness = 1.2,
                ToolTip = slice.Tooltip
            };
            PieCanvas.Children.Add(path);

            if (slice.Percent >= 12.0)
            {
                double midRad = (currentAngleDeg + clampedSweep / 2.0) * Math.PI / 180.0;
                double labelR = radius * 0.62;
                double lx = cx + labelR * Math.Cos(midRad);
                double ly = cy + labelR * Math.Sin(midRad);
                AddSliceText(lx, ly, $"{slice.Percent:0}%", slice.LabelTextBrush);
            }

            currentAngleDeg += sweepDeg;
        }
    }

    private void AddSliceText(double centerX, double centerY, string text, Brush foreground)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = 9.5,
            FontWeight = FontWeights.Bold,
            Foreground = foreground,
            IsHitTestVisible = false
        };
        tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(tb, centerX - tb.DesiredSize.Width / 2.0);
        Canvas.SetTop(tb, centerY - tb.DesiredSize.Height / 2.0);
        PieCanvas.Children.Add(tb);
    }
}
