using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace NetworkTools.Services;

/// <summary>
/// Mã hóa/giải mã dữ liệu nhạy cảm cục bộ bằng Windows DPAPI (phạm vi CurrentUser).
/// Hỗ trợ đọc tương thích ngược tệp JSON văn bản thuần hiện có.
/// </summary>
public static class LocalDataProtectionService
{
    public const string CipherPrefix = "NTDPAPI1:";
    private const int CryptProtectUiForbidden = 0x1;

    private static readonly byte[] AppEntropy = Encoding.UTF8.GetBytes("NetworkTools.LocalData.v1");

    private static readonly string[] SecretKeywords =
    {
        "password", "passwd", "pwd", "mật khẩu", "mat khau",
        "api key", "apikey", "secret", "private key", "access token"
    };

    /// <summary>
    /// Mã hóa chuỗi UTF-8 bằng Windows DPAPI (chỉ tài khoản Windows hiện tại mới giải mã được).
    /// </summary>
    public static string ProtectText(string plainText)
    {
        ArgumentNullException.ThrowIfNull(plainText);
        if (!OperatingSystem.IsWindows())
        {
            return plainText;
        }

        byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
        byte[] cipherBytes = ProtectBytes(plainBytes);
        return CipherPrefix + Convert.ToBase64String(cipherBytes);
    }

    /// <summary>
    /// Giải mã nếu dữ liệu có tiền tố DPAPI; nếu là JSON văn bản thuần cũ thì giữ nguyên để tương thích ngược.
    /// </summary>
    public static string UnprotectOrPlaintext(string rawContent)
    {
        if (string.IsNullOrEmpty(rawContent) || !rawContent.StartsWith(CipherPrefix, StringComparison.Ordinal))
        {
            return rawContent;
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Chỉ hỗ trợ giải mã DPAPI trên Windows.");
        }

        string base64 = rawContent[CipherPrefix.Length..].Trim();
        byte[] cipherBytes = Convert.FromBase64String(base64);
        byte[] plainBytes = UnprotectBytes(cipherBytes);
        return Encoding.UTF8.GetString(plainBytes);
    }

    /// <summary>
    /// Trả về true nếu văn bản Ghi chú có dấu hiệu chứa mật khẩu / khóa bí mật.
    /// </summary>
    public static bool LooksLikeContainsSecret(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes))
        {
            return false;
        }

        foreach (string keyword in SecretKeywords)
        {
            if (notes.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static byte[] ProtectBytes(byte[] data)
    {
        DATA_BLOB inBlob = CreateBlob(data);
        DATA_BLOB entropyBlob = CreateBlob(AppEntropy);
        DATA_BLOB outBlob = default;
        try
        {
            if (!CryptProtectData(ref inBlob, null, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob))
            {
                throw new CryptographicException(Marshal.GetLastWin32Error());
            }

            byte[] result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            FreeBlob(inBlob);
            FreeBlob(entropyBlob);
            if (outBlob.pbData != IntPtr.Zero)
            {
                LocalFree(outBlob.pbData);
            }
        }
    }

    private static byte[] UnprotectBytes(byte[] data)
    {
        DATA_BLOB inBlob = CreateBlob(data);
        DATA_BLOB entropyBlob = CreateBlob(AppEntropy);
        DATA_BLOB outBlob = default;
        try
        {
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob))
            {
                throw new CryptographicException(Marshal.GetLastWin32Error());
            }

            byte[] result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            FreeBlob(inBlob);
            FreeBlob(entropyBlob);
            if (outBlob.pbData != IntPtr.Zero)
            {
                LocalFree(outBlob.pbData);
            }
        }
    }

    private static DATA_BLOB CreateBlob(byte[] bytes)
    {
        IntPtr ptr = Marshal.AllocHGlobal(bytes.Length);
        if (bytes.Length > 0)
        {
            Marshal.Copy(bytes, 0, ptr, bytes.Length);
        }

        return new DATA_BLOB { cbData = bytes.Length, pbData = ptr };
    }

    private static void FreeBlob(DATA_BLOB blob)
    {
        if (blob.pbData != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(blob.pbData);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        ref DATA_BLOB pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        IntPtr ppszDataDescr,
        ref DATA_BLOB pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
