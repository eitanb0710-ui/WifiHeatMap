using WifiHeatMap.Networking;

namespace WifiHeatMapServer;

/// <summary>Routes validated JSON requests to authentication services.</summary>
internal sealed class LegacyProtocol
{
    private readonly AuthService _auth;
    public LegacyProtocol(AuthService auth) => _auth = auth;

    public async Task<ProtocolResponse> ProcessAsync(ProtocolRequest request)
    {
        string[]? args = request.Arguments;
        if (args is null || args.Any(string.IsNullOrWhiteSpace))
            return new ProtocolResponse(false, "MissingParameters");

        string result;
        switch (request.Command)
        {
            case "LOGIN":
                if (args.Length != 2) return new ProtocolResponse(false, "MissingParameters");
                result = await _auth.LoginAsync(args[0], args[1]);
                break;
            case "SIGNUP":
                if (args.Length != 3) return new ProtocolResponse(false, "MissingParameters");
                result = await _auth.SignUpAsync(args[0], args[1], args[2]);
                break;
            case "GOOGLE_AUTH":
                if (args.Length != 1) return new ProtocolResponse(false, "MissingToken");
                result = await _auth.GoogleAuthAsync(args[0]);
                break;
            default:
                return new ProtocolResponse(false, "UnknownCommand");
        }

        // Authentication service still uses its existing internal result codes.
        return result == "OK"
            ? new ProtocolResponse(true, "OK")
            : new ProtocolResponse(false, result.StartsWith("ERROR|", StringComparison.Ordinal)
                ? result[6..] : "ServerError");
    }
}
