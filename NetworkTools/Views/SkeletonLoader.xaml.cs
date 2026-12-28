using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NetworkTools;

/// <summary>
/// Skeleton Screen dùng chung cho bảng Quản lý hạ tầng ("Table") và danh sách thẻ Hồ sơ thiết bị ("Cards").
/// Chỉ hiển thị sau độ trễ ~150ms để tránh chớp nháy khi tải nhanh, kết hợp fade-in êm khi dữ liệu sẵn sàng.
/// </summary>
public partial class SkeletonLoader : UserControl
{
    public static readonly DependencyProperty VariantProperty = DependencyProperty.Register(
        nameof(Variant), typeof(string), typeof(SkeletonLoader),
        new PropertyMetadata("Table", OnVariantChanged));

    private CancellationTokenSource? _delayCts;
    private bool _isShowing;

    public string Variant
    {
        get => (string)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    public SkeletonLoader()
    {
        InitializeComponent();
        BuildPlaceholders();
        SizeChanged += (_, _) =>
        {
            if (_isShowing)
            {
                StartShimmer();
            }
        };
    }

    private static void OnVariantChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SkeletonLoader loader)
        {
            loader.BuildPlaceholders();
        }
    }

    /// <summary>
    /// Lên lịch hiển thị Skeleton sau delayMs (mặc định 150ms). Nếu gọi HideAndReveal trước khi hết hạn thì không chớp nháy.
    /// </summary>
    public void ScheduleShow(int delayMs = 150)
    {
        CancelPendingDelay();
        var cts = new CancellationTokenSource();
        _delayCts = cts;

        _ = ShowAfterDelayAsync(cts.Token, delayMs);
    }

    /// <summary>
    /// Ẩn Skeleton và chạy hiệu ứng fade-in (Opacity 0 → 1) cho nội dung vừa nạp xong.
    /// </summary>
    public void HideAndReveal(UIElement? contentToReveal)
    {
        CancelPendingDelay();
        bool wasVisible = _isShowing || Visibility == Visibility.Visible;
        _isShowing = false;
        StopShimmer();

        if (wasVisible)
        {
            MotionHelper.Fade(this, 0.0, TimeSpan.FromMilliseconds(120), () =>
            {
                Visibility = Visibility.Collapsed;
                Opacity = 1.0;
            });
        }
        else
        {
            Visibility = Visibility.Collapsed;
        }

        if (contentToReveal is not null && MotionHelper.IsAnimationEnabled && wasVisible)
        {
            contentToReveal.BeginAnimation(UIElement.OpacityProperty, null);
            contentToReveal.Opacity = 0.0;
            MotionHelper.Fade(contentToReveal, 1.0, TimeSpan.FromMilliseconds(220));
        }
        else if (contentToReveal is not null)
        {
            contentToReveal.BeginAnimation(UIElement.OpacityProperty, null);
            contentToReveal.Opacity = 1.0;
        }
    }

    private async Task ShowAfterDelayAsync(CancellationToken token, int delayMs)
    {
        try
        {
            await Task.Delay(Math.Max(0, delayMs), token);
            if (token.IsCancellationRequested)
            {
                return;
            }

            await Dispatcher.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                _isShowing = true;
                BeginAnimation(UIElement.OpacityProperty, null);
                Opacity = 1.0;
                Visibility = Visibility.Visible;
                StartShimmer();
            });
        }
        catch (OperationCanceledException)
        {
            // Fast load completed before delay elapsed — no flicker!
        }
    }

    private void CancelPendingDelay()
    {
        if (_delayCts is not null)
        {
            try { _delayCts.Cancel(); } catch { }
            _delayCts.Dispose();
            _delayCts = null;
        }
    }

    private void StartShimmer()
    {
        if (!MotionHelper.IsAnimationEnabled)
        {
            ShimmerBeam.Visibility = Visibility.Collapsed;
            return;
        }

        ShimmerBeam.Visibility = Visibility.Visible;
        double targetX = Math.Max(420, ActualWidth + 100);
        var sweep = new DoubleAnimation(-260, targetX, TimeSpan.FromMilliseconds(1250))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        ShimmerTranslate.BeginAnimation(TranslateTransform.XProperty, sweep, HandoffBehavior.SnapshotAndReplace);
    }

    private void StopShimmer()
    {
        ShimmerTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        ShimmerTranslate.X = -260;
    }

    private void BuildPlaceholders()
    {
        if (PlaceholderHost is null)
        {
            return;
        }

        PlaceholderHost.Children.Clear();
        var stack = new StackPanel { Orientation = Orientation.Vertical };

        if (string.Equals(Variant, "Cards", StringComparison.OrdinalIgnoreCase))
        {
            for (int i = 0; i < 6; i++)
            {
                var card = new Border
                {
                    CornerRadius = new CornerRadius(12),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(12, 10, 12, 10),
                    Margin = new Thickness(0, 0, 0, 8)
                };
                card.SetResourceReference(Border.BackgroundProperty, "ThemeSubtleCardBrush");
                card.SetResourceReference(Border.BorderBrushProperty, "ThemeBorderBrush");

                var inner = new StackPanel();
                var topRow = new DockPanel();
                topRow.Children.Add(MakePill(58, 16, Dock.Right));
                topRow.Children.Add(MakeBar(130 + (i % 3) * 26, 13, 0));
                inner.Children.Add(topRow);
                inner.Children.Add(MakeBar(185 + (i % 2) * 35, 10, 8));
                inner.Children.Add(MakeBar(110 + (i % 3) * 18, 9, 6));

                card.Child = inner;
                stack.Children.Add(card);
            }
        }
        else
        {
            // Table header skeleton
            var header = new Border
            {
                Height = 34,
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 0, 0, 8),
                Padding = new Thickness(12, 0, 12, 0)
            };
            header.SetResourceReference(Border.BackgroundProperty, "ThemeGridHeaderBrush");
            var headerGrid = new Grid { VerticalAlignment = VerticalAlignment.Center };
            double[] colWidths = { 110, 100, 130, 110, 115, 95, 140 };
            for (int c = 0; c < colWidths.Length; c++)
            {
                headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var bar = MakeBar(colWidths[c] * 0.72, 10, 0);
                Grid.SetColumn(bar, c);
                headerGrid.Children.Add(bar);
            }
            header.Child = headerGrid;
            stack.Children.Add(header);

            // Table rows skeleton
            for (int r = 0; r < 9; r++)
            {
                var row = new Border
                {
                    Height = 36,
                    CornerRadius = new CornerRadius(7),
                    Margin = new Thickness(0, 0, 0, 5),
                    Padding = new Thickness(12, 0, 12, 0),
                    Opacity = Math.Max(0.45, 1.0 - r * 0.06)
                };
                row.SetResourceReference(Border.BackgroundProperty, r % 2 == 0 ? "ThemeSubtleCardBrush" : "ThemeGridAltRowBrush");

                var rowGrid = new Grid { VerticalAlignment = VerticalAlignment.Center };
                for (int c = 0; c < colWidths.Length; c++)
                {
                    rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    double w = colWidths[c] * (0.68 + ((r + c) % 3) * 0.14);
                    var bar = MakeBar(w, 10, 0);
                    Grid.SetColumn(bar, c);
                    rowGrid.Children.Add(bar);
                }

                row.Child = rowGrid;
                stack.Children.Add(row);
            }
        }

        PlaceholderHost.Children.Add(stack);
    }

    private static Border MakeBar(double width, double height, double topMargin)
    {
        var bar = new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new CornerRadius(height / 2.0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, topMargin, 8, 0),
            Opacity = 0.72
        };
        bar.SetResourceReference(Border.BackgroundProperty, "ThemeBorderBrush");
        return bar;
    }

    private static Border MakePill(double width, double height, Dock dock)
    {
        var pill = new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new CornerRadius(height / 2.0),
            Opacity = 0.65
        };
        pill.SetResourceReference(Border.BackgroundProperty, "ThemeAccentSoftBrush");
        DockPanel.SetDock(pill, dock);
        return pill;
    }
}
