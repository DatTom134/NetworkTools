using System.Net.Http;
using System.Text;
using System.IO;

namespace NetworkTools.Services;

/// <summary>
/// Tra nhà sản xuất theo OUI bằng registry CSV của IEEE được lưu cục bộ.
/// Không gửi địa chỉ MAC của người dùng tới dịch vụ tra cứu bên thứ ba.
/// </summary>
public sealed class OuiVendorLookupService
{
    private const string IEEE_OUI_CSV_URL = "https://standards-oui.ieee.org/oui/oui.csv";
    private const long MINIMUM_VALID_REGISTRY_BYTES = 100_000;
    private const long MAXIMUM_VALID_REGISTRY_BYTES = 25_000_000;

    private readonly object _syncLock = new();
    private Dictionary<string, string> _vendorsByOui = new(StringComparer.OrdinalIgnoreCase);
    private string _databasePath = string.Empty;

    public OuiVendorLookupService()
    {
        _databasePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NetworkTools",
            "oui.csv");

        // Cho phép triển khai registry bên cạnh ứng dụng; ưu tiên cache LocalAppData nếu đã có.
        string bundledPath = Path.Combine(AppContext.BaseDirectory, "Data", "oui.csv");
        if (!File.Exists(_databasePath) && File.Exists(bundledPath))
        {
            _databasePath = bundledPath;
        }

        if (File.Exists(_databasePath))
        {
            try
            {
                Dictionary<string, string> loadedVendors = ParseRegistry(File.ReadAllText(_databasePath, Encoding.UTF8));
                if (loadedVendors.Count > 0)
                {
                    _vendorsByOui = loadedVendors;
                }
            }
            catch (IOException)
            {
                // Giữ registry rỗng; người dùng có thể cập nhật lại từ nút trên giao diện.
            }
            catch (UnauthorizedAccessException)
            {
                // Không làm ứng dụng không khởi động được chỉ vì cache không đọc được.
            }
        }
    }

    /// <summary>Đường dẫn registry OUI đang được dùng.</summary>
    public string DatabasePath => _databasePath;

    /// <summary>Số OUI đang được nạp vào bộ nhớ.</summary>
    public int LoadedOuiCount
    {
        get
        {
            lock (_syncLock)
            {
                return _vendorsByOui.Count;
            }
        }
    }

    /// <summary>
    /// Tra tên hãng từ sáu chữ số hex đầu tiên của MAC. Chuỗi rỗng được trả về nếu không biết.
    /// </summary>
    public string LookupVendor(string? macAddress)
    {
        string normalizedMac = NormalizeMac(macAddress);
        if (normalizedMac.Length < 6)
        {
            return string.Empty;
        }

        // MAC có bit locally-administered thường là địa chỉ ngẫu nhiên/được quản trị thủ công;
        // không nên gán nhầm hãng dựa trên prefix đó.
        byte firstOctet = Convert.ToByte(normalizedMac[..2], 16);
        if ((firstOctet & 0x02) != 0)
        {
            return "MAC cục bộ/ngẫu nhiên";
        }

        string oui = normalizedMac[..6];
        lock (_syncLock)
        {
            return _vendorsByOui.TryGetValue(oui, out string? vendor) ? vendor : string.Empty;
        }
    }

    /// <summary>
    /// Tải registry MA-L/OUI chính thức của IEEE và lưu vào LocalAppData.
    /// </summary>
    /// <returns>Số OUI hợp lệ được nạp.</returns>
    public async Task<int> RefreshDatabaseAsync(CancellationToken cancellationToken = default)
    {
        using var httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(45)
        };
        httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("NetworkTools-LAN-Device-Discovery/1.0");

        using HttpResponseMessage response = await httpClient.GetAsync(
            IEEE_OUI_CSV_URL,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is long contentLength && contentLength > MAXIMUM_VALID_REGISTRY_BYTES)
        {
            throw new InvalidDataException("Tệp OUI vượt giới hạn kích thước an toàn (25 MB).");
        }

        await using Stream responseStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream();
        byte[] buffer = new byte[81920];
        int bytesRead;
        while ((bytesRead = await responseStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (memory.Length + bytesRead > MAXIMUM_VALID_REGISTRY_BYTES)
            {
                throw new InvalidDataException("Tệp OUI tải xuống vượt giới hạn kích thước an toàn (25 MB).");
            }

            memory.Write(buffer, 0, bytesRead);
        }

        byte[] content = memory.ToArray();
        if (content.LongLength < MINIMUM_VALID_REGISTRY_BYTES)
        {
            throw new InvalidDataException(
                "Tệp OUI tải xuống quá nhỏ, không giống registry CSV chính thức của IEEE.");
        }

        string csvText = Encoding.UTF8.GetString(content);
        Dictionary<string, string> updatedVendors = ParseRegistry(csvText);
        if (updatedVendors.Count < 1000)
        {
            throw new InvalidDataException(
                $"Registry OUI chỉ có {updatedVendors.Count:N0} mục hợp lệ; dữ liệu chưa được cập nhật.");
        }

        string localPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NetworkTools",
            "oui.csv");
        string? directory = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string temporaryPath = localPath + ".tmp";
        await File.WriteAllBytesAsync(temporaryPath, content, cancellationToken).ConfigureAwait(false);
        File.Move(temporaryPath, localPath, overwrite: true);

        lock (_syncLock)
        {
            _vendorsByOui = updatedVendors;
            _databasePath = localPath;
        }

        return updatedVendors.Count;
    }

    private static Dictionary<string, string> ParseRegistry(string csvText)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var reader = new StringReader(csvText);

        string? line;
        bool headerPassed = false;
        while ((line = reader.ReadLine()) is not null)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            List<string> fields = ParseCsvLine(line);
            if (!headerPassed)
            {
                headerPassed = true;
                if (fields.Any(field => field.Contains("Assignment", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
            }

            if (fields.Count < 3)
            {
                continue;
            }

            string assignment = new string(fields[1].Where(Uri.IsHexDigit).Take(6).ToArray());
            string organization = fields[2].Trim();
            if (assignment.Length == 6 && organization.Length > 0 &&
                !organization.Equals("Private", StringComparison.OrdinalIgnoreCase))
            {
                result[assignment.ToUpperInvariant()] = organization;
            }
        }

        return result;
    }

    private static List<string> ParseCsvLine(string line)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        bool insideQuotes = false;

        for (int index = 0; index < line.Length; index++)
        {
            char current = line[index];
            if (current == '"')
            {
                if (insideQuotes && index + 1 < line.Length && line[index + 1] == '"')
                {
                    field.Append('"');
                    index++;
                }
                else
                {
                    insideQuotes = !insideQuotes;
                }
            }
            else if (current == ',' && !insideQuotes)
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else
            {
                field.Append(current);
            }
        }

        fields.Add(field.ToString());
        return fields;
    }

    private static string NormalizeMac(string? macAddress)
    {
        if (string.IsNullOrWhiteSpace(macAddress))
        {
            return string.Empty;
        }

        return new string(macAddress.Where(Uri.IsHexDigit).Select(char.ToUpperInvariant).ToArray());
    }
}
