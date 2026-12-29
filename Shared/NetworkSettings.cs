using System;
using System.IO;
using System.Net;

namespace WifiHeatMap.Networking;

/// <summary>Local development configuration; environment variables override existing defaults.</summary>
internal static class NetworkSettings
{
    public static int Port
    {
        get
        {
            string? value = Environment.GetEnvironmentVariable("WIFIHEATMAP_PORT");
            if (string.IsNullOrWhiteSpace(value)) return 5000;
            return int.TryParse(value, out int port) && port is > 0 and <= 65535
                ? port : throw new InvalidOperationException("Invalid WIFIHEATMAP_PORT.");
        }
    }
    // Local-only by default. Explicitly opt in to a LAN IP or 0.0.0.0.
    public static IPAddress BindAddress
    {
        get
        {
            string? address = Environment.GetEnvironmentVariable("WIFIHEATMAP_BIND");
            if (string.IsNullOrWhiteSpace(address)) return IPAddress.Loopback;
            return IPAddress.TryParse(address, out var parsed) ? parsed :
                throw new InvalidOperationException("Invalid WIFIHEATMAP_BIND.");
        }
    }
    public static string ServerName => Environment.GetEnvironmentVariable("WIFIHEATMAP_TLS_NAME") ?? "localhost";
    public static string Host => Environment.GetEnvironmentVariable("WIFIHEATMAP_HOST") ?? "127.0.0.1";
    public static string DatabasePath => Path.GetFullPath(
        Environment.GetEnvironmentVariable("WIFIHEATMAP_DB_PATH") ?? @"C:\MyDatabase\users.db");
}
