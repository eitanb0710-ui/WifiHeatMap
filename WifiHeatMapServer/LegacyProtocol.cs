namespace WifiHeatMapServer;

/// <summary>Dispatches existing client commands to the authentication service.</summary>
internal sealed class LegacyProtocol
{
    private readonly AuthService _auth;

    public LegacyProtocol(AuthService auth)
    {
        _auth = auth;
    }

    public async Task<string> ProcessAsync(ProtocolMessage message)
    {
        IReadOnlyList<string> args = message.Arguments;

        switch (message.Command)
        {
            case "LOGIN":
                if (args.Count < 2) return "ERROR|MissingParameters";
                return await _auth.LoginAsync(args[0], args[1]);

            case "SIGNUP":
                if (args.Count < 3) return "ERROR|MissingParameters";
                return await _auth.SignUpAsync(args[0], args[1], args[2]);

            case "GOOGLE_AUTH":
                if (args.Count < 1) return "ERROR|MissingToken";
                return await _auth.GoogleAuthAsync(args[0]);

            default:
                return "ERROR|UnknownCommand";
        }
    }
}
