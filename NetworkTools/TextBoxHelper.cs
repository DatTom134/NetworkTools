using System.Windows;
using System.Windows.Controls;

namespace NetworkTools;

/// <summary>
/// Attached properties hỗ trợ hiển thị Placeholder hiện đại cho mọi TextBox trong ứng dụng.
/// </summary>
public static class TextBoxHelper
{
    public static readonly DependencyProperty PlaceholderProperty =
        DependencyProperty.RegisterAttached(
            "Placeholder",
            typeof(string),
            typeof(TextBoxHelper),
            new FrameworkPropertyMetadata(string.Empty));

    public static string GetPlaceholder(DependencyObject obj) =>
        (string)obj.GetValue(PlaceholderProperty);

    public static void SetPlaceholder(DependencyObject obj, string value) =>
        obj.SetValue(PlaceholderProperty, value);

    public static readonly DependencyProperty HasTextProperty =
        DependencyProperty.RegisterAttached(
            "HasText",
            typeof(bool),
            typeof(TextBoxHelper),
            new FrameworkPropertyMetadata(false));

    public static bool GetHasText(DependencyObject obj) =>
        (bool)obj.GetValue(HasTextProperty);

    private static void SetHasText(DependencyObject obj, bool value) =>
        obj.SetValue(HasTextProperty, value);

    public static readonly DependencyProperty TrackTextProperty =
        DependencyProperty.RegisterAttached(
            "TrackText",
            typeof(bool),
            typeof(TextBoxHelper),
            new FrameworkPropertyMetadata(false, OnTrackTextChanged));

    public static bool GetTrackText(DependencyObject obj) =>
        (bool)obj.GetValue(TrackTextProperty);

    public static void SetTrackText(DependencyObject obj, bool value) =>
        obj.SetValue(TrackTextProperty, value);

    private static void OnTrackTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox textBox)
        {
            return;
        }

        if ((bool)e.NewValue)
        {
            SetHasText(textBox, !string.IsNullOrEmpty(textBox.Text));
            textBox.TextChanged -= TextBox_TextChanged;
            textBox.TextChanged += TextBox_TextChanged;
        }
        else
        {
            textBox.TextChanged -= TextBox_TextChanged;
        }
    }

    private static void TextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox textBox)
        {
            SetHasText(textBox, !string.IsNullOrEmpty(textBox.Text));
        }
    }
}
