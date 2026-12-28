using System.Security.Cryptography;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NetworkTools.Services;

namespace NetworkTools.Tests;

[TestClass]
public sealed class LocalDataProtectionTests
{
    [TestMethod]
    public void ProtectAndUnprotect_RoundTripsUtf8Text()
    {
        const string original = "[{\"Hostname\":\"KTD-PC001\",\"Notes\":\"Tủ mạng tầng 2\"}]";
        string protectedText = LocalDataProtectionService.ProtectText(original);

        Assert.IsTrue(protectedText.StartsWith(LocalDataProtectionService.CipherPrefix));
        Assert.IsFalse(protectedText.Contains("KTD-PC001"));

        string restored = LocalDataProtectionService.UnprotectOrPlaintext(protectedText);
        Assert.AreEqual(original, restored);
    }

    [TestMethod]
    public void UnprotectOrPlaintext_PassesThroughLegacyPlaintextJson()
    {
        const string legacyJson = "[{\"IpAddress\":\"192.168.110.10\"}]";
        Assert.AreEqual(legacyJson, LocalDataProtectionService.UnprotectOrPlaintext(legacyJson));
    }

    [TestMethod]
    public void UnprotectOrPlaintext_ThrowsOnCorruptedCiphertext()
    {
        Assert.ThrowsExactly<CryptographicException>(() =>
            LocalDataProtectionService.UnprotectOrPlaintext(LocalDataProtectionService.CipherPrefix + "AAAA"));
    }

    [TestMethod]
    public void LooksLikeContainsSecret_DetectsCommonKeywords()
    {
        Assert.IsTrue(LocalDataProtectionService.LooksLikeContainsSecret("admin password: 123"));
        Assert.IsTrue(LocalDataProtectionService.LooksLikeContainsSecret("Mật khẩu wifi tầng 1"));
        Assert.IsTrue(LocalDataProtectionService.LooksLikeContainsSecret("api key test"));
        Assert.IsFalse(LocalDataProtectionService.LooksLikeContainsSecret("Máy in phòng kế toán"));
        Assert.IsFalse(LocalDataProtectionService.LooksLikeContainsSecret(null));
    }
}
