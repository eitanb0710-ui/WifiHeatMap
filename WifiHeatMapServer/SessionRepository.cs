using Microsoft.Data.Sqlite;
using System.Security.Cryptography;

namespace WifiHeatMapServer;

/// <summary>Stores only SHA-256 token hashes. A new login replaces the prior session.</summary>
internal sealed class SessionRepository
{
    private readonly string _connectionString;

    public SessionRepository(string databasePath)
    {
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            ForeignKeys = true
        }.ToString();
    }

    public async Task InitializeAsync()
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Sessions (
                UserId INTEGER PRIMARY KEY REFERENCES Users(Id) ON DELETE CASCADE,
                TokenHash TEXT NOT NULL UNIQUE,
                ExpiresAt INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS ConsumedGoogleTokens (
                TokenHash TEXT PRIMARY KEY,
                ExpiresAt INTEGER NOT NULL
            );
            """;
        await command.ExecuteNonQueryAsync();
    }

    // Consume only validated Google assertions; persist a digest, never the bearer token.
    public async Task<bool> TryConsumeGoogleTokenAsync(string token, long expiresAt)
    {
        string hash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        using var tx = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "DELETE FROM ConsumedGoogleTokens WHERE ExpiresAt <= @Now;";
        command.Parameters.AddWithValue("@Now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        await command.ExecuteNonQueryAsync();
        command.Parameters.Clear();
        command.CommandText = "INSERT INTO ConsumedGoogleTokens(TokenHash,ExpiresAt) VALUES(@Hash,@Expiry) ON CONFLICT(TokenHash) DO NOTHING;";
        command.Parameters.AddWithValue("@Hash",hash);
        command.Parameters.AddWithValue("@Expiry",expiresAt);
        bool inserted = await command.ExecuteNonQueryAsync() == 1;
        tx.Commit();
        return inserted;
    }

    public async Task<string> IssueAsync(string email)
    {
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Sessions (UserId, TokenHash, ExpiresAt)
            SELECT Id, @Hash, @Expiry FROM Users WHERE Email = @Email
            ON CONFLICT(UserId) DO UPDATE SET TokenHash = excluded.TokenHash,
                ExpiresAt = excluded.ExpiresAt;
            """;
        command.Parameters.AddWithValue("@Email", email);
        command.Parameters.AddWithValue("@Hash", HashToken(token)!);
        command.Parameters.AddWithValue("@Expiry", DateTimeOffset.UtcNow.AddDays(7).ToUnixTimeSeconds());
        if (await command.ExecuteNonQueryAsync() != 1)
            throw new InvalidOperationException("Session could not be issued.");
        return token;
    }

    // The server derives the account identity from the validated token, never a client-supplied email.
    public async Task<long?> GetUserIdAsync(string token)
    {
        string? hash = HashToken(token);
        if (hash is null) return null;
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT s.UserId FROM Sessions s JOIN Users u ON u.Id = s.UserId
            WHERE s.TokenHash = @Hash AND s.ExpiresAt > @Now;
            """;
        command.Parameters.AddWithValue("@Hash", hash);
        command.Parameters.AddWithValue("@Now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        return await command.ExecuteScalarAsync() is long userId ? userId : null;
    }

    public async Task RevokeAsync(string token)
    {
        string? hash = HashToken(token);
        if (hash is null) return;
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Sessions WHERE TokenHash = @Hash;";
        command.Parameters.AddWithValue("@Hash", hash);
        await command.ExecuteNonQueryAsync();
    }

    private static string? HashToken(string token)
    {
        if (token.Length != 64) return null;
        try { return Convert.ToHexString(SHA256.HashData(Convert.FromHexString(token))); }
        catch (FormatException) { return null; }
    }
}
