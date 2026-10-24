using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace NetworkTools;

/// <summary>
/// Khởi động ứng dụng WPF và ghi log nếu cửa sổ chính không thể mở.
/// </summary>
public partial class App : Application
{
    private static readonly string StartupLogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NetworkTools",
        "startup-error.log");

    public App()
    {
        DispatcherUnhandledException += App_DispatcherUnhandledException;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            var mainWindow = new NetworkTools.MainWindow();
            MainWindow = mainWindow;
            mainWindow.Show();
        }
        catch (Exception ex)
        {
            WriteStartupError(ex);
            MessageBox.Show(
                $"NetworkTools không thể mở cửa sổ chính.\n\nLỗi: {ex.Message}\n\nChi tiết đã được ghi vào:\n{StartupLogPath}",
                "Lỗi khởi động NetworkTools", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteStartupError(e.Exception);
        e.Handled = true;
        MessageBox.Show(
            $"NetworkTools gặp lỗi giao diện và sẽ đóng để tránh trạng thái không ổn định.\n\nLỗi: {e.Exception.Message}\n\nChi tiết đã được ghi vào:\n{StartupLogPath}",
            "Lỗi ứng dụng NetworkTools", MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown(-1);
    }

    private static void WriteStartupError(Exception exception)
    {
        try
        {
            string? directory = Path.GetDirectoryName(StartupLogPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.AppendAllText(StartupLogPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}]\r\n{exception}\r\n" + new string('-', 80) + "\r\n");
        }
        catch
        {
            // Lỗi ghi log không được che mất lỗi gốc.
        }
    }
}
