using System.Buffers.Binary;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using WifiHeatMap.Networking;
using WifiHeatMapServer;
using WifiHeatMap1;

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

// Room-mask tests use synthetic logits and geometry, not model weights.
float[] split = Enumerable.Repeat(-8f,12).ToArray();
split[3]=3; split[4]=3; split[5]=2; split[1]=1;
Check(RoomMaskRefinement.IsIndoor(RoomMaskRefinement.GroupProbabilities(split)),
    "group indoor subtypes despite low individual confidence");
float[] outdoor=Enumerable.Repeat(-8f,12).ToArray(); outdoor[1]=4;
Check(!RoomMaskRefinement.IsIndoor(RoomMaskRefinement.GroupProbabilities(outdoor)),
    "strong outdoor evidence excluded");
float[] wallLogits=Enumerable.Repeat(-8f,12).ToArray();wallLogits[2]=4;
Check(RoomMaskRefinement.IsBarrier(RoomMaskRefinement.GroupProbabilities(wallLogits)),
    "strong wall evidence blocks");
Check(!RoomMaskRefinement.IsIndoor(RoomMaskRefinement.GroupProbabilities(new float[12])),
    "uniform uncertain logits not automatically included");
const int maskSize=20;
bool[] roomWalls=new bool[maskSize*maskSize];
for(int i=2;i<=17;i++)
{
    roomWalls[2*maskSize+i]=roomWalls[17*maskSize+i]=true;
    roomWalls[i*maskSize+2]=roomWalls[i*maskSize+17]=true;
    roomWalls[i*maskSize+10]=true;
}
var roomMask=new bool[maskSize*maskSize];
roomMask[10*maskSize+14]=true;
RoomMaskRefinement.ReconcileLabels(roomMask,roomWalls,maskSize,0,0,maskSize,maskSize,
    new [] { new RoomMaskRefinement.LabelSeed(6,9,true), new RoomMaskRefinement.LabelSeed(14,9,false) });
Check(roomMask[10*maskSize+6], "bounded indoor OCR room recovered");
Check(!roomMask[10*maskSize+14], "bounded outdoor OCR room excluded");
Check(!roomMask[10*maskSize+10], "walls remain excluded");
var mixedRoom=new bool[maskSize*maskSize]; mixedRoom[6*maskSize+6]=true;
RoomMaskRefinement.ReconcileLabels(mixedRoom,roomWalls,maskSize,0,0,maskSize,maskSize,
    new [] { new RoomMaskRefinement.LabelSeed(6,6,true), new RoomMaskRefinement.LabelSeed(6,9,false) });
Check(mixedRoom[6*maskSize+6] && !mixedRoom[8*maskSize+6],
    "conflicting OCR labels keep neural pixels rather than erase room");
var openMask=new bool[maskSize*maskSize];openMask[8*maskSize+8]=true;
RoomMaskRefinement.ReconcileLabels(openMask,new bool[openMask.Length],maskSize,0,0,maskSize,maskSize,
    new [] { new RoomMaskRefinement.LabelSeed(3,3,false) });
Check(openMask[8*maskSize+8], "edge-connected outdoor flood cannot erase house");

// Property coverage: recover a dining-room gap and include a labeled open
// patio without turning the upper-left exterior into a coverage target.
const int propertySize=100;
bool[] property=new bool[propertySize*propertySize];
bool[] propertyWalls=new bool[property.Length];
bool[] explicitExclusion=new bool[property.Length];
void FillProperty(int x1,int y1,int x2,int y2)
{
    for(int y=y1;y<=y2;y++) for(int x=x1;x<=x2;x++) property[y*propertySize+x]=true;
}
FillProperty(35,15,50,43); // living
FillProperty(64,15,92,65); // kitchen / bedrooms
FillProperty(12,56,30,92); // garage
FillProperty(35,50,62,65); // terrace / living connection
propertyWalls[25*propertySize+57]=true;
explicitExclusion[82*propertySize+80]=true;
RoomMaskRefinement.CompleteCoverage(property,propertyWalls,propertySize,0,0,100,100,
    new [] { new RoomMaskRefinement.LabelSeed(75,78,true,true) },explicitExclusion);
Check(property[25*propertySize+56], "dining gap recovered between indoor rooms");
Check(property[80*propertySize+75], "labeled open patio included in property coverage");
Check(!property[10*propertySize+10] && !property[30*propertySize+10],
    "upper and upper-left exterior remain excluded");
Check(!property[25*propertySize+57] && !property[82*propertySize+80],
    "wall and explicitly excluded pixels stay excluded");
bool[] isolatedProperty=new bool[property.Length];
for(int y=35;y<=60;y++) for(int x=35;x<=60;x++) isolatedProperty[y*propertySize+x]=true;
RoomMaskRefinement.CompleteCoverage(isolatedProperty,new bool[property.Length],propertySize,0,0,100,100,
    new [] { new RoomMaskRefinement.LabelSeed(95,50,true,true) });
Check(!isolatedProperty[50*propertySize+95], "unrelated distant outdoor label does not extend property");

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
