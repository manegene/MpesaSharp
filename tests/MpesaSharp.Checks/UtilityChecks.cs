using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using MpesaSharp.Auth;

namespace MpesaSharp.Checks;

internal static class UtilityChecks
{
    public static (string, Func<Task>)[] All =>
    [
        ("Phone numbers are normalized", PhoneNumbers),
        ("Bundled certificates work", BundledCertificates),
        ("A credential decrypts with the matching private key", CredentialRoundTrip),
    ];

    private static async Task PhoneNumbers()
    {
        foreach (var good in new[] { "0712345678", "712345678", "254712345678", "+254 712-345-678", " (0712) 345.678 " })
            Expect.Same("254712345678", MpesaPhoneNumber.Normalize(good));
        Expect.Same("254110123456", MpesaPhoneNumber.Normalize("0110123456"));

        foreach (var bad in new[] { null, "", "071234567", "07123456789", "0212345678", "255712345678", "2547123456789", "07123A5678", "07+12345678" })
            await Expect.Throws<MpesaValidationException>(() => { MpesaPhoneNumber.Normalize(bad); });
    }

    private static Task BundledCertificates()
    {
        foreach (var environment in Enum.GetValues<MpesaEnvironment>())
            Expect.Same(256, Convert.FromBase64String(SecurityCredential.Encrypt("Safaricom999!*!", environment)).Length);
        return Task.CompletedTask;
    }

    private static async Task CredentialRoundTrip()
    {
        using var key = RSA.Create(2048);
        using var certificate = new CertificateRequest("CN=test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddYears(-2), DateTimeOffset.UtcNow.AddYears(-1)); // expired, like Safaricom's
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, certificate.ExportCertificatePem());
            var credential = SecurityCredential.Encrypt("pässword", MpesaEnvironment.Sandbox, path);
            Expect.Same("pässword", Encoding.UTF8.GetString(key.Decrypt(Convert.FromBase64String(credential), RSAEncryptionPadding.Pkcs1)));
        }
        finally
        {
            File.Delete(path);
        }

        await Expect.Throws<MpesaConfigurationException>(() => { SecurityCredential.Encrypt("x", MpesaEnvironment.Sandbox, "/no/such/file.cer"); });
    }
}
