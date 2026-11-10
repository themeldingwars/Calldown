using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Calldown.Launcher.Server;

/// <summary>
/// RIN's certificate for localhost. The client's WinHTTP rejects an issuer Windows doesn't trust, so it goes into the
/// user's trusted roots, which Windows confirms once with a dialog.
/// </summary>
public static class RinCertificate
{
    private const string FriendlyName = "Calldown RIN (localhost)";

    public static string Path => System.IO.Path.Combine(Paths.CertsDir, "rin.pfx");

    /// <summary>
    /// Returns the PFX password. Throws when the user declines to trust the certificate.
    /// </summary>
    public static string Ensure(LauncherSettings settings)
    {
        var password = settings.Secret(s => s.CertificatePassword, (s, v) => s.CertificatePassword = v);

        using var certificate = LoadCurrent(password) ?? Create(password);
        Trust(certificate);
        return password;
    }

    /// <summary>
    /// Takes the certificate out of the trusted roots again, for "Restore client".
    /// </summary>
    public static void Untrust()
    {
        using var root = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
        root.Open(OpenFlags.ReadWrite);
        foreach (var old in root.Certificates.Where(c => c.FriendlyName == FriendlyName).ToList())
        {
            root.Remove(old);
        }
    }

    private static X509Certificate2? LoadCurrent(string password)
    {
        if (!File.Exists(Path))
        {
            return null;
        }

        try
        {
            var existing = X509CertificateLoader.LoadPkcs12FromFile(Path, password);
            if (existing.NotAfter > DateTime.Now.AddDays(30))
            {
                return existing;
            }

            existing.Dispose();
        }
        catch (CryptographicException)
        {
            // Made with a password that's lost, so it's made again
        }

        return null;
    }

    private static X509Certificate2 Create(string password)
    {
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
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));

        var certificate = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(5));
        Directory.CreateDirectory(Paths.CertsDir);
        File.WriteAllBytes(Path, certificate.Export(X509ContentType.Pfx, password));
        return certificate;
    }

    private static void Trust(X509Certificate2 certificate)
    {
        using var root = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
        root.Open(OpenFlags.ReadWrite);
        if (root.Certificates.Any(c => c.Thumbprint == certificate.Thumbprint))
        {
            return;
        }

        // A certificate from an earlier start that got replaced
        foreach (var old in root.Certificates.Where(c => c.FriendlyName == FriendlyName).ToList())
        {
            root.Remove(old);
        }

        // Only the public part goes into the store, the friendly name finds it again for Untrust
        using var publicOnly = X509CertificateLoader.LoadCertificate(certificate.Export(X509ContentType.Cert));
        publicOnly.FriendlyName = FriendlyName;
        root.Add(publicOnly);
    }
}
