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
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();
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
}
