using Google.Apis.Auth;
using WifiHeatMap.Networking;
using System.Text;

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
        if (name.Length > 200 || email.Length > 254 || password.Length < 8 ||
            Encoding.UTF8.GetByteCount(password) > 72)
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
        if (email.Length > 254 || Encoding.UTF8.GetByteCount(password) > 72)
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
}
