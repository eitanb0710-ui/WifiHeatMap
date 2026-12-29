using System.Net.Sockets;
using System.Net;
using System.Security.Cryptography;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using WifiHeatMap.Networking;

namespace WifiHeatMapServer;

/// <summary>Handles one bounded JSON request per connection.</summary>
internal sealed class ClientHandler
{
    private readonly RequestRouter _protocol;
    private readonly X509Certificate2 _certificate;
    private readonly ProjectProtocol _projects;

    public ClientHandler(RequestRouter protocol, X509Certificate2 certificate, ProjectProtocol projects)
    {
        _protocol = protocol;
        _certificate = certificate;
        _projects = projects;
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
                // A fresh challenge binds each request to this particular TLS connection.
                string nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                await FrameCodec.WriteAsync(stream, new ProtocolChallenge(nonce), deadline.Token);
                ProtocolRequest request = await FrameCodec.ReadAsync<ProtocolRequest>(stream, deadline.Token);
                if (!string.Equals(request.Nonce, nonce, StringComparison.Ordinal))
                {
                    await FrameCodec.WriteAsync(stream, new ProtocolResponse(false, "InvalidNonce"), deadline.Token);
                    return;
                }
                string command = (request.Command is "LOGIN" or "SIGNUP" or "GOOGLE_AUTH" or "VERIFY_SESSION" or "LOGOUT" or "GET_ACCOUNT" or "UPDATE_PROFILE" or "CHANGE_PASSWORD" or "DELETE_ACCOUNT" || ProjectProtocol.IsProjectCommand(request.Command))
                    ? request.Command : "UNKNOWN";
                Console.WriteLine($"[Socket Received] {command}");

                string address = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "unknown";
                if (ProjectProtocol.IsProjectCommand(request.Command))
                {
                    bool success = await _projects.HandleAsync(stream, request, deadline.Token);
                    Console.WriteLine($"[Socket Sent] {(success ? "OK" : "ERROR")}");
                    return;
                }
                ProtocolResponse response = await _protocol.ProcessAsync(request, address);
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
