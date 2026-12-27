using System.Net;
using System.Net.Sockets;

namespace WifiHeatMapServer;

/// <summary>Accepts concurrent TCP client connections and manages the listener lifetime.</summary>
internal sealed class TcpServer
{
    private readonly TcpListener _listener;
    private readonly ClientHandler _clientHandler;

    public TcpServer(IPAddress address, int port, ClientHandler clientHandler)
    {
        _listener = new TcpListener(address, port);
        _clientHandler = clientHandler;
    }

    /// <summary>Accepts connections until cancellation and delegates each client to its handler.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        _listener.Start();
        Console.WriteLine($"[Server Started] Listening on {_listener.LocalEndpoint}.");

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    TcpClient client = await _listener.AcceptTcpClientAsync(cancellationToken);
                    // Each successful accept transfers ownership of the socket to the handler.
                    _ = Task.Run(() => _clientHandler.HandleAsync(client, cancellationToken));
                }
                catch (SocketException ex) when (!cancellationToken.IsCancellationRequested)
                {
                    Console.Error.WriteLine($"[Accept Error] {ex.SocketErrorCode}");
                    await Task.Delay(250, cancellationToken);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal server shutdown.
        }
        finally
        {
            _listener.Stop();
            Console.WriteLine("[Server Stopped]");
        }
    }
}
