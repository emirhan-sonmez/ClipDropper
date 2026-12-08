using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using ClipDropper.Core.Protocol;

namespace ClipDropper.App.Platform;

internal static class CertificateProvider
{
    private static readonly TimeSpan Validity = TimeSpan.FromDays(3650);

    public static X509Certificate2 LoadOrCreate(AppSettings settings, byte[] pcId)
    {
        var stored = settings.ProtectedCertificate;
        if (stored is not null)
        {
            try
            {
                var certificate = Load(stored);
                if (certificate.HasPrivateKey && certificate.NotAfter > DateTime.Now.AddDays(30))
                {
                    return certificate;
                }
                certificate.Dispose();
            }
            catch (CryptographicException exception)
            {
                AppLog.Instance.Warn("Stored TLS certificate is unusable, creating a new one", exception);
            }
        }
        var pfx = Create(pcId);
        settings.ProtectedCertificate = pfx;
        return Load(pfx);
    }

    public static byte[] Fingerprint(X509Certificate2 certificate) => SHA256.HashData(certificate.RawData);

    private static X509Certificate2 Load(byte[] pfx) =>
        X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet);

    private static byte[] Create(byte[] pcId)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN=ClipDropper {Hex.Encode(pcId)}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        var now = DateTimeOffset.UtcNow;
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now + Validity);
        return certificate.Export(X509ContentType.Pkcs12);
    }
}
