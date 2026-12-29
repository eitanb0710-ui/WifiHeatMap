using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace WifiHeatMap1;

public static class SessionService
{
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WifiHeatMap");
    private static readonly string SessionPath = Path.Combine(Folder, "session-token.dat");
    private static string? _currentToken;
    internal static string? CurrentToken => _currentToken;

    // The old roaming AppData email file is deliberately ignored.
    public static void SaveSession(string token)
    {
        _currentToken = token;
        try
        {
            Directory.CreateDirectory(Folder);
            byte[] protectedToken = ProtectedData.Protect(Encoding.UTF8.GetBytes(token),
                null, DataProtectionScope.CurrentUser);
            string temp = SessionPath + ".tmp";
            File.WriteAllBytes(temp, protectedToken);
            File.Move(temp, SessionPath, overwrite: true);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Session persistence failed: {ex.GetType().Name}");
        }
    }

    public static string? GetSavedSession()
    {
        try
        {
            if (!File.Exists(SessionPath)) return null;
            if (new FileInfo(SessionPath).Length > 4096) return null;
            byte[] plaintext = ProtectedData.Unprotect(File.ReadAllBytes(SessionPath),
                null, DataProtectionScope.CurrentUser);
            try
            {
                string token = Encoding.UTF8.GetString(plaintext);
                return token.Length == 64 ? token : null;
            }
            finally { CryptographicOperations.ZeroMemory(plaintext); }
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static void ClearSession()
    {
        _currentToken = null;
        try { File.Delete(SessionPath); }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Session removal failed: {ex.GetType().Name}");
        }
    }

    public static async Task<bool> LogoutAsync()
    {
        string? token = _currentToken;
        // Immediately remove the local session, even if the server cannot be reached.
        ClearSession();
        if (token is null) return true;
        var result = await NetworkClient.SendAsync("LOGOUT", token);
        return result.Success;
    }
}
