using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Calldown.Launcher.Server;

// The client doesn't verify RIN's certificate (Calldown's PLAN.md, "TLS"), so a self-signed one that nothing trusts is enough
public static class RinCertificate
{
    public static string Path => System.IO.Path.Combine(Paths.CertsDir, "rin.pfx");

    public static string Ensure(LauncherSettings settings)
    {
        var password = settings.Secret(s => s.CertificatePassword, (s, v) => s.CertificatePassword = v);

        if (File.Exists(Path))
        {
            try
            {
                using var existing = X509CertificateLoader.LoadPkcs12FromFile(Path, password);
                if (existing.NotAfter > DateTime.Now.AddDays(30))
                {
                    return password;
                }
            }
            catch (CryptographicException)
            {
                // Made with a password that's lost, so it's made again
            }
        }

        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        names.AddIpAddress(IPAddress.IPv6Loopback);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false)
        );
        request.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false)
        );

        using var certificate = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(5));
        Directory.CreateDirectory(Paths.CertsDir);
        File.WriteAllBytes(Path, certificate.Export(X509ContentType.Pfx, password));
        return password;
    }
}
