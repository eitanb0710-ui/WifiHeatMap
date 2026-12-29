using Microsoft.Data.Sqlite;

namespace WifiHeatMapServer;

/// <summary>Creates and accesses the existing Users table using parameterized SQLite commands.</summary>
internal sealed class UserRepository
{
    public const string GoogleAccountMarker = "GOOGLE_OAUTH";

    private readonly string _databasePath;
    private readonly string _connectionString;

    public UserRepository(string databasePath)
    {
        _databasePath = databasePath;
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, ForeignKeys = true }.ToString();
    }

    public async Task InitializeAsync()
    {
        string? directory = Path.GetDirectoryName(_databasePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        const string sql = @"
            CREATE TABLE IF NOT EXISTS Users (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL,
                Email TEXT UNIQUE NOT NULL,
                Password TEXT NOT NULL
            );";

        using var command = new SqliteCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
        Console.WriteLine("[Database] SQLite initialized successfully.");
    }

    /// <summary>Returns the stored credential record, or null if the email does not exist.</summary>
    public async Task<string?> GetPasswordHashAsync(string email)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        using var command = new SqliteCommand(
            "SELECT Password FROM Users WHERE Email = @Email", connection);
        command.Parameters.AddWithValue("@Email", email);
        return (await command.ExecuteScalarAsync()) as string;
    }

    /// <summary>Creates a user atomically; returns false when the email already exists.</summary>
    public async Task<bool> TryCreateAsync(string name, string email, string passwordHash)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        const string sql = @"
            INSERT INTO Users (Name, Email, Password)
            VALUES (@Name, @Email, @Password)
            ON CONFLICT(Email) DO NOTHING;";

        using var command = new SqliteCommand(sql, connection);
        command.Parameters.AddWithValue("@Name", name);
        command.Parameters.AddWithValue("@Email", email);
        command.Parameters.AddWithValue("@Password", passwordHash);
        return await command.ExecuteNonQueryAsync() == 1;
    }
    public async Task<(string Name, string Email, string Hash)?> GetAccountAsync(long id)
    {
        using var db = new SqliteConnection(_connectionString);
        await db.OpenAsync();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT Name, Email, Password FROM Users WHERE Id=@Id;";
        cmd.Parameters.AddWithValue("@Id", id);
        using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? (reader.GetString(0), reader.GetString(1), reader.GetString(2)) : null;
    }

    public async Task<bool> UpdateNameAsync(long id, string name)
    {
        using var db = new SqliteConnection(_connectionString);
        await db.OpenAsync();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE Users SET Name=@Name WHERE Id=@Id;";
        cmd.Parameters.AddWithValue("@Name", name);
        cmd.Parameters.AddWithValue("@Id", id);
        return await cmd.ExecuteNonQueryAsync() == 1;
    }

    // Compare the original hash and revoke all sessions in the same transaction.
    public async Task<bool> UpdatePasswordAsync(long id, string expectedHash, string newHash)
    {
        using var db = new SqliteConnection(_connectionString);
        await db.OpenAsync();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE Users SET Password=@New WHERE Id=@Id AND Password=@Old;";
        cmd.Parameters.AddWithValue("@New", newHash);
        cmd.Parameters.AddWithValue("@Id", id);
        cmd.Parameters.AddWithValue("@Old", expectedHash);
        if (await cmd.ExecuteNonQueryAsync() != 1) return false;
        cmd.Parameters.Clear();
        cmd.CommandText = "DELETE FROM Sessions WHERE UserId=@Id;";
        cmd.Parameters.AddWithValue("@Id", id);
        await cmd.ExecuteNonQueryAsync();
        tx.Commit();
        return true;
    }

    // Foreign keys cascade to sessions, projects, samples and walls.
    public async Task<bool> DeleteUserAsync(long id, string expectedHash)
    {
        using var db = new SqliteConnection(_connectionString);
        await db.OpenAsync();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM Users WHERE Id=@Id AND Password=@Old;";
        cmd.Parameters.AddWithValue("@Id", id);
        cmd.Parameters.AddWithValue("@Old", expectedHash);
        return await cmd.ExecuteNonQueryAsync() == 1;
    }
}
