using System.Net.Sockets;
using System.Text.Json;
using WifiHeatMap.Networking;

namespace WifiHeatMapServer;

/// <summary>Handles one bounded JSON request per connection.</summary>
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
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            try
            {
                using NetworkStream stream = client.GetStream();
                ProtocolRequest request = await FrameCodec.ReadAsync<ProtocolRequest>(stream, deadline.Token);
                string command = request.Command is "LOGIN" or "SIGNUP" or "GOOGLE_AUTH"
                    ? request.Command : "UNKNOWN";
                Console.WriteLine($"[Socket Received] {command}");

                ProtocolResponse response = await _protocol.ProcessAsync(request);
                await FrameCodec.WriteAsync(stream, response, deadline.Token);
                Console.WriteLine($"[Socket Sent] {(response.Success ? "OK" : "ERROR")}");
            }
            catch (OperationCanceledException)
            {
                if (!cancellationToken.IsCancellationRequested)
                    Console.WriteLine("[Socket Timeout]");
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException or EndOfStreamException)
            {
                Console.WriteLine("[Socket Rejected] Invalid or incomplete frame");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Socket Error] {ex.GetType().Name}");
            }
        }
    }
}
