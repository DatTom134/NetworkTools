using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NetworkTools;

/// <summary>
/// Vòng cung KPI (Ring / Donut Gauge) gọn nhẹ dùng WPF Path + ArcSegment, không phụ thuộc thư viện ngoài.
/// </summary>
public partial class DonutGauge : UserControl
{
    public static readonly DependencyProperty PercentageProperty = DependencyProperty.Register(
        nameof(Percentage), typeof(double), typeof(DonutGauge),
        new PropertyMetadata(0.0, OnVisualChanged));

    public static readonly DependencyProperty StrokeBrushProperty = DependencyProperty.Register(
        nameof(StrokeBrush), typeof(Brush), typeof(DonutGauge),
        new PropertyMetadata(Brushes.DodgerBlue));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(DonutGauge),
        new PropertyMetadata(new SolidColorBrush(Color.FromArgb(40, 128, 128, 128))));

    public static readonly DependencyProperty CenterTextProperty = DependencyProperty.Register(
        nameof(CenterText), typeof(string), typeof(DonutGauge),
        new PropertyMetadata("0%"));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(DonutGauge),
        new PropertyMetadata(4.5, OnVisualChanged));

    public double Percentage
    {
        get => (double)GetValue(PercentageProperty);
        set => SetValue(PercentageProperty, value);
    }

    public Brush StrokeBrush
    {
        get => (Brush)GetValue(StrokeBrushProperty);
        set => SetValue(StrokeBrushProperty, value);
    }

    public Brush TrackBrush
    {
        get => (Brush)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public string CenterText
    {
        get => (string)GetValue(CenterTextProperty);
        set => SetValue(CenterTextProperty, value);
    }

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public DonutGauge()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateArc();
        SizeChanged += (_, _) => UpdateArc();
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DonutGauge gauge)
        {
            gauge.UpdateArc();
        }
    }

    private void UpdateArc()
    {
        if (ValueArc is null) return;

        double pct = Math.Clamp(Percentage, 0, 100);
        if (pct <= 0.1)
        {
            ValueArc.Data = null;
            return;
        }

        double center = 23.0;
        double radius = Math.Max(4.0, (42.0 - StrokeThickness) / 2.0 + StrokeThickness / 2.0 - 2.0);
        // Khớp chính xác đường tâm của TrackRing (Ellipse 42x42 căn giữa trong 46x46).
        radius = (42.0 - StrokeThickness) / 2.0;

        if (pct >= 99.9)
        {
            ValueArc.Data = new EllipseGeometry(new Point(center, center), radius, radius);
            return;
        }

        double angleRad = (pct / 100.0 * 360.0 - 90.0) * Math.PI / 180.0;
        Point start = new(center, center - radius);
        Point end = new(center + radius * Math.Cos(angleRad), center + radius * Math.Sin(angleRad));
        bool isLargeArc = pct > 50.0;

        var figure = new PathFigure { StartPoint = start, IsClosed = false };
        figure.Segments.Add(new ArcSegment
        {
            Point = end,
            Size = new Size(radius, radius),
            SweepDirection = SweepDirection.Clockwise,
            IsLargeArc = isLargeArc
        });

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        ValueArc.Data = geometry;
    }
}
