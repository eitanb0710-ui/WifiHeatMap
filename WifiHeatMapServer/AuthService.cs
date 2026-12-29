using Google.Apis.Auth;
using WifiHeatMap.Networking;
using System.Text;
using System.Net.Mail;

namespace WifiHeatMapServer;

internal sealed class AuthService
{
    private readonly UserRepository _users;
    private readonly SessionRepository _sessions;
    private readonly LoginAttemptLimiter _attempts;
    private readonly string _googleClientId;

    public AuthService(UserRepository users, SessionRepository sessions, LoginAttemptLimiter attempts, string googleClientId)
    {
        _users = users;
        _sessions = sessions;
        _attempts = attempts;
        _googleClientId = googleClientId;
    }

    private static ProtocolResponse Error(string code) => new(false, code);
    private static ProtocolResponse Ok(string? token = null) => new(true, "OK", token);

    public async Task<ProtocolResponse> SignUpAsync(string name, string email, string password)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200 || !IsEmail(email) || !IsPassword(password))
            return Error("InvalidRegistration");

        try
        {
            if (await _users.GetPasswordHashAsync(email) is not null)
                return Error("EmailAlreadyExists");

            string hash = BCrypt.Net.BCrypt.HashPassword(password);
            return await _users.TryCreateAsync(name, email, hash)
                ? Ok() : Error("EmailAlreadyExists");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[SignUp Error] {ex.GetType().Name}");
            return Error("DatabaseError");
        }
    }

    public async Task<ProtocolResponse> LoginAsync(string email, string password, string address)
    {
        if (!IsEmail(email) || Encoding.UTF8.GetByteCount(password) > 72)
            return Error("InvalidCredentials");
        if (!_attempts.TryBegin(email, address))
            return Error("Locked");

        try
        {
            string? hash = await _users.GetPasswordHashAsync(email);
            if (hash == UserRepository.GoogleAccountMarker) return Error("UseGoogleAuth");

            if (hash is null || !BCrypt.Net.BCrypt.Verify(password, hash))
            {
                await Task.Delay(1000);
                return Error("InvalidCredentials");
            }

            string token = await _sessions.IssueAsync(email);
            _attempts.ResetAccount(email, address);
            return Ok(token);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Login Error] {ex.GetType().Name}");
            return Error("DatabaseError");
        }
    }

    public async Task<ProtocolResponse> GoogleAuthAsync(string idToken)
    {
        try
        {
            var settings = new GoogleJsonWebSignature.ValidationSettings { Audience = new[] { _googleClientId } };
            var payload = await GoogleJsonWebSignature.ValidateAsync(idToken, settings);
            if (string.IsNullOrWhiteSpace(payload.Email) || payload.EmailVerified != true)
                return Error("InvalidGoogleToken");

            // Keep a validated token digest past its expiration window (including clock skew).
            if (!await _sessions.TryConsumeGoogleTokenAsync(idToken,
                (payload.ExpirationTimeSeconds is long expiry ? expiry : DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds()) + 300))
                return Error("GoogleTokenReused");

            // Avoid silently linking a Google identity to an existing password account.
            await _users.TryCreateAsync(payload.Name ?? "Google User", payload.Email, UserRepository.GoogleAccountMarker);
            if (await _users.GetPasswordHashAsync(payload.Email) != UserRepository.GoogleAccountMarker)
                return Error("UsePasswordLogin");

            return Ok(await _sessions.IssueAsync(payload.Email));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Google Auth Error] {ex.GetType().Name}");
            return Error("InvalidGoogleToken");
        }
    }
    private static bool IsEmail(string email) =>
        email.Length <= 254 && MailAddress.TryCreate(email, out var parsed) &&
        string.Equals(parsed.Address, email, StringComparison.Ordinal) &&
        parsed.Host.Contains('.');
    private static bool IsPassword(string password) =>
        password.Length >= 8 && Encoding.UTF8.GetByteCount(password) <= 72;

    public async Task<ProtocolResponse> AccountAsync(string command, string[] args, string address)
    {
        long? id = await _sessions.GetUserIdAsync(args[0]);
        if (id is null) return Error("InvalidSession");
        var account = await _users.GetAccountAsync(id.Value);
        if (account is null) return Error("InvalidSession");
        var (name, email, hash) = account.Value;
        bool google = hash == UserRepository.GoogleAccountMarker;
        if (command == "GET_ACCOUNT")
            return new(true, "OK", AccountName: name, AccountEmail: email, GoogleAccount: google);
        if (command == "UPDATE_PROFILE")
            return args[1].Trim().Length is > 0 and <= 200 &&
                await _users.UpdateNameAsync(id.Value, args[1].Trim()) ? Ok() : Error("InvalidProfile");

        if (command == "CHANGE_PASSWORD" && google) return Error("UseGoogleAuth");
        if (google)
        {
            // A destructive action for a federated account requires a fresh Google assertion.
            try
            {
                var payload = await GoogleJsonWebSignature.ValidateAsync(args[1],
                    new GoogleJsonWebSignature.ValidationSettings { Audience = new[] { _googleClientId } });
                if (payload.EmailVerified != true || !string.Equals(payload.Email, email, StringComparison.OrdinalIgnoreCase) ||
                    !await _sessions.TryConsumeGoogleTokenAsync(args[1],
                        (payload.ExpirationTimeSeconds is long expiry ? expiry : DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds()) + 300))
                    return Error("InvalidGoogleToken");
            }
            catch { return Error("InvalidGoogleToken"); }
        }
        else
        {
            if (!_attempts.TryBegin(email, address)) return Error("Locked");
            if (Encoding.UTF8.GetByteCount(args[1]) > 72 || !BCrypt.Net.BCrypt.Verify(args[1], hash))
            {
                await Task.Delay(1000);
                return Error("InvalidCredentials");
            }
            _attempts.ResetAccount(email, address);
        }
        // Check the session again after reauthentication.
        if (await _sessions.GetUserIdAsync(args[0]) != id) return Error("InvalidSession");
        if (command == "CHANGE_PASSWORD")
        {
            if (!IsPassword(args[2])) return Error("InvalidRegistration");
            return await _users.UpdatePasswordAsync(id.Value, hash, BCrypt.Net.BCrypt.HashPassword(args[2]))
                ? Ok() : Error("AccountChanged");
        }
        return await _users.DeleteUserAsync(id.Value, hash) ? Ok() : Error("AccountChanged");
    }
}
