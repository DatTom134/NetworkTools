using System;
using System.Net;
using System.Windows;

namespace NetworkTools;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Sự kiện khi người dùng nhấn nút "Tính toán"
    /// </summary>
    private void BtnCalculate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // Cụm 1: Lấy dữ liệu đầu vào từ ô TextBox và làm sạch khoảng trắng
            string input = txtInput.Text.Trim();

            // Cụm 2: Tách địa chỉ IP và số bit Subnet (CIDR) dựa trên ký tự '/' 
            string[] parts = input.Split('/');
            if (parts.Length != 2)
            {
                MessageBox.Show("Vui lòng nhập đúng định dạng (Ví dụ: 192.168.1.1/24)", "Lỗi định dạng", MessageBoxButton.OK, MessageBoxImage.Warning);
                return; 
            }

            string ipString = parts[0];
            if (!IPAddress.TryParse(ipString, out IPAddress? ipAddress) || ipAddress.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
            {
                MessageBox.Show("Đại chỉ IPv4 không hợp lệ", "Lỗi IP", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!int.TryParse(parts[1], out int cidr) || cidr < 0 || cidr > 32)
            {
                MessageBox.Show("Đọ dài Subnet (CIDR) phải nằm trong khoảng từ 0 đến 32", "Lỗi CIDR", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Cụm 3: Chuyển đổi địa chỉ IP thành dnajg số nguyên 32-bit (UInt32) để thoa tác Bitwise
            byte[] ipBytes = ipAddress.GetAddressBytes();
            // đảo ngược thứ tự byte nếu hệ thống dùng Little-Endian để chuẩn hóa theo Network Byte Order (Big-Endian)
            if (BitConverter.IsLittleEndian)
            {
                Array.Reverse(ipBytes);
            }
            uint ipInt = BitConverter.ToUInt32(ipBytes, 0);

            // Cụm 4: Tính toán Subnet Mask bằng phép dịch bit (Bitwise Shift)
            // Ví dụ  CIDR = 24 -> 32 - 24 = 8 bit host -> !(0xFFFFFFFF >> 24) << 24 ...
            uint subnetMaskInt = cidr == 0 ? 0 : 0xFFFFFFFF << (32 - cidr);

            // Cụm 5: Tính toán Network Address (Địa chỉ mạng) bằng phép toán Bitwise AND giữa IP và Subnet Mask
            uint networkInt = ipInt & subnetMaskInt;

            // Cụm 6: Tính toán Ưildcard Mask (Đảo ngược của Subnet Mask) bằng phép toán Bitwise NOT
            uint wildcardInt = ~subnetMaskInt;

            // Cụm 7: Tính toán Broadcast Address (Địa chỉ quảng bá) bằng phép toán Bitwise OR với Wildcard Mask
            uint broadcastInt = networkInt | wildcardInt;

            // Cụm 8: Xác định dải IP khả dụng (Usbale IP Range) cho thiết bị/host
            uint firstHostInt = cidr >= 31 ? networkInt : networkInt + 1;
            uint lastHostInt = cidr >= 31 ? broadcastInt : broadcastInt - 1;
            long totalHosts = cidr >= 31 ? (cidr == 32 ? 1 : 2) : (long)Math.Pow(2, 32 - cidr) - 2;

            // Cụm 9: Chuyển đổi ngược các giá trị số nguyên 32-bit về dạng chuỗi IP chuẩn (dotted-decimal)
            string strSubnetMask = IntToIpString(subnetMaskInt);
            string strWildcard = IntToIpString(wildcardInt);
            string strNetwork = IntToIpString(networkInt);
            string strBroadcast = IntToIpString(broadcastInt);
            string strFirstHost = IntToIpString(firstHostInt);
            string strLastHost = IntToIpString(lastHostInt);

            // Cụm 10: Hiển thị toàn bộ kết quả phân tích ra màn hình giao diện
                txtResult.Text =    $"--- THÔNG TIN CHI TIẾT SUBNET ---" +
                                    $"\n• Địa chỉ IP đầu vào  : {ipAddress}" +
                                    $"\n• Subnet CIDR          : /{cidr}" +
                                    $"\n• Subnet Mask          : {strSubnetMask}" +
                                    $"\n• Wildcard Mask        : {strWildcard}" +
                                    $"\n• Network Address      : {strNetwork}" +
                                    $"\n• Broadcast Address    : {strBroadcast}" +
                                    $"\n• Dải IP Khả dụng      : {strFirstHost} -> {strLastHost}" +
                                    $"\n• Tổng số IP           : {Math.Pow(2, 32 - cidr):N0}" +
                                    $"\n• Số lượng Host dùng   : {(totalHosts > 0 ? totalHosts : 0):N0}";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Đã xảy ra lỗi hệ thống: {ex.Message}", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// Hàm phụ trợ: Chuyển đổi số nguyên 32-bit thành chuỗi định dạng địa chỉ IP IPv4
    /// </summary>
    private string IntToIpString(uint ipInt)
    {
        byte[] bytes = BitConverter.GetBytes(ipInt);
        if (BitConverter.IsLittleEndian)
        {
            Array.Reverse(bytes);
        }
        return new IPAddress(bytes).ToString();
    }
}