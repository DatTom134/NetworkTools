using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NetworkTools;

public enum ToastKind
{
    Info,
    Success,
    Warning,
    Error
}

/// <summary>
/// Vùng hiển thị thông báo dạng Toast (phong cách web): tự ẩn sau ~5 giây, tạm dừng khi di chuột vào,
/// hỗ trợ nút chữ "Xem chi tiết" và nút vector "Bỏ qua".
/// </summary>
public partial class ToastHost : UserControl
{
    private const int MaxVisibleToasts = 4;
    private static ToastHost? _activeHost;

    public ToastHost()
    {
        InitializeComponent();
        Loaded += (_, _) => _activeHost = this;
        Unloaded += (_, _) =>
        {
            if (ReferenceEquals(_activeHost, this))
            {
                _activeHost = null;
            }
        };
    }

    /// <summary>
    /// Hiển thị một Toast thông báo dùng chung toàn ứng dụng.
    /// </summary>
    public static void Show(
        string title,
        string message,
        ToastKind kind = ToastKind.Info,
        string? details = null,
        Action? onViewDetails = null,
        int durationSeconds = 5)
    {
        ToastHost? host = _activeHost;
        if (host is null)
        {
            return;
        }

        if (!host.Dispatcher.CheckAccess())
        {
            host.Dispatcher.BeginInvoke(new Action(() =>
                Show(title, message, kind, details, onViewDetails, durationSeconds)));
            return;
        }

        host.AddToast(title, message, kind, details, onViewDetails, durationSeconds);
    }

    private void AddToast(
        string title,
        string message,
        ToastKind kind,
        string? details,
        Action? onViewDetails,
        int durationSeconds)
    {
        while (ToastContainer.Children.Count >= MaxVisibleToasts)
        {
            ToastContainer.Children.RemoveAt(0);
        }

        Color accentColor = kind switch
        {
            ToastKind.Success => Color.FromRgb(5, 150, 105),
            ToastKind.Warning => Color.FromRgb(217, 119, 6),
            ToastKind.Error => Color.FromRgb(225, 29, 72),
            _ => Color.FromRgb(37, 99, 235)
        };

        var card = new Border
        {
            Margin = new Thickness(0, 8, 0, 0),
            Padding = new Thickness(14, 12, 12, 12),
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(245, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(220, 230, 245)),
            BorderThickness = new Thickness(1),
            Opacity = 0,
            Effect = new DropShadowEffect
            {
                Color = Color.FromRgb(30, 58, 138),
                BlurRadius = 22,
                ShadowDepth = 6,
                Opacity = 0.18
            }
        };

        var rootGrid = new Grid();
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var accentBar = new Border
        {
            Background = new SolidColorBrush(accentColor),
            CornerRadius = new CornerRadius(2),
            VerticalAlignment = VerticalAlignment.Stretch
        };
        Grid.SetColumn(accentBar, 0);
        rootGrid.Children.Add(accentBar);

        var contentStack = new StackPanel();
        Grid.SetColumn(contentStack, 2);

        // Header row: Title + vector Dismiss button
        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleText = new TextBlock
        {
            Text = title,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(titleText, 0);
        headerGrid.Children.Add(titleText);

        var dismissButton = CreateDismissVectorButton();
        Grid.SetColumn(dismissButton, 1);
        headerGrid.Children.Add(dismissButton);
        contentStack.Children.Add(headerGrid);

        // Body message
        var messageText = new TextBlock
        {
            Text = message,
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 8, 0)
        };
        contentStack.Children.Add(messageText);

        // Optional "Xem chi tiết" text button
        bool hasDetails = onViewDetails is not null || !string.IsNullOrWhiteSpace(details);
        if (hasDetails)
        {
            var detailsButton = CreateDetailsTextButton(accentColor);
            detailsButton.Margin = new Thickness(0, 8, 0, 0);
            detailsButton.HorizontalAlignment = HorizontalAlignment.Left;
            detailsButton.Click += (_, _) =>
            {
                RemoveToast(card);
                if (onViewDetails is not null)
                {
                    onViewDetails();
                }
                else if (!string.IsNullOrWhiteSpace(details))
                {
                    MessageBox.Show(details, title, MessageBoxButton.OK, MessageBoxImage.Information);
                }
            };
            contentStack.Children.Add(detailsButton);
        }

        rootGrid.Children.Add(contentStack);
        card.Child = rootGrid;
        ToastContainer.Children.Add(card);

        // Auto-hide timer (~5s), paused while mouse hovers over the toast
        var timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(Math.Max(1, durationSeconds))
        };

        bool isClosed = false;
        void CloseToast()
        {
            if (isClosed)
            {
                return;
            }

            isClosed = true;
            timer.Stop();
            RemoveToast(card);
        }

        timer.Tick += (_, _) => CloseToast();
        dismissButton.Click += (_, _) => CloseToast();

        card.MouseEnter += (_, _) => timer.Stop();
        card.MouseLeave += (_, _) =>
        {
            if (!isClosed)
            {
                timer.Start();
            }
        };

        // Fade-in animation
        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        card.BeginAnimation(OpacityProperty, fadeIn);
        timer.Start();
    }

    private void RemoveToast(Border card)
    {
        var fadeOut = new DoubleAnimation(card.Opacity, 0, TimeSpan.FromMilliseconds(150));
        fadeOut.Completed += (_, _) => ToastContainer.Children.Remove(card);
        card.BeginAnimation(OpacityProperty, fadeOut);
    }

    private static Button CreateDismissVectorButton()
    {
        var closeIcon = new Path
        {
            Width = 10,
            Height = 10,
            Stretch = Stretch.Uniform,
            Data = Geometry.Parse("M 1,1 L 9,9 M 9,1 L 1,9"),
            Stroke = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };

        var chromeTemplate = new ControlTemplate(typeof(Button));
        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.Name = "DismissChrome";
        borderFactory.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        borderFactory.SetValue(Border.WidthProperty, 24.0);
        borderFactory.SetValue(Border.HeightProperty, 24.0);

        var presenterFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        presenterFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenterFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(presenterFactory);
        chromeTemplate.VisualTree = borderFactory;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(241, 245, 249)), "DismissChrome"));
        chromeTemplate.Triggers.Add(hoverTrigger);

        return new Button
        {
            Content = closeIcon,
            Template = chromeTemplate,
            Cursor = Cursors.Hand,
            ToolTip = "Bỏ qua",
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(6, -2, -2, 0)
        };
    }

    private static Button CreateDetailsTextButton(Color accentColor)
    {
        var template = new ControlTemplate(typeof(Button));
        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.Name = "DetailsChrome";
        borderFactory.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        borderFactory.SetValue(Border.PaddingProperty, new Thickness(6, 3, 6, 3));

        var presenterFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        presenterFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenterFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(presenterFactory);
        template.VisualTree = borderFactory;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(
            Border.BackgroundProperty,
            new SolidColorBrush(Color.FromArgb(24, accentColor.R, accentColor.G, accentColor.B)),
            "DetailsChrome"));
        template.Triggers.Add(hoverTrigger);

        return new Button
        {
            Content = "Xem chi tiết",
            Template = template,
            Foreground = new SolidColorBrush(accentColor),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Cursor = Cursors.Hand
        };
    }
}
