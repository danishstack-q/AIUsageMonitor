using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using AIUsageMonitor.Models;
using AIUsageMonitor.Services;

namespace AIUsageMonitor.Controls;

public partial class HourlyBarChart : UserControl
{
    public static readonly DependencyProperty BucketsProperty =
        DependencyProperty.Register(
            nameof(Buckets),
            typeof(IEnumerable<HourlyTokenBucket>),
            typeof(HourlyBarChart),
            new PropertyMetadata(null, OnBucketsChanged));

    public static readonly DependencyProperty BarBrushProperty =
        DependencyProperty.Register(
            nameof(BarBrush),
            typeof(Brush),
            typeof(HourlyBarChart),
            new PropertyMetadata(Brushes.DeepSkyBlue, OnAppearanceChanged));

    public IEnumerable<HourlyTokenBucket>? Buckets
    {
        get => (IEnumerable<HourlyTokenBucket>?)GetValue(BucketsProperty);
        set => SetValue(BucketsProperty, value);
    }

    public Brush BarBrush
    {
        get => (Brush)GetValue(BarBrushProperty);
        set => SetValue(BarBrushProperty, value);
    }

    private INotifyCollectionChanged? _subscribedCollection;

    public HourlyBarChart()
    {
        InitializeComponent();
    }

    private static void OnBucketsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not HourlyBarChart chart)
            return;

        if (chart._subscribedCollection is not null)
        {
            chart._subscribedCollection.CollectionChanged -= chart.OnCollectionChanged;
            chart._subscribedCollection = null;
        }

        if (e.NewValue is INotifyCollectionChanged incc)
        {
            chart._subscribedCollection = incc;
            incc.CollectionChanged += chart.OnCollectionChanged;
        }

        chart.RenderBars();
    }

    private static void OnAppearanceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is HourlyBarChart chart)
            chart.RenderBars();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RenderBars();

    private void ChartCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => RenderBars();

    private void RenderBars()
    {
        ChartCanvas.Children.Clear();

        double w = ChartCanvas.ActualWidth;
        double h = ChartCanvas.ActualHeight;
        if (w <= 4 || h <= 4)
            return;

        var items = Buckets?.ToList() ?? new List<HourlyTokenBucket>();
        if (items.Count == 0)
            return;

        // Subtle baseline & mid gridline
        var gridBrush = new SolidColorBrush(Color.FromArgb(40, 148, 163, 184));
        gridBrush.Freeze();

        var midLine = new Line
        {
            X1 = 0,
            X2 = w,
            Y1 = Math.Round(h * 0.5),
            Y2 = Math.Round(h * 0.5),
            Stroke = gridBrush,
            StrokeThickness = 1,
            StrokeDashArray = new DoubleCollection { 2, 3 }
        };
        ChartCanvas.Children.Add(midLine);

        var baseLine = new Line
        {
            X1 = 0,
            X2 = w,
            Y1 = h - 1,
            Y2 = h - 1,
            Stroke = gridBrush,
            StrokeThickness = 1
        };
        ChartCanvas.Children.Add(baseLine);

        long maxTokens = Math.Max(1, items.Max(b => b.Tokens));
        int count = items.Count;
        double slotWidth = w / count;
        double gap = Math.Max(1.5, Math.Min(3.5, slotWidth * 0.25));
        double barWidth = Math.Max(2.0, slotWidth - gap);

        var emptyBrush = new SolidColorBrush(Color.FromRgb(32, 39, 54));
        emptyBrush.Freeze();

        bool hasAnyActivity = items.Any(b => b.Tokens > 0);

        for (int i = 0; i < count; i++)
        {
            var bucket = items[i];
            double ratio = bucket.Tokens > 0 ? (double)bucket.Tokens / maxTokens : 0;
            double barHeight = bucket.Tokens > 0
                ? Math.Max(4.0, ratio * (h - 4.0))
                : 2.0;

            var rect = new Rectangle
            {
                Width = barWidth,
                Height = barHeight,
                RadiusX = Math.Min(2.5, barWidth / 2.0),
                RadiusY = Math.Min(2.5, barWidth / 2.0),
                Fill = bucket.Tokens > 0 ? BarBrush : emptyBrush,
                Opacity = bucket.Tokens > 0 ? (i == count - 1 ? 1.0 : 0.85) : 0.7,
                ToolTip = $"{bucket.HourStartLocal:h:mm tt} · {UsageHelpers.FormatTokens(bucket.Tokens)} tokens"
            };

            Canvas.SetLeft(rect, i * slotWidth + gap * 0.5);
            Canvas.SetTop(rect, h - 1.0 - barHeight);
            ChartCanvas.Children.Add(rect);
        }

        if (!hasAnyActivity)
        {
            var emptyLabelBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            emptyLabelBrush.Freeze();
            var tb = new TextBlock
            {
                Text = "No activity in last 24h",
                FontSize = 11,
                Foreground = emptyLabelBrush,
                IsHitTestVisible = false
            };
            tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(tb, (w - tb.DesiredSize.Width) / 2.0);
            Canvas.SetTop(tb, Math.Max(4.0, (h - tb.DesiredSize.Height) / 2.0 - 4.0));
            ChartCanvas.Children.Add(tb);
        }
    }
}
