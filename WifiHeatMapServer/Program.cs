using System.Net;
using WifiHeatMap.Networking;

namespace WifiHeatMapServer;

internal static class Program
{
    private const int Port = 5000;
    private const string DbPath = @"C:\MyDatabase\users.db";
    private const string GoogleClientId = "493364826582-rtolus8ijpt1fv36f36lp7j3qeqe6cna.apps.googleusercontent.com";

    // Composition root: construct the services and start the server.
    static async Task Main(string[] args)
    {
        using var shutdown = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            shutdown.Cancel();
        };

        try
        {
            using var certificate = TlsConfiguration.LoadServerCertificate();
            Console.WriteLine("[TLS] Local server certificate loaded.");
            var users = new UserRepository(DbPath);
            await users.InitializeAsync();
            var sessions = new SessionRepository(DbPath);
            await sessions.InitializeAsync();
            var auth = new AuthService(users, sessions, new LoginAttemptLimiter(), GoogleClientId);
            var protocol = new LegacyProtocol(auth, sessions);
            var projects = new ProjectRepository(DbPath);
            await projects.InitializeAsync();
            var handler = new ClientHandler(protocol, certificate, new ProjectProtocol(projects, sessions));
            var server = new TcpServer(IPAddress.Loopback, Port, handler);

            await server.RunAsync(shutdown.Token);
        }
        catch (Exception ex)
        {
            // Startup errors contain no authentication requests; include details for diagnosis.
            Console.Error.WriteLine($"[Server Error] {ex.GetType().Name}: {ex.Message}");
            Environment.ExitCode = 1;
        }
    }
}
