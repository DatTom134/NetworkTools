using System;
using System.Collections.Generic;
using System.Windows.Input;

namespace NetworkTools.Services;

public static class ShortcutGestureHelper
{
    public sealed record ShortcutDescriptor(string ActionId, string Title, string Description, string DefaultGesture);

    public static readonly IReadOnlyList<ShortcutDescriptor> Catalog = new List<ShortcutDescriptor>
    {
        new("NavScan", "Chuyển trang Danh sách scan", "Mở nhanh màn hình quét IPv4", "Ctrl+1"),
        new("NavInfrastructure", "Chuyển trang Quản lý hạ tầng", "Mở nhanh bảng quản lý hạ tầng", "Ctrl+2"),
        new("NavDeviceProfile", "Chuyển trang Hồ sơ thiết bị", "Mở nhanh trang hồ sơ thiết bị tập trung", "Ctrl+3"),
        new("NavHardware", "Chuyển trang Phần cứng (PC/Laptop)", "Mở nhanh trang cấu hình phần cứng PC/Laptop", "Ctrl+4"),
        new("StartOrStopScan", "Bắt đầu / Dừng quét mạng", "Kích hoạt hoặc dừng lượt quét IPv4 hiện tại", "F5"),
        new("FocusSearch", "Tìm kiếm nhanh trên trang", "Đưa con trỏ vào ô tìm kiếm của trang đang mở", "Ctrl+F"),
        new("QuickSave", "Lưu nhanh thay đổi", "Lưu thiết bị hoặc bảng dữ liệu trên trang đang mở", "Ctrl+S"),
        new("OpenDiagram3D", "Mở Sơ đồ Công ty 2D/3D", "Mở cửa sổ thiết kế & quan sát sơ đồ", "Ctrl+M"),
        new("OpenPortTester", "Mở TCP Port Tester", "Mở công cụ kiểm tra cổng TCP", "Ctrl+T"),
        new("OpenDiagnostics", "Mở Chẩn đoán mạng", "Mở Traceroute, DNS và Wake-on-LAN", "Ctrl+D"),
        new("OpenSettings", "Mở Cài đặt", "Mở cửa sổ thiết lập ứng dụng", "Ctrl+OemComma")
    };

    public static bool TryFormatKeyEvent(KeyEventArgs e, out string gesture)
    {
        gesture = string.Empty;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None)
        {
            return false;
        }

        ModifierKeys mods = Keyboard.Modifiers;
        bool isFunctionKey = key >= Key.F1 && key <= Key.F12;
        if (mods == ModifierKeys.None && !isFunctionKey)
        {
            // Tránh bắt phím đơn (A..Z, 1..9) làm hỏng việc nhập chữ trong TextBox
            return false;
        }

        var parts = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        parts.Add(FormatKeyToken(key));

        gesture = string.Join("+", parts);
        return true;
    }

    public static string ToDisplayString(string? gesture)
    {
        if (string.IsNullOrWhiteSpace(gesture)) return "Chưa gán";
        return gesture.Replace("OemComma", ",", StringComparison.OrdinalIgnoreCase)
                      .Replace("OemPeriod", ".", StringComparison.OrdinalIgnoreCase)
                      .Replace("D1", "1", StringComparison.Ordinal)
                      .Replace("D2", "2", StringComparison.Ordinal)
                      .Replace("D3", "3", StringComparison.Ordinal)
                      .Replace("D4", "4", StringComparison.Ordinal)
                      .Replace("D5", "5", StringComparison.Ordinal)
                      .Replace("D6", "6", StringComparison.Ordinal)
                      .Replace("D7", "7", StringComparison.Ordinal)
                      .Replace("D8", "8", StringComparison.Ordinal)
                      .Replace("D9", "9", StringComparison.Ordinal)
                      .Replace("D0", "0", StringComparison.Ordinal);
    }

    public static bool Matches(KeyEventArgs e, string? gestureText)
    {
        if (string.IsNullOrWhiteSpace(gestureText)) return false;

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.None) return false;

        ModifierKeys expectedMods = ModifierKeys.None;
        Key expectedKey = Key.None;

        foreach (string rawToken in gestureText.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (rawToken.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                rawToken.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                expectedMods |= ModifierKeys.Control;
            }
            else if (rawToken.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                expectedMods |= ModifierKeys.Shift;
            }
            else if (rawToken.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                expectedMods |= ModifierKeys.Alt;
            }
            else
            {
                expectedKey = ParseKeyToken(rawToken);
            }
        }

        if (expectedKey == Key.None) return false;
        return Keyboard.Modifiers == expectedMods && key == expectedKey;
    }

    private static string FormatKeyToken(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => ((char)('0' + (key - Key.NumPad0))).ToString(),
        _ => key.ToString()
    };

    private static Key ParseKeyToken(string token)
    {
        if (token.Length == 1 && token[0] is >= '0' and <= '9')
        {
            return Key.D0 + (token[0] - '0');
        }
        if (token == ",") return Key.OemComma;
        if (token == ".") return Key.OemPeriod;

        return Enum.TryParse<Key>(token, true, out Key parsed) ? parsed : Key.None;
    }
}
