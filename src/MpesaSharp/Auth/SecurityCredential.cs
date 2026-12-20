using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace MpesaSharp.Auth;

/// <summary>Encrypts an initiator password the way Daraja expects: RSA with PKCS#1 v1.5 padding, then base64.</summary>
public static class SecurityCredential
{
    /// <summary>
    /// Encrypts <paramref name="initiatorPassword"/> with the bundled certificate for <paramref name="environment"/>,
    /// or with the certificate at <paramref name="certificatePath"/>.
    /// </summary>
    /// <remarks>
    /// Safaricom's published certificates are past their expiry dates. That has no effect here, because only
    /// the public key inside them is used.
    /// </remarks>
    public static string Encrypt(string initiatorPassword, MpesaEnvironment environment, string? certificatePath = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(initiatorPassword);

        using var certificate = Load(environment, certificatePath);
        using var key = certificate.GetRSAPublicKey()
            ?? throw new MpesaConfigurationException("The Safaricom certificate does not contain an RSA public key.");

        return Convert.ToBase64String(key.Encrypt(Encoding.UTF8.GetBytes(initiatorPassword), RSAEncryptionPadding.Pkcs1));
    }

    private static X509Certificate2 Load(MpesaEnvironment environment, string? path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path))
                return X509CertificateLoader.LoadCertificateFromFile(path);

            var name = environment is MpesaEnvironment.Production ? "MpesaSharp.production.cer" : "MpesaSharp.sandbox.cer";
            using var stream = typeof(SecurityCredential).Assembly.GetManifestResourceStream(name)!;
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return X509CertificateLoader.LoadCertificate(buffer.ToArray());
        }
        catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException)
        {
            throw new MpesaConfigurationException($"Could not load the Safaricom certificate{(path is null ? "" : $" at '{path}'")}: {e.Message}", e);
        }
    }
}
