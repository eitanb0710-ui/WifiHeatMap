using System;
using System.IO;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace WifiHeatMap.Networking;

internal sealed class TlsConfigurationException : Exception
{
    public TlsConfigurationException(string message) : base(message) { }
}

/// <summary>Loads a locally provisioned trust pin and verifies the exact server certificate.</summary>
internal static class TlsConfiguration
{
    public static string ServerName => NetworkSettings.ServerName;
    public const SslProtocols AllowedProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;

    private static string PinPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WifiHeatMap", "tls", "server-pin.txt");

    public static byte[] ReadTrustedPin()
    {
        if (!File.Exists(PinPath))
            throw new TlsConfigurationException("Run scripts/setup-local-tls.ps1 before starting the application.");
        try
        {
            byte[] pin = Convert.FromHexString(File.ReadAllText(PinPath).Trim());
            if (pin.Length == 32) return pin;
        }
        catch (FormatException) { }
        throw new TlsConfigurationException("Invalid SHA-256 certificate pin. Check TLS setup.");
    }

    public static X509Certificate2 LoadServerCertificate()
    {
        byte[] trustedPin = ReadTrustedPin();
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly);

        foreach (X509Certificate2 certificate in store.Certificates)
        {
            if (certificate.HasPrivateKey && IsCurrent(certificate)
                && MatchesPin(certificate, trustedPin))
                return certificate;
            certificate.Dispose();
        }
        throw new TlsConfigurationException("Pinned server certificate is missing or expired. Run setup-local-tls.ps1.");
    }

    public static bool ValidateServerCertificate(X509Certificate? certificate,
        SslPolicyErrors errors, byte[] trustedPin)
    {
        if (certificate is null) return false;
        // Only chain errors are permitted for our explicitly pinned self-signed cert.
        // Missing certificates and hostname mismatches are never accepted.
        if ((errors & ~SslPolicyErrors.RemoteCertificateChainErrors) != SslPolicyErrors.None)
            return false;

        using var presented = new X509Certificate2(certificate);
        return IsCurrent(presented) && MatchesPin(presented, trustedPin);
    }

    private static bool IsCurrent(X509Certificate2 certificate) =>
        DateTime.UtcNow >= certificate.NotBefore.ToUniversalTime()
        && DateTime.UtcNow <= certificate.NotAfter.ToUniversalTime();

    private static bool MatchesPin(X509Certificate certificate, byte[] trustedPin) =>
        CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(certificate.GetRawCertData()), trustedPin);
}
