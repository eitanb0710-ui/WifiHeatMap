using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using WifiHeatMap.Networking;

namespace WifiHeatMapServer;

/// <summary>Handles one bounded JSON request per connection.</summary>
internal sealed class ClientHandler
{
    private readonly LegacyProtocol _protocol;
    private readonly X509Certificate2 _certificate;

    public ClientHandler(LegacyProtocol protocol, X509Certificate2 certificate)
    {
        _protocol = protocol;
        _certificate = certificate;
    }

    public async Task HandleAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using (client)
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            try
            {
                using NetworkStream networkStream = client.GetStream();
                using var stream = new SslStream(networkStream, leaveInnerStreamOpen: false);
                await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = _certificate,
                    EnabledSslProtocols = TlsConfiguration.AllowedProtocols,
                    ClientCertificateRequired = false,
                    CertificateRevocationCheckMode = X509RevocationMode.NoCheck
                }, deadline.Token);
                Console.WriteLine($"[TLS] Secure connection established: {stream.SslProtocol}");
                ProtocolRequest request = await FrameCodec.ReadAsync<ProtocolRequest>(stream, deadline.Token);
                string command = request.Command is "LOGIN" or "SIGNUP" or "GOOGLE_AUTH"
                    ? request.Command : "UNKNOWN";
                Console.WriteLine($"[Socket Received] {command}");

                ProtocolResponse response = await _protocol.ProcessAsync(request);
                await FrameCodec.WriteAsync(stream, response, deadline.Token);
                Console.WriteLine($"[Socket Sent] {(response.Success ? "OK" : "ERROR")}");
            }
            catch (AuthenticationException)
            {
                Console.WriteLine("[TLS] Handshake rejected");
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
