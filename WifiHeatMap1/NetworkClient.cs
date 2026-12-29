using System;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;
using WifiHeatMap.Networking;

namespace WifiHeatMap1;

internal static class NetworkClient
{
    public static async Task<ProtocolResponse> SendAsync(string command, params string[] arguments) =>
        (await ExchangeAsync(command, arguments, null)).Response;

    internal static async Task<(ProtocolResponse Response, string? Json)> ExchangeAsync(string command, string[] arguments, string? uploadJson)
    {
        try
        {
            byte[] trustedPin = TlsConfiguration.ReadTrustedPin();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var client = new TcpClient();
            await client.ConnectAsync(NetworkSettings.Host, NetworkSettings.Port, timeout.Token);

            using NetworkStream networkStream = client.GetStream();
            using var stream = new SslStream(networkStream, leaveInnerStreamOpen: false);
            await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = TlsConfiguration.ServerName,
                EnabledSslProtocols = TlsConfiguration.AllowedProtocols,
                CertificateRevocationCheckMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck,
                RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
                    TlsConfiguration.ValidateServerCertificate(certificate, errors, trustedPin)
            }, timeout.Token);

            // No application data is sent until the server proves its identity.
            ProtocolChallenge challenge = await FrameCodec.ReadAsync<ProtocolChallenge>(stream, timeout.Token);
            if (string.IsNullOrWhiteSpace(challenge.Nonce) || challenge.Nonce.Length != 64)
                return (new ProtocolResponse(false, "InvalidNonce"), null);
            await FrameCodec.WriteAsync(stream, new ProtocolRequest(command, arguments, challenge.Nonce), timeout.Token);
            ProtocolResponse response = await FrameCodec.ReadAsync<ProtocolResponse>(stream, timeout.Token);
            if (response.Success && response.Code == "Ready" && uploadJson is not null)
            {
                await FrameCodec.WriteProjectAsync(stream, uploadJson, timeout.Token);
                response = await FrameCodec.ReadAsync<ProtocolResponse>(stream, timeout.Token);
            }
            if (response.Success && command == "LOAD_PROJECT")
                return (response, await FrameCodec.ReadProjectAsync(stream, timeout.Token));
            return (response, null);
        }
        catch (OperationCanceledException)
        {
            return (new ProtocolResponse(false, "Timeout"), null);
        }
        catch (TlsConfigurationException)
        {
            return (new ProtocolResponse(false, "TlsSetupRequired"), null);
        }
        catch (AuthenticationException)
        {
            return (new ProtocolResponse(false, "TlsAuthenticationFailed"), null);
        }
        catch (Exception)
        {
            return (new ProtocolResponse(false, "ConnectionFailed"), null);
        }
    }


}
