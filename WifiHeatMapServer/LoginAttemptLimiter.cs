namespace WifiHeatMapServer;

/// <summary>Thread-safe, bounded in-memory login attempt limiter.</summary>
internal sealed class LoginAttemptLimiter
{
    private sealed record Window(int Count, DateTimeOffset Ends);
    private readonly object _gate = new();
    private readonly Dictionary<string, Window> _accounts = new();
    private readonly Dictionary<string, Window> _addresses = new();
    private static readonly TimeSpan Duration = TimeSpan.FromMinutes(5);

    public bool TryBegin(string email, string address)
    {
        string key = address + "\n" + email.ToUpperInvariant();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            RemoveExpired(_accounts, now);
            RemoveExpired(_addresses, now);
            if ((_accounts.Count >= 4096 && !_accounts.ContainsKey(key)) ||
                (_addresses.Count >= 4096 && !_addresses.ContainsKey(address)))
                return false;

            _accounts.TryGetValue(key, out var account);
            _addresses.TryGetValue(address, out var ip);
            if ((account?.Count ?? 0) >= 5 || (ip?.Count ?? 0) >= 30)
                return false;

            // Reserve an attempt before password verification to prevent parallel guessing.
            _accounts[key] = new Window((account?.Count ?? 0) + 1, account?.Ends ?? now + Duration);
            _addresses[address] = new Window((ip?.Count ?? 0) + 1, ip?.Ends ?? now + Duration);
            return true;
        }
    }

    public void ResetAccount(string email, string address)
    {
        lock (_gate) _accounts.Remove(address + "\n" + email.ToUpperInvariant());
    }

    private static void RemoveExpired(Dictionary<string, Window> windows, DateTimeOffset now)
    {
        foreach (string key in windows.Where(item => item.Value.Ends <= now).Select(item => item.Key).ToArray())
            windows.Remove(key);
    }
}
