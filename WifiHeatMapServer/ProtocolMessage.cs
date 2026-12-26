namespace WifiHeatMapServer;

/// <summary>Represents a request in the current CMD|arg|arg wire protocol.</summary>
internal sealed class ProtocolMessage
{
    public string Command { get; }
    public IReadOnlyList<string> Arguments { get; }

    private ProtocolMessage(string command, string[] arguments)
    {
        Command = command;
        Arguments = Array.AsReadOnly(arguments);
    }

    public static ProtocolMessage Parse(string request)
    {
        string[] parts = request.Split('|');
        return new ProtocolMessage(parts[0], parts[1..]);
    }
}
