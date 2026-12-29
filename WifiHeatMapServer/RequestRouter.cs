using WifiHeatMap.Networking;

namespace WifiHeatMapServer;

internal sealed class RequestRouter
{
    private readonly AuthService _auth;
    private readonly SessionRepository _sessions;
    public RequestRouter(AuthService auth, SessionRepository sessions)
    {
        _auth = auth;
        _sessions = sessions;
    }

    public async Task<ProtocolResponse> ProcessAsync(ProtocolRequest request, string address)
    {
        string[]? args = request.Arguments;
        if (args is null || args.Any(string.IsNullOrWhiteSpace))
            return new(false, "MissingParameters");

        switch (request.Command)
        {
            case "GET_ACCOUNT":
            case "UPDATE_PROFILE":
            case "CHANGE_PASSWORD":
            case "DELETE_ACCOUNT":
                int expected = request.Command == "GET_ACCOUNT" ? 1 : request.Command == "CHANGE_PASSWORD" ? 3 : 2;
                if (args.Length != expected) return new(false, "MissingParameters");
                return await _auth.AccountAsync(request.Command, args, address);
            case "LOGIN":
                if (args.Length != 2) return new(false, "MissingParameters");
                return await _auth.LoginAsync(args[0], args[1], address);
            case "SIGNUP":
                if (args.Length != 3) return new(false, "MissingParameters");
                return await _auth.SignUpAsync(args[0], args[1], args[2]);
            case "GOOGLE_AUTH":
                if (args.Length != 1) return new(false, "MissingToken");
                return await _auth.GoogleAuthAsync(args[0]);
            case "VERIFY_SESSION":
                if (args.Length != 1) return new(false, "MissingToken");
                return await _sessions.GetUserIdAsync(args[0]) is not null
                    ? new(true, "OK") : new(false, "InvalidSession");
            case "LOGOUT":
                if (args.Length != 1) return new(false, "MissingToken");
                await _sessions.RevokeAsync(args[0]);
                return new(true, "OK");
            default:
                return new(false, "UnknownCommand");
        }
    }
}
