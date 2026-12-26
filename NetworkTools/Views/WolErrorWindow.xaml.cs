using System.Windows;

namespace NetworkTools;

public partial class WolErrorWindow : Window
{
    public WolErrorWindow(string deviceLabel, string errorSummary, string hint)
    {
        InitializeComponent();
        MotionHelper.AttachTransparentWindowMotion(this, WolErrorRootBorder);
        txtDeviceTarget.Text = deviceLabel;
        txtErrorSummary.Text = errorSummary;
        txtErrorHint.Text = hint;
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
