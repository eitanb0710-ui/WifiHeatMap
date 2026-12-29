using Microsoft.Data.Sqlite;
using System.Text.Json.Nodes;
using WifiHeatMap.Networking;

namespace WifiHeatMapServer;

/// <summary>Owner-scoped relational storage for project metadata, survey samples and walls.</summary>
internal sealed class ProjectRepository
{
    private readonly string _connectionString;
    public ProjectRepository(string path) => _connectionString =
        new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true }.ToString();

    public async Task InitializeAsync()
    {
        using var db = new SqliteConnection(_connectionString);
        await db.OpenAsync();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS Projects (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                UserId INTEGER NOT NULL REFERENCES Users(Id) ON DELETE CASCADE,
                Name TEXT NOT NULL,
                MetadataJson TEXT NOT NULL,
                UpdatedAt INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_Projects_UserId ON Projects(UserId);
            CREATE TABLE IF NOT EXISTS Samples (
                ProjectId INTEGER NOT NULL REFERENCES Projects(Id) ON DELETE CASCADE,
                Ordinal INTEGER NOT NULL,
                X REAL NOT NULL, Y REAL NOT NULL, Rssi REAL NOT NULL,
                PRIMARY KEY(ProjectId, Ordinal)
            );
            CREATE TABLE IF NOT EXISTS Walls (
                ProjectId INTEGER NOT NULL REFERENCES Projects(Id) ON DELETE CASCADE,
                Ordinal INTEGER NOT NULL,
                X1 REAL NOT NULL, Y1 REAL NOT NULL, X2 REAL NOT NULL, Y2 REAL NOT NULL,
                Material TEXT NOT NULL, Attenuation REAL NOT NULL,
                PRIMARY KEY(ProjectId, Ordinal)
            );
            """;
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<ProjectSummary[]> ListAsync(long owner)
    {
        using var db = new SqliteConnection(_connectionString);
        await db.OpenAsync();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT Id, Name FROM Projects WHERE UserId = @Owner ORDER BY UpdatedAt DESC, Id DESC;";
        cmd.Parameters.AddWithValue("@Owner", owner);
        using var reader = await cmd.ExecuteReaderAsync();
        var items = new List<ProjectSummary>();
        while (await reader.ReadAsync())
            items.Add(new ProjectSummary(reader.GetInt64(0), reader.GetString(1)));
        return items.ToArray();
    }

    public async Task<long?> SaveAsync(long owner, long? id, string name, string json)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Invalid project.");
        if (root["Format"]?.GetValue<string>() != "WiFiHeatMapProject" ||
            root["Version"]?.GetValue<int>() != 1 ||
            root["Samples"] is not JsonArray samples || samples.Count > 2000 ||
            root["Walls"] is not JsonArray walls || walls.Count > 5000)
            throw new InvalidDataException("Invalid project format.");
        string image = root["FloorPlanBase64"]?.GetValue<string>() ?? "";
        if (image.Length == 0 || image.Length > 7_000_000 ||
            Convert.FromBase64String(image).Length == 0)
            throw new InvalidDataException("Invalid project image.");
        Number(root, "MapUnitsPerMeter", 0.000001, 100000);
        if (root["RouterPosition"] is JsonObject router)
        {
            Number(router, "X", 0, 100000);
            Number(router, "Y", 0, 100000);
        }
        if (samples.Count > 0 && string.IsNullOrWhiteSpace(root["SurveyBssid"]?.GetValue<string>()))
            throw new InvalidDataException("Missing network identity.");

        // Detach child collections; the normalized tables are the source of truth.
        root.Remove("Samples");
        root.Remove("Walls");
        string metadata = root.ToJsonString();
        using var db = new SqliteConnection(_connectionString);
        await db.OpenAsync();
        using var tx = db.BeginTransaction();
        long projectId;
        using (var cmd = db.CreateCommand())
        {
            cmd.Transaction = tx;
            if (id is null)
            {
                cmd.CommandText = "SELECT COUNT(*) FROM Projects WHERE UserId=@Owner;";
                cmd.Parameters.AddWithValue("@Owner", owner);
                if (Convert.ToInt64(await cmd.ExecuteScalarAsync()) >= 20)
                    throw new InvalidDataException("Project limit reached (20).");
                cmd.CommandText = """
                    INSERT INTO Projects(UserId,Name,MetadataJson,UpdatedAt)
                    VALUES(@Owner,@Name,@Metadata,@Time) RETURNING Id;
                    """;
            }
            else
            {
                cmd.CommandText = """
                    UPDATE Projects SET Name=@Name, MetadataJson=@Metadata, UpdatedAt=@Time
                    WHERE Id=@Id AND UserId=@Owner RETURNING Id;
                    """;
                cmd.Parameters.AddWithValue("@Owner", owner);
                cmd.Parameters.AddWithValue("@Id", id.Value);
            }
            cmd.Parameters.AddWithValue("@Name", name);
            cmd.Parameters.AddWithValue("@Metadata", metadata);
            cmd.Parameters.AddWithValue("@Time", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            object? result = await cmd.ExecuteScalarAsync();
            if (result is not long value) return null;
            projectId = value;
        }
        // An unauthorized ID above never reaches these child-table operations.
        using (var cmd = db.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM Samples WHERE ProjectId=@Id; DELETE FROM Walls WHERE ProjectId=@Id;";
            cmd.Parameters.AddWithValue("@Id", projectId);
            await cmd.ExecuteNonQueryAsync();
        }
        for (int i = 0; i < samples.Count; i++)
        {
            JsonObject sample = samples[i] as JsonObject ?? throw new InvalidDataException("Invalid sample.");
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO Samples VALUES(@Id,@N,@X,@Y,@Rssi);";
            cmd.Parameters.AddWithValue("@Id", projectId);
            cmd.Parameters.AddWithValue("@N", i);
            cmd.Parameters.AddWithValue("@X", Number(sample,"X",0,100000));
            cmd.Parameters.AddWithValue("@Y", Number(sample,"Y",0,100000));
            cmd.Parameters.AddWithValue("@Rssi", Number(sample,"Rssi",-120,-0.000001));
            await cmd.ExecuteNonQueryAsync();
        }
        for (int i = 0; i < walls.Count; i++)
        {
            JsonObject wall = walls[i] as JsonObject ?? throw new InvalidDataException("Invalid wall.");
            string? material = wall["Material"]?.GetValue<string>();
            if (material is not ("Drywall" or "Glass" or "Brick" or "Concrete" or "Custom"))
                throw new InvalidDataException("Invalid wall material.");
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO Walls VALUES(@Id,@N,@X1,@Y1,@X2,@Y2,@Material,@Attenuation);";
            cmd.Parameters.AddWithValue("@Id", projectId);
            cmd.Parameters.AddWithValue("@N", i);
            foreach (string key in new[] {"X1","Y1","X2","Y2"})
                cmd.Parameters.AddWithValue("@" + key, Number(wall,key,0,100000));
            cmd.Parameters.AddWithValue("@Material", material);
            cmd.Parameters.AddWithValue("@Attenuation", Number(wall,"CustomAttenuationDb",0,100));
            await cmd.ExecuteNonQueryAsync();
        }
        tx.Commit();
        return projectId;
    }

    public async Task<string?> LoadAsync(long owner, long id)
    {
        using var db = new SqliteConnection(_connectionString);
        await db.OpenAsync();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT MetadataJson FROM Projects WHERE Id=@Id AND UserId=@Owner;";
        cmd.Parameters.AddWithValue("@Id", id);
        cmd.Parameters.AddWithValue("@Owner", owner);
        if (await cmd.ExecuteScalarAsync() is not string metadata) return null;
        var root = JsonNode.Parse(metadata)!.AsObject();
        var samples = new JsonArray();
        cmd.CommandText = "SELECT X,Y,Rssi FROM Samples WHERE ProjectId=@Id ORDER BY Ordinal;";
        cmd.Parameters.RemoveAt("@Owner");
        using (var reader = await cmd.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                samples.Add(new JsonObject { ["X"]=reader.GetDouble(0), ["Y"]=reader.GetDouble(1), ["Rssi"]=reader.GetDouble(2) });
        var walls = new JsonArray();
        cmd.CommandText = "SELECT X1,Y1,X2,Y2,Material,Attenuation FROM Walls WHERE ProjectId=@Id ORDER BY Ordinal;";
        using (var reader = await cmd.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                walls.Add(new JsonObject { ["X1"]=reader.GetDouble(0), ["Y1"]=reader.GetDouble(1),
                    ["X2"]=reader.GetDouble(2), ["Y2"]=reader.GetDouble(3), ["Material"]=reader.GetString(4),
                    ["CustomAttenuationDb"]=reader.GetDouble(5) });
        root["Samples"] = samples;
        root["Walls"] = walls;
        tx.Commit();
        return root.ToJsonString();
    }

    public async Task<bool> RenameAsync(long owner, long id, string name)
    {
        using var db = new SqliteConnection(_connectionString);
        await db.OpenAsync();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE Projects SET Name=@Name,UpdatedAt=@Time WHERE Id=@Id AND UserId=@Owner;";
        cmd.Parameters.AddWithValue("@Name", name);
        cmd.Parameters.AddWithValue("@Time", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("@Id", id);
        cmd.Parameters.AddWithValue("@Owner", owner);
        return await cmd.ExecuteNonQueryAsync() == 1;
    }

    public async Task<bool> DeleteAsync(long owner, long id)
    {
        using var db = new SqliteConnection(_connectionString);
        await db.OpenAsync();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM Projects WHERE Id=@Id AND UserId=@Owner;";
        cmd.Parameters.AddWithValue("@Id", id);
        cmd.Parameters.AddWithValue("@Owner", owner);
        return await cmd.ExecuteNonQueryAsync() == 1;
    }

    private static double Number(JsonObject obj, string key, double min, double max)
    {
        double value = obj[key]?.GetValue<double>() ?? double.NaN;
        if (!double.IsFinite(value) || value < min || value > max)
            throw new InvalidDataException("Invalid project coordinate or value.");
        return value;
    }
}
