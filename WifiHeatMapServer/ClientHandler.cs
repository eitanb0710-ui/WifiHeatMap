using System.Net.Sockets;

namespace WifiHeatMapServer;

/// <summary>Owns a client connection and exchanges one request and response using the existing protocol.</summary>
internal sealed class ClientHandler
{
    private readonly LegacyProtocol _protocol;

    public ClientHandler(LegacyProtocol protocol)
    {
        _protocol = protocol;
    }

    public async Task HandleAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using (client)
        {
            try
            {
                using NetworkStream stream = client.GetStream();
                using var reader = new StreamReader(stream);
                using var writer = new StreamWriter(stream) { AutoFlush = true };

                string? request = await reader.ReadLineAsync(cancellationToken);
                if (string.IsNullOrEmpty(request))
                    return;

                ProtocolMessage message = ProtocolMessage.Parse(request);

                // Never log request bodies, credentials, Google tokens or response payloads.
                string command = message.Command is "LOGIN" or "SIGNUP" or "GOOGLE_AUTH"
                    ? message.Command
                    : "UNKNOWN";
                Console.WriteLine($"[Socket Received] {command}");

                string response = await _protocol.ProcessAsync(message);
                await writer.WriteLineAsync(response.AsMemory(), cancellationToken);
                Console.WriteLine($"[Socket Sent] {(response == "OK" ? "OK" : "ERROR")}");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The server is shutting down.
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Socket Error] {ex.GetType().Name}");
            }
        }
    }
}
