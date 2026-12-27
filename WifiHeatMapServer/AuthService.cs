using Google.Apis.Auth;

namespace WifiHeatMapServer;

/// <summary>Applies password authentication and Google identity validation rules.</summary>
internal sealed class AuthService
{
    private readonly UserRepository _users;
    private readonly string _googleClientId;

    public AuthService(UserRepository users, string googleClientId)
    {
        _users = users;
        _googleClientId = googleClientId;
    }

    public async Task<string> SignUpAsync(string name, string email, string password)
    {
        try
        {
            if (await _users.GetPasswordHashAsync(email) is not null)
                return "ERROR|EmailAlreadyExists";

            string hash = BCrypt.Net.BCrypt.HashPassword(password);
            bool created = await _users.TryCreateAsync(name, email, hash);
            return created ? "OK" : "ERROR|EmailAlreadyExists";
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[SignUp Error] {ex.GetType().Name}");
            return "ERROR|DatabaseError";
        }
    }

    public async Task<string> LoginAsync(string email, string password)
    {
        try
        {
            string? hash = await _users.GetPasswordHashAsync(email);
            if (hash is null) return "ERROR|InvalidCredentials";
            if (hash == UserRepository.GoogleAccountMarker) return "ERROR|UseGoogleAuth";

            return BCrypt.Net.BCrypt.Verify(password, hash)
                ? "OK"
                : "ERROR|InvalidCredentials";
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Login Error] {ex.GetType().Name}");
            return "ERROR|DatabaseError";
        }
    }

    public async Task<string> GoogleAuthAsync(string idToken)
    {
        try
        {
            var settings = new GoogleJsonWebSignature.ValidationSettings
            {
                Audience = new[] { _googleClientId }
            };

            var payload = await GoogleJsonWebSignature.ValidateAsync(idToken, settings);
            if (string.IsNullOrWhiteSpace(payload.Email) || payload.EmailVerified != true)
                return "ERROR|InvalidGoogleToken";

            await _users.TryCreateAsync(payload.Name ?? "Google User", payload.Email,
                UserRepository.GoogleAccountMarker);

            return "OK";
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Google Auth Error] {ex.GetType().Name}");
            return "ERROR|InvalidGoogleToken";
        }
    }
}
