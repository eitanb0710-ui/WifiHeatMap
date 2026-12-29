using System.Buffers.Binary;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using WifiHeatMap.Networking;
using WifiHeatMapServer;

static void Check(bool condition, string label)
{
    if (!condition) throw new Exception("FAIL: " + label);
    Console.WriteLine("PASS: " + label);
}
static async Task Reject<T>(Func<Task> action, string label) where T : Exception
{
    try { await action(); }
    catch (T) { Check(true, label); return; }
    throw new Exception("FAIL: " + label);
}

var limiter = new LoginAttemptLimiter();
for (int i = 0; i < 5; i++) Check(limiter.TryBegin("limit@example.test", "address"+i), "reserve login attempt " + i);
Check(!limiter.TryBegin("LIMIT@example.test", "different-address"), "account-wide attempt cap");
limiter.ResetAccount("limit@example.test", "address0");
Check(limiter.TryBegin("limit@example.test", "address0"), "account limit reset");
var ipLimiter = new LoginAttemptLimiter();
for (int i = 0; i < 30; i++) ipLimiter.TryBegin("user"+i+"@example.test", "shared-ip");
Check(!ipLimiter.TryBegin("another@example.test", "shared-ip"), "address-wide attempt cap");
using var stream = new MemoryStream();
await FrameCodec.WriteAsync(stream, new ProtocolRequest("PING", new[] { "שלום" }, "nonce"), default);
stream.Position = 0;
var request = await FrameCodec.ReadAsync<ProtocolRequest>(stream, default);
Check(request.Command == "PING" && request.Arguments[0] == "שלום" && request.Nonce == "nonce", "UTF-8 frame round trip");
byte[] header = new byte[4];
BinaryPrimitives.WriteInt32BigEndian(header, FrameCodec.MaxFrameBytes + 1);
await Reject<InvalidDataException>(async () => { await FrameCodec.ReadAsync<ProtocolRequest>(new MemoryStream(header), default); }, "oversized frame rejected");
BinaryPrimitives.WriteInt32BigEndian(header, 10);
await Reject<EndOfStreamException>(async () => { await FrameCodec.ReadAsync<ProtocolRequest>(new MemoryStream(header), default); }, "truncated frame rejected");
using var projectStream = new MemoryStream();
string large = new string('x', 100000);
await FrameCodec.WriteProjectAsync(projectStream, large, default);
projectStream.Position = 0;
Check(await FrameCodec.ReadProjectAsync(projectStream, default) == large, "large project frame round trip");

string dir = Path.Combine(Path.GetTempPath(), "wifiheatmap-test-" + Guid.NewGuid());
Directory.CreateDirectory(dir);
try
{
    string dbPath = Path.Combine(dir, "smoke.db");
    var users = new UserRepository(dbPath);
    var sessions = new SessionRepository(dbPath);
    var projects = new ProjectRepository(dbPath);
    await users.InitializeAsync(); await sessions.InitializeAsync(); await projects.InitializeAsync();
    Check(await users.TryCreateAsync("A", "a@example.test", "fake-test-hash"), "create account");
    Check(!await users.TryCreateAsync("A", "a@example.test", "fake-test-hash"), "duplicate blocked");
    Check(await users.TryCreateAsync("B", "b@example.test", "fake-test-hash"), "second account");
    string old = await sessions.IssueAsync("a@example.test");
    string token = await sessions.IssueAsync("a@example.test");
    string otherToken = await sessions.IssueAsync("b@example.test");
    Check(await sessions.GetUserIdAsync(old) is null, "session rotation");
    long a = (await sessions.GetUserIdAsync(token))!.Value;
    long b = (await sessions.GetUserIdAsync(otherToken))!.Value;
    Check(a != b, "distinct session owners");
    long expiry = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
    Check(await sessions.TryConsumeGoogleTokenAsync("synthetic-assertion", expiry), "first token digest accepted");
    Check(!await sessions.TryConsumeGoogleTokenAsync("synthetic-assertion", expiry), "replayed token digest rejected");
    string json = """
        {"Format":"WiFiHeatMapProject","Version":1,"FloorPlanBase64":"iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=","MapUnitsPerMeter":10,"SurveyBssid":"00:11:22:33:44:55","Samples":[{"X":2,"Y":3,"Rssi":-65}],"Walls":[{"X1":1,"Y1":2,"X2":3,"Y2":4,"Material":"Concrete","CustomAttenuationDb":12}]}
        """;
    long id = (await projects.SaveAsync(a, null, "test", json))!.Value;
    Check((await projects.ListAsync(a)).Length == 1 && (await projects.ListAsync(b)).Length == 0, "owner-scoped list");
    Check(await projects.LoadAsync(b, id) is null, "foreign load denied");
    Check(await projects.SaveAsync(b, id, "foreign", json) is null, "foreign update denied");
    Check(!await projects.RenameAsync(b, id, "foreign") && !await projects.DeleteAsync(b, id), "foreign mutations denied");
    var loaded = JsonNode.Parse((await projects.LoadAsync(a, id))!)!;
    Check(loaded["Samples"]!.AsArray().Count == 1 && loaded["Walls"]!.AsArray().Count == 1, "relational round trip");
    Check(await projects.RenameAsync(a, id, "renamed"), "rename");
    Check(await projects.DeleteAsync(a, id), "delete");
    using var connection = new SqliteConnection("Data Source=" + dbPath);
    await connection.OpenAsync();
    using var cmd = connection.CreateCommand();
    cmd.CommandText = "SELECT (SELECT COUNT(*) FROM Samples) + (SELECT COUNT(*) FROM Walls)";
    Check(Convert.ToInt64(await cmd.ExecuteScalarAsync()) == 0, "cascade deletion");
    Check(await users.UpdateNameAsync(a, "Updated"), "profile update");
    Check((await users.GetAccountAsync(a))?.Name == "Updated", "account metadata round trip");
    Check(!await users.UpdatePasswordAsync(a, "wrong", "new-test-hash"), "stale credential update denied");
    Check(await users.UpdatePasswordAsync(a, "fake-test-hash", "new-test-hash"), "password hash update");
    Check(await sessions.GetUserIdAsync(token) is null, "password change revokes session");
    Check(await users.GetPasswordHashAsync("a@example.test") == "new-test-hash", "new hash persisted");
    token = await sessions.IssueAsync("a@example.test");
    long owned = (await projects.SaveAsync(a, null, "cascade-test", json))!.Value;
    Check(!await users.DeleteUserAsync(a, "wrong"), "stale credential delete denied");
    Check(await users.DeleteUserAsync(a, "new-test-hash"), "delete user");
    Check(await sessions.GetUserIdAsync(token) is null && await projects.LoadAsync(a, owned) is null, "account deletion cascades");
    Check(await sessions.GetUserIdAsync(otherToken) == b, "other user's session intact");
    await sessions.RevokeAsync(otherToken);
    Check(await sessions.GetUserIdAsync(otherToken) is null, "logout revokes session");
}
finally { SqliteConnection.ClearAllPools(); Directory.Delete(dir, true); }
Console.WriteLine("All smoke tests passed.");
