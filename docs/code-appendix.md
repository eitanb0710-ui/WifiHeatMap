# נספח קוד — WiFi Heat Map

Snapshot after the JARVIS remediation of 29 December 2026 and model compatibility additions of 30 December 2026. Regenerate with `scripts/export-code-appendix.ps1` after changes. This contains source files only; no private keys, user databases or model weights.

## scripts/export-code-appendix.ps1

~~~~powershell
param([string]$OutputPath = "$env:USERPROFILE\Documents\WifiHeatMap-Code-Appendix.md")
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add('# WiFi Heat Map — Source code appendix')
$lines.Add('')
$lines.Add('Generated from the current checkout; includes source code, XAML and setup/test scripts only.')
foreach ($folder in @('Shared','WifiHeatMapServer','WifiHeatMap1','scripts','tests','tools')) {
    $lines.Add("## $folder")
    $files = Get-ChildItem (Join-Path $root $folder) -Recurse -File |
        Where-Object { $_.Extension -in @('.cs','.xaml','.ps1','.csproj') -and $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } |
        Sort-Object FullName
    foreach ($file in $files) {
        $rel = $file.FullName.Substring($root.Length + 1)
        $lines.Add("### $rel")
        $lines.Add('~~~~' + $file.Extension.TrimStart('.'))
        $lines.Add((Get-Content -LiteralPath $file.FullName -Raw))
        $lines.Add('~~~~')
        $lines.Add('')
    }
}
$lines | Set-Content -LiteralPath $OutputPath -Encoding UTF8
Write-Host "Saved $OutputPath"
~~~~

## scripts/install-floorplan-model.ps1

~~~~powershell
param(
    [Parameter(Mandatory=$true)][string]$ModelPath,
    [string]$ExpectedSha256,
    [string]$Source = 'Unknown - not yet verified',
    [string]$License = 'Unknown - not yet verified',
    [string]$ExportVersion = 'Unknown - not yet verified'
)
$ErrorActionPreference = 'Stop'
$model = Get-Item -LiteralPath $ModelPath
if ($model.PSIsContainer -or $model.Extension -ne '.onnx' -or $model.Length -eq 0) {
    throw 'Choose a nonempty standalone ONNX file.'
}
$hash = (Get-FileHash -LiteralPath $model.FullName -Algorithm SHA256).Hash
if ($ExpectedSha256 -and $hash -ne $ExpectedSha256) { throw 'Model hash does not match the expected value.' }
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$dest = Join-Path $root 'WifiHeatMap1\Models\floorplan_ai.onnx'
$manifest = Join-Path (Split-Path -Parent $dest) 'floorplan_ai.provenance.local.json'
if ((Test-Path -LiteralPath $dest) -and
    (Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash -ne $hash) {
    throw 'A different model is already installed. Back it up before replacing it.'
}

# Stage next to the destination so external-data dependencies cannot silently
# pass the check from a different source folder. Only standalone models supported.
$stageDir = Join-Path (Split-Path -Parent $dest) ('.model-check-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stageDir | Out-Null
try {
    $staged = Join-Path $stageDir 'floorplan_ai.onnx'
    Copy-Item -LiteralPath $model.FullName -Destination $staged
    if ((Get-FileHash -LiteralPath $staged -Algorithm SHA256).Hash -ne $hash) {
        throw 'The copied model did not match the source hash.'
    }
    Write-Host 'Checking ONNX input/output and running inference...'
    & dotnet run --project (Join-Path $root 'tools/ModelCheck/ModelCheck.csproj') --configuration Release -- $staged
    if ($LASTEXITCODE -ne 0) { throw 'Model compatibility check failed; no model was replaced.' }
    if (-not (Test-Path -LiteralPath $dest)) {
        Move-Item -LiteralPath $staged -Destination $dest
    }
    # Keep a prior verified provenance record for the same hash unless this
    # invocation explicitly supplies replacements.
    $old = $null
    if (Test-Path -LiteralPath $manifest) {
        try { $old = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json } catch { $old = $null }
    }
    if ($old -and $old.sha256 -eq $hash) {
        if (-not $PSBoundParameters.ContainsKey('Source') -and $old.source) { $Source = $old.source }
        if (-not $PSBoundParameters.ContainsKey('License') -and $old.license) { $License = $old.license }
        if (-not $PSBoundParameters.ContainsKey('ExportVersion') -and $old.exportVersion) { $ExportVersion = $old.exportVersion }
    }
    [ordered]@{
        sha256 = $hash
        byteLength = $model.Length
        source = $Source
        license = $License
        exportVersion = $ExportVersion
        compatibilityCheckedUtc = [DateTime]::UtcNow.ToString('o')
        compatibility = 'Passed shape/type and finite inference check'
        semanticAccuracy = 'Not verified'
    } | ConvertTo-Json | Set-Content -LiteralPath $manifest -Encoding UTF8
    Write-Host "Installed and checked local model. SHA256: $hash"
    Write-Host 'Rebuild the client and follow docs/model-verification.md for semantic accuracy tests.'
} finally {
    Remove-Item -LiteralPath $stageDir -Recurse -Force
}
~~~~

## scripts/setup-local-tls.ps1

~~~~powershell
# Local development certificate provisioner. No administrator rights required.
param([switch]$Rotate, [string]$ServerName = 'localhost')
$ErrorActionPreference = 'Stop'

function Get-Sha256Pin($Certificate) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        return [BitConverter]::ToString($sha.ComputeHash($Certificate.RawData)).Replace('-', '')
    } finally {
        $sha.Dispose()
    }
}

$folder = Join-Path $env:LOCALAPPDATA 'WifiHeatMap\tls'
$pinFile = Join-Path $folder 'server-pin.txt'
if ((Test-Path $pinFile) -and -not $Rotate) {
    $existingPin = (Get-Content -Raw $pinFile).Trim()
    $existing = Get-ChildItem Cert:\CurrentUser\My | Where-Object {
        $_.HasPrivateKey -and $_.NotBefore -le (Get-Date) -and
        $_.NotAfter -gt (Get-Date) -and (Get-Sha256Pin $_) -eq $existingPin
    } | Select-Object -First 1
    if ($existing) {
        Write-Host 'TLS already configured. Use -Rotate with -ServerName to change the certificate name.'
        exit 0
    }
    throw 'Existing TLS pin has no valid matching private certificate. Use -Rotate to intentionally replace it.'
}

$cert = New-SelfSignedCertificate -Type SSLServerAuthentication `
    -DnsName $ServerName -CertStoreLocation 'Cert:\CurrentUser\My' `
    -FriendlyName 'WifiHeatMap TLS' -KeyAlgorithm RSA -KeyLength 3072 `
    -HashAlgorithm SHA256 -KeyExportPolicy NonExportable -NotAfter (Get-Date).AddYears(2)

New-Item -Path $folder -ItemType Directory -Force | Out-Null
Set-Content -Path $pinFile -Value (Get-Sha256Pin $cert) -Encoding ASCII
Write-Host 'TLS setup completed successfully.'
Write-Host "Trusted public fingerprint saved to $pinFile"
Write-Host 'The private key stays in your personal Windows certificate store.'

~~~~

## scripts/test-all.ps1

~~~~powershell
$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    dotnet build WifiHeatMap1.sln
    if ($LASTEXITCODE -ne 0) { throw 'Solution build failed' }
    dotnet run --project tests/SmokeTests/SmokeTests.csproj
    if ($LASTEXITCODE -ne 0) { throw 'Smoke tests failed' }
} finally { Pop-Location }

~~~~

## Shared/NetworkProtocol.cs

~~~~csharp
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace WifiHeatMap.Networking;

internal sealed record ProtocolChallenge(string Nonce);
internal sealed record ProtocolRequest(string Command, string[] Arguments, string? Nonce = null);
internal sealed record ProjectSummary(long Id, string Name);
internal sealed record ProtocolResponse(bool Success, string Code, string? Token = null,
    ProjectSummary[]? Projects = null, long? ProjectId = null, string? AccountName = null, string? AccountEmail = null, bool GoogleAccount = false);

/// <summary>Reads and writes UTF-8 JSON frames with a 4-byte big-endian length.</summary>
internal static class FrameCodec
{
    public const int MaxFrameBytes = 64 * 1024;
    public const int MaxProjectBytes = 8 * 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static async Task WriteAsync<T>(Stream stream, T message, CancellationToken cancellationToken)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(message);
        if (body.Length == 0 || body.Length > MaxFrameBytes)
            throw new InvalidDataException("Invalid outgoing frame size.");

        byte[] header = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, body.Length);
        await stream.WriteAsync(header.AsMemory(), cancellationToken);
        await stream.WriteAsync(body.AsMemory(), cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    // Larger frames are used only in authenticated project transfer phases.
    public static async Task WriteProjectAsync(Stream stream, string json, CancellationToken cancellationToken)
    {
        int length = StrictUtf8.GetByteCount(json);
        if (length <= 0 || length > MaxProjectBytes)
            throw new InvalidDataException("Server projects are limited to 8 MiB of JSON.");
        byte[] body = StrictUtf8.GetBytes(json);
        byte[] header = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, body.Length);
        await stream.WriteAsync(header.AsMemory(), cancellationToken);
        await stream.WriteAsync(body.AsMemory(), cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    public static async Task<string> ReadProjectAsync(Stream stream, CancellationToken cancellationToken)
    {
        byte[] header = new byte[4];
        await stream.ReadExactlyAsync(header.AsMemory(), cancellationToken);
        int length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length <= 0 || length > MaxProjectBytes)
            throw new InvalidDataException("Invalid project frame size.");
        byte[] body = new byte[length];
        await stream.ReadExactlyAsync(body.AsMemory(), cancellationToken);
        return StrictUtf8.GetString(body);
    }

    public static async Task<T> ReadAsync<T>(Stream stream, CancellationToken cancellationToken)
        where T : class
    {
        byte[] header = new byte[4];
        await stream.ReadExactlyAsync(header.AsMemory(), cancellationToken);
        int length = BinaryPrimitives.ReadInt32BigEndian(header);

        // Reject oversized frames before allocating a payload buffer.
        if (length <= 0 || length > MaxFrameBytes)
            throw new InvalidDataException("Invalid incoming frame size.");

        byte[] body = new byte[length];
        await stream.ReadExactlyAsync(body.AsMemory(), cancellationToken);
        return JsonSerializer.Deserialize<T>(body)
            ?? throw new InvalidDataException("Empty JSON message.");
    }
}

~~~~

## Shared/NetworkSettings.cs

~~~~csharp
using System;
using System.IO;
using System.Net;

namespace WifiHeatMap.Networking;

/// <summary>Local development configuration; environment variables override existing defaults.</summary>
internal static class NetworkSettings
{
    public static int Port
    {
        get
        {
            string? value = Environment.GetEnvironmentVariable("WIFIHEATMAP_PORT");
            if (string.IsNullOrWhiteSpace(value)) return 5000;
            return int.TryParse(value, out int port) && port is > 0 and <= 65535
                ? port : throw new InvalidOperationException("Invalid WIFIHEATMAP_PORT.");
        }
    }
    // Local-only by default. Explicitly opt in to a LAN IP or 0.0.0.0.
    public static IPAddress BindAddress
    {
        get
        {
            string? address = Environment.GetEnvironmentVariable("WIFIHEATMAP_BIND");
            if (string.IsNullOrWhiteSpace(address)) return IPAddress.Loopback;
            return IPAddress.TryParse(address, out var parsed) ? parsed :
                throw new InvalidOperationException("Invalid WIFIHEATMAP_BIND.");
        }
    }
    public static string ServerName => Environment.GetEnvironmentVariable("WIFIHEATMAP_TLS_NAME") ?? "localhost";
    public static string Host => Environment.GetEnvironmentVariable("WIFIHEATMAP_HOST") ?? "127.0.0.1";
    public static string DatabasePath => Path.GetFullPath(
        Environment.GetEnvironmentVariable("WIFIHEATMAP_DB_PATH") ?? @"C:\MyDatabase\users.db");
}

~~~~

## Shared/TlsConfiguration.cs

~~~~csharp
using System;
using System.IO;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace WifiHeatMap.Networking;

internal sealed class TlsConfigurationException : Exception
{
    public TlsConfigurationException(string message) : base(message) { }
}

/// <summary>Loads a locally provisioned trust pin and verifies the exact server certificate.</summary>
internal static class TlsConfiguration
{
    public static string ServerName => NetworkSettings.ServerName;
    public const SslProtocols AllowedProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;

    private static string PinPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WifiHeatMap", "tls", "server-pin.txt");

    public static byte[] ReadTrustedPin()
    {
        if (!File.Exists(PinPath))
            throw new TlsConfigurationException("Run scripts/setup-local-tls.ps1 before starting the application.");
        try
        {
            byte[] pin = Convert.FromHexString(File.ReadAllText(PinPath).Trim());
            if (pin.Length == 32) return pin;
        }
        catch (FormatException) { }
        throw new TlsConfigurationException("Invalid SHA-256 certificate pin. Check TLS setup.");
    }

    public static X509Certificate2 LoadServerCertificate()
    {
        byte[] trustedPin = ReadTrustedPin();
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly);

        foreach (X509Certificate2 certificate in store.Certificates)
        {
            if (certificate.HasPrivateKey && IsCurrent(certificate)
                && MatchesPin(certificate, trustedPin))
                return certificate;
            certificate.Dispose();
        }
        throw new TlsConfigurationException("Pinned server certificate is missing or expired. Run setup-local-tls.ps1.");
    }

    public static bool ValidateServerCertificate(X509Certificate? certificate,
        SslPolicyErrors errors, byte[] trustedPin)
    {
        if (certificate is null) return false;
        // Only chain errors are permitted for our explicitly pinned self-signed cert.
        // Missing certificates and hostname mismatches are never accepted.
        if ((errors & ~SslPolicyErrors.RemoteCertificateChainErrors) != SslPolicyErrors.None)
            return false;

        using var presented = new X509Certificate2(certificate);
        return IsCurrent(presented) && MatchesPin(presented, trustedPin);
    }

    private static bool IsCurrent(X509Certificate2 certificate) =>
        DateTime.UtcNow >= certificate.NotBefore.ToUniversalTime()
        && DateTime.UtcNow <= certificate.NotAfter.ToUniversalTime();

    private static bool MatchesPin(X509Certificate certificate, byte[] trustedPin) =>
        CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(certificate.GetRawCertData()), trustedPin);
}

~~~~

## tests/SmokeTests/Program.cs

~~~~csharp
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
~~~~

## tests/SmokeTests/SmokeTests.csproj

~~~~xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.Data.Sqlite" Version="8.0.0" />
    <Compile Include="../../WifiHeatMap1/RoomMaskRefinement.cs" Link="RoomMaskRefinement.cs" />
    <Compile Include="../../Shared/NetworkProtocol.cs" Link="NetworkProtocol.cs" />
    <Compile Include="../../WifiHeatMapServer/LoginAttemptLimiter.cs" Link="LoginAttemptLimiter.cs" />
    <Compile Include="../../WifiHeatMapServer/UserRepository.cs" Link="UserRepository.cs" />
    <Compile Include="../../WifiHeatMapServer/SessionRepository.cs" Link="SessionRepository.cs" />
    <Compile Include="../../WifiHeatMapServer/ProjectRepository.cs" Link="ProjectRepository.cs" />
  </ItemGroup>
</Project>
~~~~

## WifiHeatMap1/AccountSettingsWindow.xaml

~~~~xml
<Window x:Class="WifiHeatMap1.AccountSettingsWindow"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    Title="Account settings" Width="460" SizeToContent="Height" ResizeMode="NoResize"
    WindowStartupLocation="CenterOwner" Background="#101D2C" Foreground="#ECF3FA" FontFamily="Segoe UI">
    <Window.Resources>
        <Style TargetType="Button"><Setter Property="Padding" Value="12,7"/><Setter Property="Margin" Value="0,8,0,0"/></Style>
        <Style TargetType="TextBlock"><Setter Property="TextWrapping" Value="Wrap"/></Style>
    </Window.Resources>
    <StackPanel Margin="24">
        <TextBlock Text="Your account" FontWeight="Bold" FontSize="24" Margin="0,0,0,12"/>
        <TextBlock x:Name="EmailText" Foreground="#B3C7D9" Margin="0,0,0,12"/>
        <TextBlock Text="Display name"/>
        <TextBox x:Name="NameBox" MaxLength="200" Padding="7" Margin="0,5,0,0"/>
        <Button Content="Save display name" Click="SaveName_Click"/>
        <Separator Margin="0,16,0,12"/>
        <StackPanel x:Name="PasswordPanel">
            <TextBlock Text="Current password"/>
            <PasswordBox x:Name="CurrentPassword" Padding="7" Margin="0,5,0,10"/>
            <TextBlock Text="New password (at least 8 characters)"/>
            <PasswordBox x:Name="NewPassword" Padding="7" Margin="0,5,0,10"/>
            <TextBlock Text="Confirm new password"/>
            <PasswordBox x:Name="ConfirmPassword" Padding="7" Margin="0,5,0,0"/>
            <Button Content="Change password and sign out" Click="ChangePassword_Click"/>
        </StackPanel>
        <TextBlock x:Name="GoogleInfo" Visibility="Collapsed" Text="Your password is managed by Google. Deleting the account requires a fresh Google authorization."/>
        <Separator Margin="0,16,0,12"/>
        <TextBlock Text="Deleting your account permanently removes your server projects and sessions. Local .wifimap files are not removed."/>
        <Button Content="Delete account permanently" Background="#A63845" Foreground="White" Click="DeleteAccount_Click"/>
        <TextBlock x:Name="Status" Margin="0,12,0,0" Foreground="#F4CF91"/>
        <Button Content="Close" IsCancel="True"/>
    </StackPanel>
</Window>

~~~~

## WifiHeatMap1/AccountSettingsWindow.xaml.cs

~~~~csharp
using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Google.Apis.Auth.OAuth2;
using WifiHeatMap.Networking;

namespace WifiHeatMap1;

public partial class AccountSettingsWindow : Window
{
    private readonly string _token;
    private bool _google;
    private bool _busy;
    public bool RequiresSignIn { get; private set; }

    internal AccountSettingsWindow(string token)
    {
        _token = token;
        InitializeComponent();
        Loaded += async (_, _) => await ExecuteAsync(async () =>
        {
            var response = await NetworkClient.SendAsync("GET_ACCOUNT", _token);
            if (!response.Success) { SetStatus(response); return; }
            EmailText.Text = response.AccountEmail ?? "";
            NameBox.Text = response.AccountName ?? "";
            _google = response.GoogleAccount;
            PasswordPanel.Visibility = _google ? Visibility.Collapsed : Visibility.Visible;
            GoogleInfo.Visibility = _google ? Visibility.Visible : Visibility.Collapsed;
        });
        Closing += (_, e) => { if (_busy) e.Cancel = true; };
    }

    private async Task ExecuteAsync(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        IsEnabled = false;
        try { await action(); }
        catch (Exception) { Status.Text = "The action could not be completed. Try again."; }
        finally
        {
            _busy = false;
            IsEnabled = true;
            if (RequiresSignIn) Close();
        }
    }

    private void SetStatus(ProtocolResponse response)
    {
        Status.Text = response.Code switch
        {
            "InvalidCredentials" => "Current password is incorrect.",
            "Locked" => "Too many attempts. Try again in five minutes.",
            "InvalidRegistration" => "New password must have 8 characters minimum and at most 72 UTF-8 bytes.",
            "InvalidGoogleToken" => "Google verification failed or the assertion was already used. Retry.",
            "InvalidSession" => "Session ended. Please sign in again.",
            "OK" => "Saved.",
            _ => "Action failed: " + response.Code
        };
        if (response.Code == "InvalidSession") RequiresSignIn = true;
    }

    private async void SaveName_Click(object sender, RoutedEventArgs e) =>
        await ExecuteAsync(async () => SetStatus(await NetworkClient.SendAsync("UPDATE_PROFILE", _token, NameBox.Text.Trim())));

    private async void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        if (NewPassword.Password != ConfirmPassword.Password || NewPassword.Password.Length < 8 ||
            Encoding.UTF8.GetByteCount(NewPassword.Password) > 72 || string.IsNullOrEmpty(CurrentPassword.Password))
        {
            Status.Text = "Check the current password, new password length and confirmation.";
            return;
        }
        if (MessageBox.Show("Changing the password signs you out. Make sure you have saved your work. Continue?",
            "Change password", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await ExecuteAsync(async () =>
        {
            var response = await NetworkClient.SendAsync("CHANGE_PASSWORD", _token, CurrentPassword.Password, NewPassword.Password);
            SetStatus(response);
            if (response.Success)
            {
                MessageBox.Show("Password updated. Please sign in again.", "Account");
                RequiresSignIn = true;
            }
        });
    }

    private async void DeleteAccount_Click(object sender, RoutedEventArgs e)
    {
        if (!_google && string.IsNullOrEmpty(CurrentPassword.Password))
        {
            Status.Text = "Enter your current password first.";
            return;
        }
        if (MessageBox.Show("Permanently delete this account and all its server projects? Save any unsaved work locally first.",
            "Delete account", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await ExecuteAsync(async () =>
        {
            string proof = CurrentPassword.Password;
            if (_google)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                var credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(
                    new ClientSecrets { ClientId = "493364826582-rtolus8ijpt1fv36f36lp7j3qeqe6cna.apps.googleusercontent.com" },
                    new[] { "openid", "email", "profile" }, "account-confirmation", timeout.Token);
                await credential.RefreshTokenAsync(timeout.Token);
                proof = credential.Token.IdToken ?? "";
                if (string.IsNullOrWhiteSpace(proof)) { Status.Text = "Google did not provide an identity token."; return; }
            }
            var response = await NetworkClient.SendAsync("DELETE_ACCOUNT", _token, proof);
            SetStatus(response);
            if (response.Success)
            {
                MessageBox.Show("Your server account has been deleted.", "Account");
                RequiresSignIn = true;
            }
        });
    }
}

~~~~

## WifiHeatMap1/App.xaml

~~~~xml
﻿<Application x:Class="WifiHeatMap1.App"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:local="clr-namespace:WifiHeatMap1"
             StartupUri="MainWindow.xaml">
    <Application.Resources>
         
    </Application.Resources>
</Application>

~~~~

## WifiHeatMap1/App.xaml.cs

~~~~csharp
﻿using System.Configuration;
using System.Data;
using System.Windows;

namespace WifiHeatMap1
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
    }

}

~~~~

## WifiHeatMap1/AssemblyInfo.cs

~~~~csharp
using System.Windows;

[assembly: ThemeInfo(
    ResourceDictionaryLocation.None,            //where theme specific resource dictionaries are located
                                                //(used if a resource is not found in the page,
                                                // or application resource dictionaries)
    ResourceDictionaryLocation.SourceAssembly   //where the generic resource dictionary is located
                                                //(used if a resource is not found in the page,
                                                // app, or any theme specific resource dictionaries)
)]

~~~~

## WifiHeatMap1/ClassicalIndoorAreaMask.cs

~~~~csharp
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WifiHeatMap1
{
    // Classical image segmentation: flood-fill the exterior of enclosed rooms.
    internal sealed class ClassicalIndoorAreaMask
    {
        private readonly bool[] indoor;
        private readonly int columns, rows;
        private readonly double width, height;

        private ClassicalIndoorAreaMask(bool[] mask, int c, int r, double w, double h)
        {
            indoor = mask; columns = c; rows = r; width = w; height = h;
        }

        public bool Contains(Point p)
        {
            if (p.X < 0 || p.Y < 0 || p.X >= width || p.Y >= height)
                return false;
            return indoor[(int)(p.Y / height * rows) * columns +
                (int)(p.X / width * columns)];
        }

        public static ClassicalIndoorAreaMask Detect(BitmapSource image,
            double width, double height, IReadOnlyList<WallSegment> walls)
        {
            int c = Math.Max(1, (int)Math.Round(480 * width / Math.Max(width, height)));
            int r = Math.Max(1, (int)Math.Round(480 * height / Math.Max(width, height)));
            var resized = new TransformedBitmap(image,
                new ScaleTransform((double)c / image.PixelWidth, (double)r / image.PixelHeight));
            var gray = new FormatConvertedBitmap(resized, PixelFormats.Gray8, null, 0);
            c = gray.PixelWidth; r = gray.PixelHeight;
            byte[] pixels = new byte[c * r];
            gray.CopyPixels(pixels, c, 0);

            bool[] drawn = new bool[c * r];
            foreach (var wall in walls)
            {
                double x1 = wall.Start.X / width * c, y1 = wall.Start.Y / height * r;
                double x2 = wall.End.X / width * c, y2 = wall.End.Y / height * r;
                int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(x2-x1), Math.Abs(y2-y1))));
                for (int i = 0; i <= steps; i++)
                {
                    int x = Math.Clamp((int)Math.Round(x1 + (x2-x1)*i/steps), 0, c-1);
                    int y = Math.Clamp((int)Math.Round(y1 + (y2-y1)*i/steps), 0, r-1);
                    drawn[y*c+x] = true;
                }
            }

            bool[] Segment(bool[] barriers)
            {
                // Thicken boundaries slightly to close small raster gaps.
                bool[] blocked = (bool[])barriers.Clone();
                for (int y=0; y<r; y++)
                    for (int x=0; x<c; x++)
                        if (barriers[y*c+x])
                            for (int dy=-1; dy<=1; dy++)
                                for (int dx=-1; dx<=1; dx++)
                                    if (x+dx>=0 && x+dx<c && y+dy>=0 && y+dy<r)
                                        blocked[(y+dy)*c+x+dx]=true;

                bool[] visited = new bool[c*r];
                bool[] mask = new bool[c*r];
                var queue = new Queue<int>();
                void Enqueue(int x, int y)
                {
                    if (x<0 || x>=c || y<0 || y>=r) return;
                    int i=y*c+x;
                    if (visited[i] || blocked[i]) return;
                    visited[i]=true; queue.Enqueue(i);
                }
                void Drain(List<int>? component)
                {
                    while(queue.Count>0)
                    {
                        int i=queue.Dequeue(), x=i%c, y=i/c;
                        component?.Add(i);
                        Enqueue(x-1,y); Enqueue(x+1,y);
                        Enqueue(x,y-1); Enqueue(x,y+1);
                    }
                }
                for(int x=0;x<c;x++){Enqueue(x,0);Enqueue(x,r-1);}
                for(int y=0;y<r;y++){Enqueue(0,y);Enqueue(c-1,y);}
                Drain(null);
                int minimum = Math.Max(12,c*r/1000);
                for(int i=0;i<visited.Length;i++)
                {
                    if(visited[i] || blocked[i]) continue;
                    var component=new List<int>();
                    Enqueue(i%c,i/c); Drain(component);
                    if(component.Count>=minimum)
                        foreach(int cell in component) mask[cell]=true;
                }
                return mask;
            }

            // Use image outlines and user-drawn walls together.
            bool[] combined = (bool[])drawn.Clone();
            for(int i=0;i<pixels.Length;i++) combined[i] |= pixels[i] < 145;
            bool[] result = Segment(combined);
            int count = Array.FindAll(result, value => value).Length;
            if(count < Math.Max(12,c*r/100))
                throw new InvalidOperationException(
                    "No enclosed indoor area detected. Close exterior wall gaps or trace the house boundary.");
            return new ClassicalIndoorAreaMask(result,c,r,width,height);
        }
    }
}

~~~~

## WifiHeatMap1/DashboardWindow.AiPreview.cs

~~~~csharp
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace WifiHeatMap1
{
    public partial class DashboardWindow
    {
        private IndoorAreaMask? _reviewedMask;
        private int _reviewedMaskRevision = -1;

        private async void BtnAiPreview_Click(object sender, RoutedEventArgs e)
        {
            if (_floorPlan == null || _isOptimizing) return;
            BtnAiPreview.IsEnabled=false;
            try
            {
                var image=_floorPlan;
                int revision=_planningRevision;
                var walls=_walls.Select(w=>new WallSegment
                {
                    Start=w.Start, End=w.End, Material=w.Material,
                    CustomAttenuationDb=w.CustomAttenuationDb
                }).ToList();
                double width=PlanningCanvas.Width, height=PlanningCanvas.Height;
                var detected=await Task.Run(()=>IndoorAreaMask.Detect(image,width,height,walls));
                if(revision!=_planningRevision) return;

                var edited=_reviewedMaskRevision==revision && _reviewedMask!=null ? _reviewedMask : detected;
                var history=new Stack<IndoorAreaMask>();
                var corners=new List<Point>();
                bool include=true;
                bool drawing=false;

                var grid=new Grid {Width=width,Height=height,ClipToBounds=true,Background=Brushes.White};
                grid.Children.Add(new Image {Source=image,Stretch=Stretch.Fill,IsHitTestVisible=false});
                var maskImage=new Image {Source=edited.Preview(),Stretch=Stretch.Fill,IsHitTestVisible=false};
                grid.Children.Add(maskImage);
                var overlay=new Canvas {IsHitTestVisible=false};
                grid.Children.Add(overlay);
                var view=new Viewbox {Stretch=Stretch.Uniform,Child=grid};
                var panel=new DockPanel {Margin=new Thickness(10)};
                var toolbar=new WrapPanel {Margin=new Thickness(0,0,0,8)};
                DockPanel.SetDock(toolbar,Dock.Top);
                panel.Children.Add(toolbar);
                var legend=new TextBlock {TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};
                DockPanel.SetDock(legend,Dock.Top);
                panel.Children.Add(legend);
                panel.Children.Add(view);
                var window=new Window {Owner=this,Title="Property coverage — review and correct",
                    Width=1100,Height=800,MinWidth=650,MinHeight=450,Content=panel};

                void Refresh(string message="")
                {
                    maskImage.Source=edited.Preview();
                    legend.Text=edited.DetectionMode+"\nGreen = Wi-Fi coverage area (rooms, patios and terraces); red = excluded. "+
                        (string.IsNullOrEmpty(message) ?
                        "Review the plan. If needed, draw an include or exclude polygon, apply it, then select Use this mask." : message);
                }
                void DrawCorners()
                {
                    overlay.Children.Clear();
                    if(corners.Count==0) return;
                    var line=new Polyline {Stroke=include?Brushes.LimeGreen:Brushes.OrangeRed,
                        StrokeThickness=3,Points=new PointCollection(corners)};
                    overlay.Children.Add(line);
                    foreach(Point p in corners)
                    {
                        var dot=new Ellipse {Width=8,Height=8,Fill=Brushes.White,Stroke=Brushes.Black,StrokeThickness=1};
                        Canvas.SetLeft(dot,p.X-4);Canvas.SetTop(dot,p.Y-4);
                        overlay.Children.Add(dot);
                    }
                }
                void AddButton(string title, Action action)
                {
                    var button=new Button {Content=title,Padding=new Thickness(9,5,9,5),
                        Margin=new Thickness(0,0,6,5)};
                    button.Click+=(_,_)=>action();
                    toolbar.Children.Add(button);
                }
                void Start(bool add)
                {
                    corners.Clear(); include=add; drawing=true; DrawCorners();
                    Refresh("Click the corners of the "+(add?"included":"excluded")+" area in order, then Apply polygon.");
                }
                grid.MouseLeftButtonDown+=(_,args)=>
                {
                    if(!drawing || corners.Count>=100) return;
                    var p=args.GetPosition(grid);
                    corners.Add(new Point(Math.Clamp(p.X,0,width),Math.Clamp(p.Y,0,height)));
                    DrawCorners();
                };
                AddButton("Include coverage polygon",()=>Start(true));
                AddButton("Exclude outside-property polygon",()=>Start(false));
                AddButton("Apply polygon",()=>
                {
                    if(corners.Count<3){Refresh("Choose at least three corners.");return;}
                    history.Push(edited); edited=edited.WithPolygon(corners,include);
                    corners.Clear();drawing=false;DrawCorners();Refresh("Correction applied to preview.");
                });
                AddButton("Undo",()=>
                {
                    if(corners.Count>0){corners.RemoveAt(corners.Count-1);DrawCorners();return;}
                    if(history.Count>0){edited=history.Pop();Refresh();}
                });
                AddButton("Reset to AI",()=>
                {
                    corners.Clear();drawing=false;history.Clear();edited=detected;
                    DrawCorners();Refresh();
                });
                AddButton("Use this mask",()=>
                {
                    if(corners.Count>0){Refresh("Apply or reset the unfinished polygon first.");return;}
                    _reviewedMask=edited;_reviewedMaskRevision=revision;
                    ClearSuggestion();
                    TxtOptimizerResult.Text="Reviewed property coverage mask selected. Run optimization.";
                    window.DialogResult=true;
                });
                Refresh();
                window.ShowDialog();
            }
            catch(Exception ex)
            {
                MessageBox.Show(ex.Message,"AI detection",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
            finally {BtnAiPreview.IsEnabled=true;}
        }
    }
}
~~~~

## WifiHeatMap1/DashboardWindow.PdfExport.cs

~~~~csharp
﻿
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;

namespace WifiHeatMap1
{
    // This is another part of the EXISTING DashboardWindow class.
    // The original DashboardWindow.xaml.cs is not modified.
    public partial class DashboardWindow
    {
        private bool _exportInProgress;

        private async void BtnExportPdf_Click(object sender, RoutedEventArgs e)
        {
            if (_exportInProgress)
                return;

            if (_floorPlan == null)
            {
                MessageBox.Show(
                    "Load a floor plan before exporting a PDF report.",
                    "No Floor Plan",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            SaveFileDialog dialog = new()
            {
                Title = "Export WiFi Coverage PDF Report",
                Filter = "PDF Report (*.pdf)|*.pdf",
                DefaultExt = ".pdf",
                AddExtension = true,
                FileName = _projectPath == null
                    ? "WiFi_Heat_Map_Report.pdf"
                    : Path.GetFileNameWithoutExtension(_projectPath) + "_Report.pdf"
            };

            if (dialog.ShowDialog() != true)
                return;

            _exportInProgress = true;
            BtnExportPdf.IsEnabled = false;
            TxtStatus.Text = "Preparing PDF report...";

            try
            {
                // Capture a consistent copy of the current project state.
                // The WPF bitmap operations below must run on the UI thread.
                List<SamplePoint> samples = _samples.Select(s => new SamplePoint
                {
                    Position = s.Position,
                    Rssi = s.Rssi
                }).ToList();

                List<WallSegment> walls = _walls.Select(w => new WallSegment
                {
                    Start = w.Start,
                    End = w.End,
                    Material = w.Material,
                    CustomAttenuationDb = w.CustomAttenuationDb
                }).ToList();

                Point? router = _routerPosition;
                double scale = _mapUnitsPerMeter;
                double width = _floorPlan.Width;
                double height = _floorPlan.Height;
                var floorPlanSnapshot = _floorPlan;

                PdfReportData report = new()
                {
                    ProjectName = _projectPath == null
                        ? "Untitled project"
                        : Path.GetFileNameWithoutExtension(_projectPath),
                    FloorPlanName = _floorPlanFileName,
                    ExportedAt = DateTime.Now,
                    MapWidth = width,
                    MapHeight = height,
                    MapUnitsPerMeter = scale,
                    IsCalibrated = _scaleCalibrated,
                    HasUnsavedChanges = _isDirty,
                    SurveySsid = _surveySsid ?? "Not selected",
                    SurveyBssid = _surveyBssid ?? "Not selected",
                    Samples = samples.Select((s, i) => new PdfSurveySample
                    {
                        Number = i + 1,
                        X = s.Position.X,
                        Y = s.Position.Y,
                        Rssi = s.Rssi
                    }).ToList(),
                    Walls = walls.Select((w, i) => new PdfWall
                    {
                        Number = i + 1,
                        Material = w.Material.ToString(),
                        LossDb = w.AttenuationDb,
                        X1 = w.Start.X,
                        Y1 = w.Start.Y,
                        X2 = w.End.X,
                        Y2 = w.End.Y
                    }).ToList(),
                    RouterX = router?.X,
                    RouterY = router?.Y
                };

                // Read the target from WPF before leaving the UI thread.
                string thresholdText = TxtCoverageThreshold.Text.Trim()
                    .Replace(',', '.');

                if (!double.TryParse(thresholdText, NumberStyles.Float,
                        CultureInfo.InvariantCulture, out double threshold) ||
                    !double.IsFinite(threshold) ||
                    threshold < -100 || threshold > -30)
                {
                    threshold = -67;
                }

                report.TargetRssi = threshold;

                // Recalculate comparable scores from this exact snapshot.
                if (router.HasValue)
                {
                    TxtStatus.Text = "Evaluating router coverage for report...";

                    RouterOptimizationResult result = await Task.Run(() =>
                        RouterOptimizer.FindBest(width, height, walls,
                            scale, threshold, router, floorPlanSnapshot));

                    report.Optimization = new PdfOptimization
                    {
                        CurrentCoverage = result.PreviousCoveragePercent,
                        BestGridCoverage = result.BestCoveragePercent,
                        BestX = result.BestPosition.X,
                        BestY = result.BestPosition.Y,
                        CandidateCount = result.CandidateCount,
                        EvaluationPointCount = result.EvaluationPointCount
                    };
                }

                // WPF drawings must be created on the UI thread.
                TxtStatus.Text = "Capturing both map views for PDF...";
                report.SurveyImage = MapReportRenderer.Create(
                    _floorPlan, samples, walls, router, scale, true);

                Point? best = report.Optimization == null
                    ? null
                    : new Point(report.Optimization.BestX,
                                report.Optimization.BestY);

                report.PredictiveImage = MapReportRenderer.Create(
                    _floorPlan, samples, walls, router, scale, false, best);

                TxtStatus.Text = "Writing PDF pages...";
                await Task.Run(() =>
                    WifiPdfReportService.Generate(dialog.FileName, report));

                TxtStatus.Text = "PDF report exported successfully.";

                MessageBoxResult open = MessageBox.Show(
                    "PDF report created:\n" + dialog.FileName +
                    "\n\nOpen the PDF now?",
                    "Export Complete",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);

                if (open == MessageBoxResult.Yes)
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = dialog.FileName,
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception ex)
            {
                TxtStatus.Text = "PDF export failed: " + ex.Message;
                MessageBox.Show(
                    "The PDF could not be exported:\n" + ex.Message,
                    "Export Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                _exportInProgress = false;
                BtnExportPdf.IsEnabled = true;
            }
        }
    }
}

~~~~

## WifiHeatMap1/DashboardWindow.Planning.cs

~~~~csharp
﻿
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;

// FIX: Resolve the conflict between System.IO.Path
// and System.Windows.Shapes.Path.
using Path = System.IO.Path;

namespace WifiHeatMap1
{
    public partial class DashboardWindow
    {
        // ==========================================
        // PREDICTIVE PLANNING CANVAS
        // ==========================================

        private void PlanningCanvas_MouseLeftButtonDown(
            object sender,
            MouseButtonEventArgs e)
        {
            if (!HasFloorPlan ||
                ModalScalePrompt.Visibility ==
                    Visibility.Visible)
            {
                return;
            }

            Point point =
                e.GetPosition(PlanningCanvas);

            if (_isCalibrating)
            {
                BeginLine(PlanningCanvas, point, true);
            }
            else if (RadioDrawWalls.IsChecked == true)
            {
                BeginLine(PlanningCanvas, point, false);
            }
            else
            {
                PlaceRouter(point, true);
            }
        }


        // ==========================================
        // PLACE OR REPOSITION ROUTER
        // ==========================================

        private void PlaceRouter(
            Point position,
            bool changed)
        {
            _routerPosition = position;

            if (_routerMarker != null)
            {
                PlanningCanvas.Children.Remove(
                    _routerMarker);
            }

            Grid marker = new()
            {
                Width = 36,
                Height = 36
            };

            marker.Children.Add(new Ellipse
            {
                Fill = Brushes.DarkRed,
                Stroke = Brushes.White,
                StrokeThickness = 2.5
            });

            marker.Children.Add(new TextBlock
            {
                Text = "AP",
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 12,

                HorizontalAlignment =
                    HorizontalAlignment.Center,

                VerticalAlignment =
                    VerticalAlignment.Center
            });

            marker.ToolTip =
                "Virtual Wi-Fi router";

            marker.PreviewMouseLeftButtonDown +=
                (s, e) => e.Handled = true;

            _routerMarker = marker;

            Canvas.SetLeft(
                marker,
                position.X - 18);

            Canvas.SetTop(
                marker,
                position.Y - 18);

            PlanningCanvas.Children.Add(marker);

            if (changed)
            {
                MarkDirty(true);
            }

            UpdateCounters();
            RefreshCurrentOverlay(false);

            TxtStatus.Text =
                "Virtual router placed. Prediction updated.";
        }


        // ==========================================
        // GENERATE PREDICTIVE HEAT MAP
        // ==========================================

        private void BtnGeneratePrediction_Click(
            object sender,
            RoutedEventArgs e)
        {
            RefreshCurrentOverlay(true);
        }


        // ==========================================
        // CLEAR PREDICTIVE PLAN
        // ==========================================

        private void BtnClearPlanning_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_walls.Count == 0 &&
                !_routerPosition.HasValue)
            {
                return;
            }

            if (MessageBox.Show(
                "Delete the virtual router and all walls?",
                "Clear Prediction",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question)
                != MessageBoxResult.Yes)
            {
                return;
            }

            CancelCalibration();
            AbortDrawing();

            PlanningCanvas.Children.Clear();

            _walls.Clear();
            _routerPosition = null;
            _routerMarker = null;

            MarkDirty(true);

            UpdateCounters();
            RefreshCurrentOverlay(false);

            TxtStatus.Text =
                "Predictive plan cleared. " +
                "Live Survey remains unchanged.";
        }


        // ==========================================
        // RUN AUTOMATIC ROUTER OPTIMIZATION
        // ==========================================

        private async void BtnOptimize_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (!HasFloorPlan)
            {
                MessageBox.Show(
                    "Load a floor plan first.",
                    "No Floor Plan",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            string raw =
                TxtCoverageThreshold.Text.Trim()
                    .Replace(',', '.');

            if (!double.TryParse(
                    raw,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out double threshold) ||
                !double.IsFinite(threshold) ||
                threshold < -100 ||
                threshold > -30)
            {
                MessageBox.Show(
                    "Enter an RSSI target between " +
                    "-100 and -30 dBm.",
                    "Invalid Coverage Target",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            if (!_scaleCalibrated &&
                MessageBox.Show(
                    "The floor plan is not calibrated. " +
                    "Optimization may be misleading. " +
                    "Continue anyway?",
                    "Calibration Recommended",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning)
                != MessageBoxResult.Yes)
            {
                return;
            }

            if (_isOptimizing)
                return;

            ClearSuggestion();

            _isOptimizing = true;
            BtnOptimize.IsEnabled = false;

            TxtOptimizerResult.Text =
                "Evaluating candidate locations...";

            TxtStatus.Text =
                "Finding best virtual router location...";

            // Copy wall geometry before background work.
            List<WallSegment> snapshot =
                _walls.Select(
                    w => new WallSegment
                    {
                        Start = w.Start,
                        End = w.End,
                        Material = w.Material,

                        CustomAttenuationDb =
                            w.CustomAttenuationDb
                    }).ToList();

            double width = PlanningCanvas.Width;
            double height = PlanningCanvas.Height;
            double scale = _mapUnitsPerMeter;

            Point? current = _routerPosition;
            BitmapImage floorPlanSnapshot = _floorPlan!;
            int revision = _planningRevision;
            var approvedMask = _reviewedMaskRevision == revision ? _reviewedMask : null;

            try
            {
                RouterOptimizationResult result =
                    await Task.Run(
                        () => RouterOptimizer.FindBest(
                            width,
                            height,
                            snapshot,
                            scale,
                            threshold,
                            current,
                            floorPlanSnapshot, approvedMask));

                // Do not apply an outdated result.
                if (revision != _planningRevision ||
                    !HasFloorPlan)
                {
                    TxtOptimizerResult.Text =
                        "Plan changed. Run optimization again.";

                    return;
                }

                _suggestion = result;

                AddSuggestionMarker(
                    result.BestPosition);

                BtnAcceptBest.IsEnabled = true;

                string before =
                    result.PreviousCoveragePercent.HasValue
                        ? $"Current: " +
                          $"{result.PreviousCoveragePercent.Value:F1}% | "
                        : "No current router | ";

                TxtOptimizerResult.Text =
                    before +
                    $"Suggested: {result.BestCoveragePercent:F1}% " +
                    $"covered at {threshold:F0} dBm. " +
                    $"Checked {result.CandidateCount} locations. " + result.DetectionMode;

                TxtStatus.Text =
                    "Green marker shows suggested router " +
                    "position. Click Apply to use it.";
            }
            catch (Exception ex)
            {
                TxtOptimizerResult.Text =
                    "Optimization failed: " +
                    ex.Message;
            }
            finally
            {
                _isOptimizing = false;
                BtnOptimize.IsEnabled = true;
            }
        }


        // ==========================================
        // APPLY OPTIMIZER RECOMMENDATION
        // ==========================================

        private void BtnAcceptBest_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_suggestion == null)
                return;

            Point best = _suggestion.BestPosition;
            double score =
                _suggestion.BestCoveragePercent;

            // Moves the actual simulated router.
            PlaceRouter(best, true);

            RadioPlaceAp.IsChecked = true;

            TxtOptimizerResult.Text =
                $"Applied suggested router position " +
                $"({score:F1}% modeled coverage).";
        }


        // ==========================================
        // DRAW SUGGESTED ROUTER MARKER
        // ==========================================

        private void AddSuggestionMarker(Point position)
        {
            Grid marker = new()
            {
                Width = 40,
                Height = 40
            };

            marker.Children.Add(new Ellipse
            {
                Fill = Brushes.ForestGreen,
                Stroke = Brushes.White,
                StrokeThickness = 3
            });

            marker.Children.Add(new TextBlock
            {
                Text = "BEST",
                Foreground = Brushes.White,
                FontSize = 9,
                FontWeight = FontWeights.Bold,

                HorizontalAlignment =
                    HorizontalAlignment.Center,

                VerticalAlignment =
                    VerticalAlignment.Center
            });

            marker.IsHitTestVisible = false;

            marker.ToolTip =
                "Suggested router position " +
                "(not applied yet)";

            Canvas.SetLeft(
                marker,
                position.X - 20);

            Canvas.SetTop(
                marker,
                position.Y - 20);

            PlanningCanvas.Children.Add(marker);

            _suggestionMarker = marker;
        }


        // ==========================================
        // INVALIDATE OLD OPTIMIZATION RESULT
        // ==========================================

        private void ClearSuggestion()
        {
            if (PlanningCanvas != null &&
                _suggestionMarker != null)
            {
                PlanningCanvas.Children.Remove(
                    _suggestionMarker);
            }

            _suggestionMarker = null;
            _suggestion = null;

            if (BtnAcceptBest != null)
            {
                BtnAcceptBest.IsEnabled = false;
            }

            if (TxtOptimizerResult != null)
            {
                TxtOptimizerResult.Text =
                    "Run optimization to compare coverage.";
            }
        }


        // ==========================================
        // BEGIN WALL OR CALIBRATION LINE
        // ==========================================

        private void BeginLine(
            Canvas canvas,
            Point start,
            bool calibration)
        {
            AbortDrawing();

            _isDrawing = true;
            _drawingCanvas = canvas;
            _dragStart = start;

            _previewLine = new Line
            {
                X1 = start.X,
                Y1 = start.Y,
                X2 = start.X,
                Y2 = start.Y,

                Stroke = calibration
                    ? Brushes.Magenta
                    : GetWallColor(),

                StrokeThickness =
                    calibration ? 3 : 4,

                IsHitTestVisible = false
            };

            if (calibration)
            {
                _previewLine.StrokeDashArray =
                    new DoubleCollection { 5, 3 };
            }

            canvas.Children.Add(_previewLine);
            canvas.CaptureMouse();
        }


        // ==========================================
        // UPDATE LINE WHILE DRAGGING
        // ==========================================

        private void MapCanvas_MouseMove(
            object sender,
            MouseEventArgs e)
        {
            if (!_isDrawing ||
                _drawingCanvas == null ||
                _previewLine == null ||
                !ReferenceEquals(sender, _drawingCanvas))
            {
                return;
            }

            Point p = ClampToCanvas(
                e.GetPosition(_drawingCanvas),
                _drawingCanvas);

            _previewLine.X2 = p.X;
            _previewLine.Y2 = p.Y;
        }


        // ==========================================
        // FINISH WALL OR CALIBRATION LINE
        // ==========================================

        private void MapCanvas_MouseLeftButtonUp(
            object sender,
            MouseButtonEventArgs e)
        {
            if (!_isDrawing ||
                _drawingCanvas == null ||
                _previewLine == null ||
                !ReferenceEquals(sender, _drawingCanvas))
            {
                return;
            }

            Canvas canvas = _drawingCanvas;
            Line line = _previewLine;

            Point end = ClampToCanvas(
                e.GetPosition(canvas),
                canvas);

            line.X2 = end.X;
            line.Y2 = end.Y;

            _isDrawing = false;
            _drawingCanvas = null;
            _previewLine = null;

            if (canvas.IsMouseCaptured)
            {
                canvas.ReleaseMouseCapture();
            }

            double length =
                (end - _dragStart).Length;

            if (length <= 5)
            {
                canvas.Children.Remove(line);

                TxtStatus.Text =
                    "Line too short. Drag farther.";

                return;
            }

            // CALIBRATION

            if (_isCalibrating)
            {
                _calibrationCanvas = canvas;
                _calibrationLine = line;
                _calibrationLineLength = length;

                ModalScalePrompt.Visibility =
                    Visibility.Visible;

                TxtMetersInput.Focus();
                TxtMetersInput.SelectAll();

                return;
            }

            // WALL DRAWING IS PREDICTIVE ONLY

            if (!ReferenceEquals(
                    canvas,
                    PlanningCanvas) ||
                RadioDrawWalls.IsChecked != true)
            {
                canvas.Children.Remove(line);
                return;
            }

            WallMaterial material =
                GetWallMaterial();

            double customLoss = 3.0;

            if (material == WallMaterial.Custom)
            {
                string raw =
                    TxtCustomDb.Text.Trim()
                        .Replace(',', '.');

                if (!double.TryParse(
                        raw,
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out customLoss) ||
                    !double.IsFinite(customLoss) ||
                    customLoss < 0 ||
                    customLoss > 100)
                {
                    canvas.Children.Remove(line);

                    MessageBox.Show(
                        "Custom wall loss must be " +
                        "between 0 and 100 dB.",
                        "Invalid Wall Loss",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);

                    return;
                }
            }

            WallSegment wall = new()
            {
                Start = _dragStart,
                End = end,
                Material = material,

                CustomAttenuationDb =
                    customLoss
            };

            _walls.Add(wall);

            MarkDirty(true);
            UpdateCounters();
            RefreshCurrentOverlay(false);

            TxtStatus.Text =
                $"Added {material} wall " +
                $"({_walls.Count} walls total).";
        }


        // ==========================================
        // RESTORE SAVED WALL VISUAL
        // ==========================================

        private void AddWallVisual(WallSegment wall)
        {
            Line line = new()
            {
                X1 = wall.Start.X,
                Y1 = wall.Start.Y,

                X2 = wall.End.X,
                Y2 = wall.End.Y,

                Stroke = WallColor(wall.Material),
                StrokeThickness = 4,

                IsHitTestVisible = false
            };

            PlanningCanvas.Children.Add(line);
        }


        // ==========================================
        // CLAMP MOUSE POSITION
        // ==========================================

        private static Point ClampToCanvas(
            Point p,
            Canvas canvas)
        {
            return new Point(
                Math.Clamp(p.X, 0, canvas.Width),
                Math.Clamp(p.Y, 0, canvas.Height));
        }


        // ==========================================
        // CANCEL INCOMPLETE LINE
        // ==========================================

        private void AbortDrawing()
        {
            if (_drawingCanvas != null)
            {
                if (_previewLine != null)
                {
                    _drawingCanvas.Children.Remove(
                        _previewLine);
                }

                if (_drawingCanvas.IsMouseCaptured)
                {
                    _drawingCanvas.ReleaseMouseCapture();
                }
            }

            _isDrawing = false;
            _previewLine = null;
            _drawingCanvas = null;
        }


        // ==========================================
        // WALL MATERIAL AND COLOR
        // ==========================================

        private WallMaterial GetWallMaterial()
        {
            if (CmbWallMaterial.SelectedItem
                    is ComboBoxItem item &&
                Enum.TryParse(
                    item.Tag?.ToString(),
                    out WallMaterial result))
            {
                return result;
            }

            return WallMaterial.Drywall;
        }

        private Brush GetWallColor()
        {
            return WallColor(GetWallMaterial());
        }

        private static Brush WallColor(
            WallMaterial material)
        {
            return material switch
            {
                WallMaterial.Glass =>
                    Brushes.LightBlue,

                WallMaterial.Brick =>
                    Brushes.Orange,

                WallMaterial.Concrete =>
                    Brushes.Red,

                WallMaterial.Custom =>
                    Brushes.MediumPurple,

                _ => Brushes.Gold
            };
        }


        // ==========================================
        // START SHARED DISTANCE CALIBRATION
        // ==========================================

        private void BtnCalibrate_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (!HasFloorPlan)
            {
                MessageBox.Show(
                    "Load a floor plan first.",
                    "No Floor Plan",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            if (_isCalibrating)
            {
                CancelCalibration();

                TxtStatus.Text =
                    "Calibration canceled; " +
                    "existing scale kept.";

                return;
            }

            AbortDrawing();

            _isCalibrating = true;

            BtnCalibrate.Content =
                "Cancel Calibration";

            TxtStatus.Text =
                "Drag along a known distance " +
                "on the floor plan.";

            TxtMapHint.Text =
                "CALIBRATION: Drag across a known length.";
        }


        // ==========================================
        // APPLY CALIBRATED SCALE
        // ==========================================

        private void BtnApplyScale_Click(
            object sender,
            RoutedEventArgs e)
        {
            string raw =
                TxtMetersInput.Text.Trim()
                    .Replace(',', '.');

            if (!double.TryParse(
                    raw,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out double meters) ||
                !double.IsFinite(meters) ||
                meters <= 0)
            {
                MessageBox.Show(
                    "Enter a positive distance in meters.",
                    "Invalid Distance",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            double scale =
                _calibrationLineLength / meters;

            if (!double.IsFinite(scale) ||
                scale <= 0 ||
                scale > 100000)
            {
                MessageBox.Show(
                    "The resulting scale is invalid.",
                    "Invalid Scale",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            _mapUnitsPerMeter = scale;
            _scaleCalibrated = true;

            CancelCalibration();

            UpdateScaleLabel();
            MarkDirty(true);
            RefreshCurrentOverlay(false);

            TxtStatus.Text =
                $"Calibrated: {_mapUnitsPerMeter:F1} " +
                "map units per meter.";
        }


        // ==========================================
        // CANCEL CALIBRATION
        // ==========================================

        private void BtnCancelScale_Click(
            object sender,
            RoutedEventArgs e)
        {
            CancelCalibration();

            TxtStatus.Text =
                "Calibration canceled. Existing scale kept.";
        }

        private void CancelCalibration()
        {
            if (_isDrawing)
                AbortDrawing();

            if (_calibrationCanvas != null &&
                _calibrationLine != null)
            {
                _calibrationCanvas.Children.Remove(
                    _calibrationLine);
            }

            _calibrationCanvas = null;
            _calibrationLine = null;

            _calibrationLineLength = 0;
            _isCalibrating = false;

            if (ModalScalePrompt != null)
            {
                ModalScalePrompt.Visibility =
                    Visibility.Collapsed;
            }

            if (BtnCalibrate != null)
            {
                BtnCalibrate.Content =
                    "Calibrate Distance";
            }
        }


    }
}
~~~~

## WifiHeatMap1/DashboardWindow.Projects.cs

~~~~csharp
﻿
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;

// FIX: Resolve the conflict between System.IO.Path
// and System.Windows.Shapes.Path.
using Path = System.IO.Path;

namespace WifiHeatMap1
{
    public partial class DashboardWindow
    {
        // ==========================================
        // SAVE PROJECT / SAVE AS
        // ==========================================

        private void BtnSaveProject_Click(
            object sender,
            RoutedEventArgs e)
        {
            SaveProject(false);
        }

        private void BtnSaveAs_Click(
            object sender,
            RoutedEventArgs e)
        {
            SaveProject(true);
        }

        private bool SaveProject(bool saveAs)
        {
            if (_floorPlanBytes == null)
            {
                MessageBox.Show(
                    "Load a floor plan before saving.",
                    "Nothing to Save",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return false;
            }

            string? path = _projectPath;

            if (saveAs || string.IsNullOrWhiteSpace(path))
            {
                SaveFileDialog dialog = new()
                {
                    Title = "Save WiFi Heat Map project",

                    Filter =
                        "WiFi Heat Map Project (*.wifimap)|" +
                        "*.wifimap",

                    DefaultExt = ".wifimap",
                    AddExtension = true,

                    FileName = _projectPath == null
                        ? "My WiFi Map.wifimap"
                        : Path.GetFileName(_projectPath)
                };

                if (dialog.ShowDialog() != true)
                    return false;

                path = dialog.FileName;
            }

            try
            {
                WifiMapProject data = CaptureProject();

                ProjectStorage.Save(
                    path!,
                    data,
                    _floorPlanBytes);

                _projectPath = path;
                _serverProjectId = null;
                _serverProjectName = null;
                _isDirty = false;

                UpdateProjectLabel();

                TxtStatus.Text =
                    "Project saved: " +
                    Path.GetFileName(path);

                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Could not save project:\n" +
                    ex.Message,
                    "Save Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);

                return false;
            }
        }


        // ==========================================
        // OPEN PROJECT
        // ==========================================

        private void BtnOpenProject_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (!ConfirmDiscard())
                return;

            OpenFileDialog dialog = new()
            {
                Title = "Open WiFi Heat Map project",

                Filter =
                    "WiFi Heat Map Project (*.wifimap)|" +
                    "*.wifimap"
            };

            if (dialog.ShowDialog() != true)
                return;

            try
            {
                // Validate before changing current work.
                LoadedWifiMapProject loaded =
                    ProjectStorage.Load(dialog.FileName);

                ApplyLoadedProject(loaded, dialog.FileName, null, null);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Could not open project:\n" +
                    ex.Message,
                    "Open Project Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }


        private WifiMapProject CaptureProject()
        {
            return new WifiMapProject()
            {
                FloorPlanFileName = _floorPlanFileName,

                MapUnitsPerMeter = _mapUnitsPerMeter,
                ScaleCalibrated = _scaleCalibrated,

                SurveyBssid = _surveyBssid,
                SurveySsid = _surveySsid,

                RouterPosition = _routerPosition.HasValue
                    ? MapPointData.FromPoint(
                        _routerPosition.Value)
                    : null,

                ShowPredictiveWorkspace =
                    !IsSurveyActive,

                Samples = _samples.Select(
                    s => new SurveySampleData
                    {
                        X = s.Position.X,
                        Y = s.Position.Y,
                        Rssi = s.Rssi
                    }).ToList(),

                Walls = _walls.Select(
                    w => new WallData
                    {
                        X1 = w.Start.X,
                        Y1 = w.Start.Y,
                        X2 = w.End.X,
                        Y2 = w.End.Y,

                        Material = w.Material.ToString(),

                        CustomAttenuationDb =
                            w.CustomAttenuationDb
                    }).ToList()
            };
        }

        private void ApplyLoadedProject(LoadedWifiMapProject loaded, string? localPath, long? serverId, string? serverName)
        {
            BitmapImage image = DecodeImage(
                loaded.FloorPlanBytes);

            ValidatePositions(
                loaded.Project,
                image.Width,
                image.Height);

            // Everything was decoded successfully.
            ResetBothWorkflows();

            _floorPlan = image;
            _floorPlanBytes = loaded.FloorPlanBytes;

            _floorPlanFileName = Path.GetFileName(
                loaded.Project.FloorPlanFileName);

            _mapUnitsPerMeter =
                loaded.Project.MapUnitsPerMeter;

            _scaleCalibrated =
                loaded.Project.ScaleCalibrated;

            ConfigureFloorPlan(image);

            // Restore the network identity.
            _surveyBssid =
                loaded.Project.SurveyBssid;

            _surveySsid =
                loaded.Project.SurveySsid;

            RestoreSavedNetwork();

            // Restore actual RSSI samples.
            foreach (SurveySampleData s
                     in loaded.Project.Samples)
            {
                Point position = new Point(s.X, s.Y);

                _samples.Add(new SamplePoint
                {
                    Position = position,
                    Rssi = s.Rssi
                });

                AddSurveyMarker(
                    _samples.Count,
                    position,
                    s.Rssi,
                    _surveySsid ?? "Saved network",
                    _surveyBssid ?? "");
            }

            // Restore walls and materials.
            foreach (WallData w
                     in loaded.Project.Walls)
            {
                WallMaterial material =
                    Enum.Parse<WallMaterial>(
                        w.Material);

                WallSegment segment = new()
                {
                    Start = new Point(w.X1, w.Y1),
                    End = new Point(w.X2, w.Y2),

                    Material = material,

                    CustomAttenuationDb =
                        w.CustomAttenuationDb
                };

                _walls.Add(segment);
                AddWallVisual(segment);
            }

            // Restore the virtual router.
            if (loaded.Project.RouterPosition != null)
            {
                PlaceRouter(
                    loaded.Project.RouterPosition.ToPoint(),
                    false);
            }

            // Restore the last selected workspace.
            ModeTabs.SelectedItem =
                loaded.Project.ShowPredictiveWorkspace
                    ? TabPlanning
                    : TabSurvey;

            UpdateScaleLabel();
            UpdateCounters();
            RefreshCurrentOverlay(false);

            _projectPath = localPath;
            _serverProjectId = serverId;
            _serverProjectName = serverName;
            _isDirty = false;

            UpdateProjectLabel();

            TxtStatus.Text =
                "Opened " +
                (serverName ?? Path.GetFileName(localPath));
        }

        private void BtnServerProjects_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var manager = new ServerProjectsWindow(
                    _floorPlanBytes == null ? null : CaptureProject(),
                    _floorPlanBytes, _serverProjectId) { Owner = this };
                manager.ShowDialog();

                if (manager.SavedCurrentId is long saved)
                {
                    _serverProjectId = saved;
                    _serverProjectName = manager.SavedCurrentName;
                    _projectPath = null;
                    _isDirty = false;
                    UpdateProjectLabel();
                    TxtStatus.Text = "Project saved on server.";
                }
                if (manager.DeletedCurrent && manager.SavedCurrentId is null)
                {
                    _serverProjectId = null;
                    _serverProjectName = null;
                    MarkDirty();
                }
                if (manager.RenamedCurrentName is string renamed && _serverProjectId != null)
                {
                    _serverProjectName = renamed;
                    UpdateProjectLabel();
                }

                if (manager.OpenedProject is not null && ConfirmDiscard())
                    ApplyLoadedProject(manager.OpenedProject, null, manager.OpenedId, manager.OpenedName);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Server project error: " + ex.Message, "Server Projects",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ==========================================
        // VALIDATE LOADED MAP OBJECT POSITIONS
        // ==========================================

        private static void ValidatePositions(
            WifiMapProject project,
            double width,
            double height)
        {
            static bool Inside(
                double x,
                double y,
                double w,
                double h)
            {
                return x >= 0 &&
                       y >= 0 &&
                       x <= w &&
                       y <= h;
            }

            foreach (SurveySampleData s in project.Samples)
            {
                if (!Inside(
                    s.X, s.Y, width, height))
                {
                    throw new InvalidDataException(
                        "A measurement is outside the floor plan.");
                }
            }

            foreach (WallData wall in project.Walls)
            {
                if (!Inside(
                        wall.X1,
                        wall.Y1,
                        width,
                        height) ||
                    !Inside(
                        wall.X2,
                        wall.Y2,
                        width,
                        height))
                {
                    throw new InvalidDataException(
                        "A wall is outside the floor plan.");
                }
            }

            if (project.RouterPosition != null &&
                !Inside(
                    project.RouterPosition.X,
                    project.RouterPosition.Y,
                    width,
                    height))
            {
                throw new InvalidDataException(
                    "The router is outside the floor plan.");
            }
        }


        // ==========================================
        // RESTORE SAVED NETWORK SELECTION
        // ==========================================

        private void RestoreSavedNetwork()
        {
            CmbSelectedNetwork.Items.Clear();

            if (string.IsNullOrWhiteSpace(_surveyBssid))
                return;

            ComboBoxItem saved = new()
            {
                Content =
                    $"{_surveySsid ?? "Saved AP"} | " +
                    $"{_surveyBssid} (saved)",

                Tag = _surveyBssid
            };

            CmbSelectedNetwork.Items.Add(saved);

            CmbSelectedNetwork.SelectedItem = saved;
        }


    }
}

~~~~

## WifiHeatMap1/DashboardWindow.Survey.cs

~~~~csharp
﻿
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;

// FIX: Resolve the conflict between System.IO.Path
// and System.Windows.Shapes.Path.
using Path = System.IO.Path;

namespace WifiHeatMap1
{
    public partial class DashboardWindow
    {
        // ==========================================
        // SCAN WIFI NETWORKS
        // ==========================================

        private bool _scanBusy;
        private int _surveyRevision;

        /// <summary>Scans native Wi-Fi on a background thread, then updates the access-point list.</summary>
        private async void BtnRefreshNetworks_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_scanBusy) return;
            _scanBusy = true;
            int revision = _surveyRevision;
            string? previous =
                (CmbSelectedNetwork.SelectedItem
                    as ComboBoxItem)?.Tag?.ToString();

            TxtStatus.Text = "Scanning Wi-Fi networks...";
            try
            {
                var networks = await Task.Run(() => _wifiScanner.ScanNetworks());
                if (revision != _surveyRevision || !IsLoaded) return;
                CmbSelectedNetwork.Items.Clear();
                HashSet<string> seen = new(
                    StringComparer.OrdinalIgnoreCase);

                ComboBoxItem? preferred = null;

                foreach (AccessPointInfo ap
                         in networks)
                {
                    if (string.IsNullOrWhiteSpace(ap.Bssid) ||
                        !seen.Add(ap.Bssid))
                    {
                        continue;
                    }

                    string ssid =
                        string.IsNullOrWhiteSpace(ap.Ssid)
                            ? "[Hidden network]"
                            : ap.Ssid;

                    ComboBoxItem item = new()
                    {
                        Content =
                            $"{ssid} | {ap.Rssi} dBm | " +
                            $"{ap.Bssid}",

                        Tag = ap.Bssid,

                        ToolTip =
                            $"SSID: {ssid}\n" +
                            $"BSSID: {ap.Bssid}\n" +
                            $"RSSI: {ap.Rssi} dBm"
                    };

                    CmbSelectedNetwork.Items.Add(item);

                    if (string.Equals(
                        ap.Bssid,
                        previous ?? _surveyBssid,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        preferred = item;
                    }
                }

                if (preferred != null)
                {
                    CmbSelectedNetwork.SelectedItem =
                        preferred;
                }

                TxtStatus.Text =
                    CmbSelectedNetwork.Items.Count > 0
                        ? $"Found {CmbSelectedNetwork.Items.Count} " +
                          "access points. Select one."
                        : "No access points detected. " +
                          "Check Wi-Fi and Windows location permissions.";
            }
            catch (Exception ex)
            {
                TxtStatus.Text =
                    "Wi-Fi scan failed: " + ex.Message;
            }
            finally { _scanBusy = false; }
        }


        // ==========================================
        // LIVE SURVEY CANVAS
        // ==========================================

        private void SurveyCanvas_MouseLeftButtonDown(
            object sender,
            MouseButtonEventArgs e)
        {
            if (!HasFloorPlan ||
                ModalScalePrompt.Visibility ==
                    Visibility.Visible)
            {
                return;
            }

            Point point =
                e.GetPosition(SurveyCanvas);

            if (_isCalibrating)
            {
                BeginLine(SurveyCanvas, point, true);
            }
            else
            {
                RecordSurveyPoint(point);
            }
        }


        // ==========================================
        // RECORD REAL RSSI SAMPLE
        // ==========================================

        /// <summary>Records a sample for the selected BSSID without blocking the UI thread.</summary>
        private async void RecordSurveyPoint(Point position)
        {
            if (_scanBusy) return;
            if (CmbSelectedNetwork.SelectedItem
                    is not ComboBoxItem selected ||
                selected.Tag is not string bssid ||
                string.IsNullOrWhiteSpace(bssid))
            {
                MessageBox.Show(
                    "Select an access point first.",
                    "No Network",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            if (_samples.Count > 0 &&
                !string.Equals(
                    _surveyBssid,
                    bssid,
                    StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(
                    "This survey contains readings " +
                    "from another BSSID. Clear Measurements " +
                    "before switching.",
                    "Different Access Point",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            _scanBusy = true;
            int revision = _surveyRevision;
            TxtStatus.Text = "Measuring signal strength...";
            try
            {
                var networks = await Task.Run(() => _wifiScanner.ScanNetworks());
                if (revision != _surveyRevision || !IsLoaded ||
                    ((CmbSelectedNetwork.SelectedItem as ComboBoxItem)?.Tag as string) != bssid) return;
                AccessPointInfo? ap =
                    networks
                        .FirstOrDefault(
                            n => string.Equals(
                                n.Bssid,
                                bssid,
                                StringComparison.OrdinalIgnoreCase));

                if (ap == null)
                {
                    TxtStatus.Text =
                        "Selected access point not found. " +
                        "Refresh the list.";

                    return;
                }

                if (ap.Rssi >= 0 || ap.Rssi < -120)
                {
                    TxtStatus.Text =
                        "Invalid RSSI; no sample recorded.";

                    return;
                }

                _samples.Add(new SamplePoint
                {
                    Position = position,
                    Rssi = ap.Rssi
                });

                _surveyBssid = bssid;
                _surveySsid = ap.Ssid;

                AddSurveyMarker(
                    _samples.Count,
                    position,
                    ap.Rssi,
                    ap.Ssid,
                    bssid);

                MarkDirty();
                UpdateCounters();
                RefreshCurrentOverlay(false);

                TxtStatus.Text =
                    _samples.Count < 3
                        ? $"Recorded {ap.Rssi} dBm. " +
                          $"{3 - _samples.Count} more for IDW."
                        : $"Recorded {ap.Rssi} dBm. " +
                          $"IDW updated ({_samples.Count} points).";
            }
            catch (Exception ex)
            {
                TxtStatus.Text =
                    "Measurement failed: " +
                    ex.Message;
            }
            finally { _scanBusy = false; }
        }


        // ==========================================
        // DRAW A SURVEY MARKER
        // ==========================================

        private void AddSurveyMarker(
            int number,
            Point position,
            double rssi,
            string ssid,
            string bssid)
        {
            Grid marker = new()
            {
                Width = 24,
                Height = 24
            };

            marker.Children.Add(new Ellipse
            {
                Fill = Brushes.DeepSkyBlue,
                Stroke = Brushes.White,
                StrokeThickness = 2
            });

            marker.Children.Add(new TextBlock
            {
                Text = number.ToString(),
                Foreground = Brushes.Black,
                FontWeight = FontWeights.Bold,
                FontSize = 11,

                HorizontalAlignment =
                    HorizontalAlignment.Center,

                VerticalAlignment =
                    VerticalAlignment.Center
            });

            marker.ToolTip =
                $"Sample {number}\n" +
                $"SSID: {ssid}\n" +
                $"BSSID: {bssid}\n" +
                $"RSSI: {rssi} dBm";

            marker.PreviewMouseLeftButtonDown +=
                (s, args) => args.Handled = true;

            Canvas.SetLeft(
                marker,
                position.X - 12);

            Canvas.SetTop(
                marker,
                position.Y - 12);

            SurveyCanvas.Children.Add(marker);
        }


        // ==========================================
        // GENERATE LIVE SURVEY HEAT MAP
        // ==========================================

        private void BtnGenerateSurvey_Click(
            object sender,
            RoutedEventArgs e)
        {
            RefreshCurrentOverlay(true);
        }


        // ==========================================
        // CLEAR LIVE SURVEY
        // ==========================================

        private void BtnClearSurvey_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_samples.Count == 0)
                return;

            if (MessageBox.Show(
                "Delete all survey measurements?",
                "Clear Survey",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question)
                != MessageBoxResult.Yes)
            {
                return;
            }

            CancelCalibration();

            SurveyCanvas.Children.Clear();

            _surveyRevision++;
            _samples.Clear();
            _surveyBssid = null;
            _surveySsid = null;

            MarkDirty();

            UpdateCounters();
            RefreshCurrentOverlay(false);

            TxtStatus.Text =
                "Survey cleared. Predictive plan " +
                "remains unchanged.";
        }


    }
}

~~~~

## WifiHeatMap1/DashboardWindow.xaml

~~~~xml
﻿<Window x:Class="WifiHeatMap1.DashboardWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="WiFi Heat Map | Network Analysis Studio"
        Width="1320" Height="830" MinWidth="1000" MinHeight="650"
        WindowStartupLocation="CenterScreen" Closing="DashboardWindow_Closing"
        Background="#0C1624" FontFamily="Segoe UI">

    <Window.Resources>
        <Style x:Key="PrimaryButton" TargetType="Button">
            <Setter Property="Height" Value="38"/>
            <Setter Property="Background" Value="#14867F"/>
            <Setter Property="Foreground" Value="White"/>
            <Setter Property="FontWeight" Value="SemiBold"/>
            <Setter Property="BorderThickness" Value="0"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="Padding" Value="10,0"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Border x:Name="Surface" Background="{TemplateBinding Background}"
                                Padding="{TemplateBinding Padding}" CornerRadius="8">
                            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="Surface" Property="Opacity" Value="0.84"/>
                            </Trigger>
                            <Trigger Property="IsEnabled" Value="False">
                                <Setter TargetName="Surface" Property="Opacity" Value="0.44"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style x:Key="SecondaryButton" TargetType="Button"
               BasedOn="{StaticResource PrimaryButton}">
            <Setter Property="Background" Value="#294156"/>
        </Style>
        <Style x:Key="WarnButton" TargetType="Button"
               BasedOn="{StaticResource PrimaryButton}">
            <Setter Property="Background" Value="#543640"/>
            <Setter Property="Foreground" Value="#FFD7D9"/>
        </Style>
        <Style x:Key="ToolChoice" TargetType="RadioButton">
            <Setter Property="Foreground" Value="#E1EBF2"/>
            <Setter Property="FontSize" Value="13"/>
            <Setter Property="Margin" Value="0,0,0,10"/>
            <Setter Property="Cursor" Value="Hand"/>
        </Style>
        <Style x:Key="SectionTitle" TargetType="TextBlock">
            <Setter Property="Foreground" Value="#85ADC0"/>
            <Setter Property="FontSize" Value="10"/>
            <Setter Property="FontWeight" Value="Bold"/>
            <Setter Property="Margin" Value="0,0,0,9"/>
        </Style>
        <Style TargetType="TabItem">
            <Setter Property="Background" Value="#21364B"/>
            <Setter Property="Foreground" Value="#BFD0DD"/>
            <Setter Property="FontWeight" Value="SemiBold"/>
            <Setter Property="FontSize" Value="12"/>
            <Setter Property="Padding" Value="13,11"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="TabItem">
                        <Border x:Name="TabBorder" Background="{TemplateBinding Background}"
                                Padding="{TemplateBinding Padding}" Margin="0,0,5,0"
                                CornerRadius="8,8,0,0">
                            <ContentPresenter ContentSource="Header" HorizontalAlignment="Center"/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsSelected" Value="True">
                                <Setter TargetName="TabBorder" Property="Background" Value="#157C77"/>
                                <Setter Property="Foreground" Value="White"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
    </Window.Resources>

    <Grid>
        <Grid.RowDefinitions>
            <RowDefinition Height="70"/>
            <RowDefinition Height="*"/>
        </Grid.RowDefinitions>
        <Grid.ColumnDefinitions>
            <ColumnDefinition Width="325"/>
            <ColumnDefinition Width="*"/>
        </Grid.ColumnDefinitions>

        <!-- Header -->
        <Border Grid.Row="0" Grid.ColumnSpan="2" Background="#111F30"
                BorderBrush="#304357" BorderThickness="0,0,0,1">
            <Grid Margin="24,0">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="Auto"/>
                </Grid.ColumnDefinitions>
                <StackPanel Orientation="Horizontal" VerticalAlignment="Center">
                    <Border Background="#164E56" CornerRadius="10"
                            Width="43" Height="43" Margin="0,0,13,0">
                        <TextBlock Text="◉" Foreground="#62E1D2" FontSize="26"
                                   HorizontalAlignment="Center" VerticalAlignment="Center"/>
                    </Border>
                    <StackPanel VerticalAlignment="Center">
                        <TextBlock Text="WiFi Heat Map" Foreground="White"
                                   FontWeight="Bold" FontSize="20"/>
                        <TextBlock Text="NETWORK ANALYSIS STUDIO"
                                   Foreground="#9AB1C2" FontSize="10"/>
                    </StackPanel>
                </StackPanel>
                <Button x:Name="BtnUserManual" Grid.Column="1" Content="?  User Manual"
                        Width="150" Style="{StaticResource SecondaryButton}"
                        Click="BtnUserManual_Click" VerticalAlignment="Center"/>
            </Grid>
        </Border>

        <!-- Sidebar -->
        <Border Grid.Row="1" Grid.Column="0" Background="#152335"
                BorderBrush="#304357" BorderThickness="0,0,1,0">
            <Grid>
                <Grid.RowDefinitions>
                    <RowDefinition Height="Auto"/>
                    <RowDefinition Height="*"/>
                    <RowDefinition Height="Auto"/>
                </Grid.RowDefinitions>

                <!-- Project actions: work with both independent canvases -->
                <StackPanel Grid.Row="0" Margin="17,15,17,12">
                    <TextBlock Text="PROJECT" Style="{StaticResource SectionTitle}"/>
                    <Grid>
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*"/>
                            <ColumnDefinition Width="9"/>
                            <ColumnDefinition Width="*"/>
                        </Grid.ColumnDefinitions>
                        <Button x:Name="BtnOpenProject" Content="Open Project"
                                Style="{StaticResource SecondaryButton}"
                                Click="BtnOpenProject_Click"/>
                        <Button x:Name="BtnSaveProject" Grid.Column="2" Content="Save Project"
                                Style="{StaticResource PrimaryButton}"
                                Click="BtnSaveProject_Click"/>
                    </Grid>
                    <Grid Margin="0,8,0,9">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*"/>
                            <ColumnDefinition Width="Auto"/>
                        </Grid.ColumnDefinitions>
                        <TextBlock x:Name="TxtProjectName" Text="Untitled project"
                                   Foreground="#BFD3E0" FontSize="11" VerticalAlignment="Center"
                                   TextTrimming="CharacterEllipsis"/>
                        <Button x:Name="BtnSaveAs" Grid.Column="1" Content="Save As…"
                                Margin="8,0,0,0" Height="27" FontSize="11"
                                Style="{StaticResource SecondaryButton}" Click="BtnSaveAs_Click"/>
                    </Grid>

                    <Button Content="Server Projects" Margin="0,0,0,8"
                            Style="{StaticResource SecondaryButton}" Click="BtnServerProjects_Click"/>

                    <!-- New PDF export: never changes or replaces the project file -->
                    <Button x:Name="BtnExportPdf" Content="Export PDF Report"
                            Background="#315E79" Margin="0,0,0,12"
                            Style="{StaticResource PrimaryButton}"
                            Click="BtnExportPdf_Click"/>

                    <Button x:Name="BtnLoadMap" Content="+  Load Floor Plan"
                            Style="{StaticResource SecondaryButton}" Click="BtnLoadMap_Click"/>
                    <Border Margin="0,10,0,8" Padding="10" CornerRadius="8"
                            Background="#1B3043">
                        <TextBlock x:Name="TxtScaleDisplay"
                                   Text="Scale: 35.0 map units/m (default)"
                                   TextWrapping="Wrap" FontSize="12" Foreground="#78DFCD"/>
                    </Border>
                    <Button x:Name="BtnCalibrate" Content="Calibrate Distance"
                            Style="{StaticResource SecondaryButton}" Click="BtnCalibrate_Click"/>
                </StackPanel>

                <!-- Workspaces -->
                <TabControl x:Name="ModeTabs" Grid.Row="1" Margin="12,0,12,0"
                            SelectedIndex="0" Background="#152335" BorderThickness="0"
                            SelectionChanged="ModeTabs_SelectionChanged">
                    <TabItem x:Name="TabSurvey" Header="LIVE SURVEY">
                        <ScrollViewer VerticalScrollBarVisibility="Auto"
                                      HorizontalScrollBarVisibility="Disabled"
                                      Background="#152335">
                            <StackPanel Margin="6,17,6,20">
                                <TextBlock Text="Real Wi-Fi coverage" Foreground="White"
                                           FontWeight="SemiBold" FontSize="17"/>
                                <TextBlock Margin="0,6,0,16" Foreground="#B4C8D6"
                                           FontSize="12" TextWrapping="Wrap"
                                           Text="Measure actual signal strength on your floor plan. The IDW map uses only real measurements."/>
                                <TextBlock Text="1  SELECT AN ACCESS POINT"
                                           Style="{StaticResource SectionTitle}"/>
                                <ComboBox x:Name="CmbSelectedNetwork" Height="36"
                                          Background="White" Foreground="#13283A"
                                          VerticalContentAlignment="Center"/>
                                <Button x:Name="BtnRefreshNetworks" Content="Refresh Wi-Fi Networks"
                                        Margin="0,9,0,17" Style="{StaticResource SecondaryButton}"
                                        Click="BtnRefreshNetworks_Click"/>
                                <TextBlock Text="2  RECORD MEASUREMENTS"
                                           Style="{StaticResource SectionTitle}"/>
                                <Border Background="#20354A" Padding="11"
                                        CornerRadius="8" Margin="0,0,0,13">
                                    <TextBlock Text="Stand at a location with your laptop, then click the matching spot on the map. Repeat in different rooms."
                                               TextWrapping="Wrap" FontSize="12" Foreground="#D5E5EF"/>
                                </Border>
                                <TextBlock x:Name="TxtSurveyCount"
                                           Text="0 measurements (3 needed for IDW)"
                                           Foreground="#75DDCA" FontSize="12" Margin="0,0,0,12"/>
                                <Button x:Name="BtnGenerateSurvey" Content="Generate IDW Heat Map"
                                        Style="{StaticResource PrimaryButton}"
                                        Click="BtnGenerateSurvey_Click"/>
                                <Button x:Name="BtnClearSurvey" Content="Clear Measurements"
                                        Style="{StaticResource WarnButton}" Margin="0,9,0,0"
                                        Click="BtnClearSurvey_Click"/>
                            </StackPanel>
                        </ScrollViewer>
                    </TabItem>

                    <TabItem x:Name="TabPlanning" Header="PREDICTIVE PLAN">
                        <ScrollViewer VerticalScrollBarVisibility="Auto"
                                      HorizontalScrollBarVisibility="Disabled"
                                      Background="#152335">
                            <StackPanel Margin="6,17,6,20">
                                <TextBlock Text="Router &amp; wall planning" Foreground="White"
                                           FontWeight="SemiBold" FontSize="17"/>
                                <TextBlock Margin="0,6,0,16" Foreground="#B4C8D6"
                                           FontSize="12" TextWrapping="Wrap"
                                           Text="Simulate coverage using a virtual router and wall materials. Survey measurements stay separate."/>
                                <TextBlock Text="1  SELECT DRAWING TOOL"
                                           Style="{StaticResource SectionTitle}"/>
                                <RadioButton x:Name="RadioPlaceAp"
                                             Content="Place / move virtual router"
                                             GroupName="PlanningTool" IsChecked="True"
                                             Style="{StaticResource ToolChoice}"
                                             Checked="PlanTool_Changed"/>
                                <RadioButton x:Name="RadioDrawWalls" Content="Draw wall segments"
                                             GroupName="PlanningTool" Style="{StaticResource ToolChoice}"
                                             Checked="PlanTool_Changed"/>
                                <StackPanel x:Name="PanelWallMaterial" Visibility="Collapsed"
                                            Margin="0,3,0,12">
                                    <TextBlock Text="WALL MATERIAL"
                                               Style="{StaticResource SectionTitle}"/>
                                    <ComboBox x:Name="CmbWallMaterial" Height="36"
                                              Background="White" Foreground="#13283A"
                                              SelectionChanged="CmbWallMaterial_SelectionChanged">
                                        <ComboBoxItem Content="Drywall (-3 dB)" Tag="Drywall" IsSelected="True"/>
                                        <ComboBoxItem Content="Glass (-2 dB)" Tag="Glass"/>
                                        <ComboBoxItem Content="Brick (-6 dB)" Tag="Brick"/>
                                        <ComboBoxItem Content="Concrete (-12 dB)" Tag="Concrete"/>
                                        <ComboBoxItem Content="Custom attenuation" Tag="Custom"/>
                                    </ComboBox>
                                    <StackPanel x:Name="PanelCustomWallLoss" Visibility="Collapsed"
                                                Margin="0,9,0,0">
                                        <TextBlock Text="CUSTOM LOSS (dB)"
                                                   Style="{StaticResource SectionTitle}"/>
                                        <TextBox x:Name="TxtCustomDb" Height="34" Text="8.0"
                                                 Padding="8,4" Background="#102132"
                                                 Foreground="White" BorderBrush="#476075"/>
                                    </StackPanel>
                                </StackPanel>
                                <TextBlock x:Name="TxtPlanningCount" Text="0 walls | No virtual router"
                                           Foreground="#75DDCA" FontSize="12" Margin="0,3,0,10"/>
                                <Button x:Name="BtnGeneratePrediction" Content="Generate Prediction"
                                        Style="{StaticResource PrimaryButton}"
                                        Click="BtnGeneratePrediction_Click"/>
                                <Button x:Name="BtnClearPlanning" Content="Clear Router &amp; Walls"
                                        Style="{StaticResource WarnButton}" Margin="0,9,0,14"
                                        Click="BtnClearPlanning_Click"/>
                                <Border BorderBrush="#395367" BorderThickness="0,1,0,0"
                                        Padding="0,13,0,0">
                                    <StackPanel>
                                        <TextBlock Text="2  AUTOMATIC ROUTER OPTIMIZATION"
                                                   Style="{StaticResource SectionTitle}"/>
                                        <TextBlock Text="COVERAGE TARGET (dBm)" Foreground="#C8DCE7"
                                                   FontSize="11" Margin="0,0,0,6"/>
                                        <TextBox x:Name="TxtCoverageThreshold" Height="34" Text="-67"
                                                 Padding="8,5" Background="#102132" Foreground="White"
                                                 BorderBrush="#476075"/>
                                        <TextBlock Foreground="#AFC6D5" FontSize="11"
                                                   TextWrapping="Wrap" Margin="0,7,0,10"
                                                   Text="Scores use detected property coverage, including patios and terraces. Review the property boundary."/>
                                        <Button x:Name="BtnAiPreview" Content="Show Coverage Area"
                                                Style="{StaticResource SecondaryButton}" Margin="0,0,0,8"
                                                Click="BtnAiPreview_Click"/>
                                        <Button x:Name="BtnOptimize" Content="Find Best Router Position"
                                                Style="{StaticResource PrimaryButton}"
                                                Click="BtnOptimize_Click"/>
                                        <TextBlock x:Name="TxtOptimizerResult" Foreground="#7EE3CE"
                                                   Margin="0,9,0,9" FontSize="12" TextWrapping="Wrap"
                                                   Text="Run optimization to compare coverage."/>
                                        <Button x:Name="BtnAcceptBest" Content="Apply Suggested Position"
                                                Style="{StaticResource SecondaryButton}" IsEnabled="False"
                                                Click="BtnAcceptBest_Click"/>
                                    </StackPanel>
                                </Border>
                            </StackPanel>
                        </ScrollViewer>
                    </TabItem>
                </TabControl>

                <!-- Status -->
                <Border Grid.Row="2" BorderBrush="#304357" BorderThickness="0,1,0,0"
                        Padding="16,12">
                    <StackPanel>
                        <TextBlock Text="STATUS" Style="{StaticResource SectionTitle}"/>
                        <TextBlock x:Name="TxtStatus" Text="Load a floor plan to begin."
                                   Foreground="#83E3CE" FontSize="11" TextWrapping="Wrap"
                                   Margin="0,0,0,11"/>
                        <Button Content="Account Settings" Style="{StaticResource SecondaryButton}" Height="33" Margin="0,0,0,8" Click="BtnAccountSettings_Click"/>
                        <Button x:Name="BtnLogout" Content="Sign out"
                                Style="{StaticResource SecondaryButton}" Height="33"
                                Click="BtnLogout_Click"/>
                    </StackPanel>
                </Border>
            </Grid>
        </Border>

        <!-- Map -->
        <Grid Grid.Row="1" Grid.Column="1" Margin="18,16">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="*"/>
                <RowDefinition Height="Auto"/>
            </Grid.RowDefinitions>
            <Grid Margin="3,0,3,13">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="Auto"/>
                </Grid.ColumnDefinitions>
                <StackPanel>
                    <TextBlock x:Name="TxtWorkspaceTitle" Text="Live Wi-Fi Survey"
                               FontSize="21" Foreground="White" FontWeight="SemiBold"/>
                    <TextBlock x:Name="TxtWorkspaceSubtitle"
                               Text="Actual measurements and IDW interpolation"
                               Foreground="#A6B7C8" FontSize="12" Margin="0,4,0,0"/>
                </StackPanel>
                <Border Grid.Column="1" Background="#20374B" CornerRadius="8"
                        Padding="12,8" VerticalAlignment="Center">
                    <TextBlock x:Name="TxtModeBadge" Text="MEASURED" FontSize="10"
                               FontWeight="Bold" Foreground="#7BE1CE"/>
                </Border>
            </Grid>
            <Border Grid.Row="1" Background="#182A3D" BorderBrush="#34495D"
                    BorderThickness="1" CornerRadius="11" ClipToBounds="True">
                <Grid x:Name="MapViewport">
                    <TextBlock x:Name="TxtPlaceholder" Text="Load a floor plan to begin."
                               FontSize="17" Foreground="#A4BACB"
                               HorizontalAlignment="Center" VerticalAlignment="Center"
                               IsHitTestVisible="False"/>
                    <ScrollViewer HorizontalScrollBarVisibility="Auto"
                                  VerticalScrollBarVisibility="Auto">
                        <Grid x:Name="CanvasContainer"
                              HorizontalAlignment="Left" VerticalAlignment="Top">
                            <Image x:Name="ImgFloorPlan" Stretch="Fill"
                                   IsHitTestVisible="False" Panel.ZIndex="0"/>
                            <Image x:Name="ImgHeatMapOverlay" Stretch="Fill"
                                   IsHitTestVisible="False" Panel.ZIndex="1"/>
                            <Canvas x:Name="SurveyCanvas" Background="Transparent"
                                    Panel.ZIndex="2"
                                    MouseLeftButtonDown="SurveyCanvas_MouseLeftButtonDown"
                                    MouseMove="MapCanvas_MouseMove"
                                    MouseLeftButtonUp="MapCanvas_MouseLeftButtonUp"/>
                            <Canvas x:Name="PlanningCanvas" Visibility="Collapsed"
                                    Background="Transparent" Panel.ZIndex="3"
                                    MouseLeftButtonDown="PlanningCanvas_MouseLeftButtonDown"
                                    MouseMove="MapCanvas_MouseMove"
                                    MouseLeftButtonUp="MapCanvas_MouseLeftButtonUp"/>
                        </Grid>
                    </ScrollViewer>
                    <Border x:Name="ModalScalePrompt" Visibility="Collapsed"
                            Background="#D8000914" Panel.ZIndex="10">
                        <Border Width="355" Padding="23" Background="#1B2D40"
                                CornerRadius="12" BorderBrush="#3BC4B6" BorderThickness="1"
                                VerticalAlignment="Center" HorizontalAlignment="Center">
                            <StackPanel>
                                <TextBlock Text="Calibrate Floor Plan" Foreground="White"
                                           FontSize="19" FontWeight="SemiBold"/>
                                <TextBlock Margin="0,10,0,15" TextWrapping="Wrap"
                                           Text="Enter the real distance represented by the line you drew."
                                           Foreground="#C2D2DF" FontSize="12"/>
                                <TextBlock Text="DISTANCE IN METERS" FontSize="10"
                                           Foreground="#9BB8C8" Margin="0,0,0,7"/>
                                <TextBox x:Name="TxtMetersInput" Text="2.0" Height="37"
                                         Padding="9,6" Foreground="White" Background="#102132"
                                         BorderBrush="#476075"/>
                                <Grid Margin="0,18,0,0">
                                    <Grid.ColumnDefinitions>
                                        <ColumnDefinition Width="*"/>
                                        <ColumnDefinition Width="9"/>
                                        <ColumnDefinition Width="*"/>
                                    </Grid.ColumnDefinitions>
                                    <Button Grid.Column="0" Content="Cancel"
                                            Style="{StaticResource SecondaryButton}"
                                            Click="BtnCancelScale_Click"/>
                                    <Button Grid.Column="2" Content="Apply Scale"
                                            Style="{StaticResource PrimaryButton}"
                                            Click="BtnApplyScale_Click"/>
                                </Grid>
                            </StackPanel>
                        </Border>
                    </Border>
                </Grid>
            </Border>
            <TextBlock Grid.Row="2" x:Name="TxtMapHint"
                       Text="Click the map to record a real measurement at your position."
                       Foreground="#9AB1C2" FontSize="11" TextWrapping="Wrap"
                       Margin="4,12,4,0"/>
        </Grid>
    </Grid>
</Window>
~~~~

## WifiHeatMap1/DashboardWindow.xaml.cs

~~~~csharp
﻿
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;

// FIX: Resolve the conflict between System.IO.Path
// and System.Windows.Shapes.Path.
using Path = System.IO.Path;

namespace WifiHeatMap1
{
    public partial class DashboardWindow : Window
    {
        // ==========================================
        // SHARED PROJECT STATE
        // ==========================================

        private readonly WifiScannerService _wifiScanner;

        private BitmapImage? _floorPlan;
        private byte[]? _floorPlanBytes;
        private string _floorPlanFileName = "floorplan.png";

        private double _mapUnitsPerMeter = 35.0;
        private bool _scaleCalibrated;

        // LIVE SURVEY

        private readonly List<SamplePoint> _samples = new();

        private string? _surveyBssid;
        private string? _surveySsid;

        // PREDICTIVE PLAN

        private readonly List<WallSegment> _walls = new();

        private Point? _routerPosition;
        private UIElement? _routerMarker;

        // DRAWING AND CALIBRATION

        private bool _isCalibrating;
        private bool _isDrawing;
        private Point _dragStart;
        private Canvas? _drawingCanvas;
        private Line? _previewLine;
        private Canvas? _calibrationCanvas;
        private Line? _calibrationLine;
        private double _calibrationLineLength;

        // SAVE / LOAD STATE

        private string? _projectPath;
        private long? _serverProjectId;
        private string? _serverProjectName;
        private bool _isDirty;
        private bool _allowClose;

        // OPTIMIZER STATE

        private int _planningRevision;
        private bool _isOptimizing;
        private RouterOptimizationResult? _suggestion;
        private UIElement? _suggestionMarker;

        // USER MANUAL

        private UserManualWindow? _userManualWindow;

        private bool IsSurveyActive =>
            ModeTabs.SelectedItem == TabSurvey;

        private bool HasFloorPlan =>
            _floorPlan != null;


        // ==========================================
        // CONSTRUCTOR
        // ==========================================

        public DashboardWindow()
        {
            InitializeComponent();

            _wifiScanner = new WifiScannerService();

            UpdateCounters();
            UpdateProjectLabel();
        }


        // ==========================================
        // USER MANUAL
        // ==========================================

        private void BtnUserManual_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_userManualWindow != null &&
                _userManualWindow.IsVisible)
            {
                if (_userManualWindow.WindowState ==
                    WindowState.Minimized)
                {
                    _userManualWindow.WindowState =
                        WindowState.Normal;
                }

                _userManualWindow.Activate();
                return;
            }

            _userManualWindow = new UserManualWindow
            {
                Owner = this
            };

            _userManualWindow.Closed +=
                (s, args) => _userManualWindow = null;

            _userManualWindow.Show();
        }


        // ==========================================
        // UNSAVED CHANGES
        // ==========================================

        private bool ConfirmDiscard()
        {
            if (!_isDirty)
                return true;

            return MessageBox.Show(
                "You have unsaved changes. " +
                "Continue without saving them?\n" +
                "Choose No to return and save your project.",
                "Unsaved Changes",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning)
                == MessageBoxResult.Yes;
        }

        private void DashboardWindow_Closing(
            object sender,
            CancelEventArgs e)
        {
            if (!_allowClose && !ConfirmDiscard())
            {
                e.Cancel = true;
            }
        }

        private void UpdateProjectLabel()
        {
            if (TxtProjectName == null)
                return;

            TxtProjectName.Text =
                (_serverProjectName != null ? "Server: " + _serverProjectName :
                    _projectPath == null ? "Untitled project" : Path.GetFileName(_projectPath))
                +
                (_isDirty ? "  * unsaved" : "");
        }

        private void MarkDirty(bool planningChanged = false)
        {
            _isDirty = true;

            if (planningChanged)
            {
                _planningRevision++;

                ClearSuggestion();
            }

            UpdateProjectLabel();
        }


        // ==========================================
        // LOAD FLOOR PLAN IMAGE
        // ==========================================

        private void BtnLoadMap_Click(
            object sender,
            RoutedEventArgs e)
        {
            OpenFileDialog dialog = new()
            {
                Title = "Choose a floor plan",

                Filter =
                    "Image Files|" +
                    "*.png;*.jpg;*.jpeg;*.bmp"
            };

            if (dialog.ShowDialog() != true ||
                !ConfirmDiscard())
            {
                return;
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(
                    dialog.FileName);

                if (bytes.Length > 25 * 1024 * 1024)
                {
                    throw new InvalidDataException(
                        "Floor plan image exceeds 25 MB.");
                }

                BitmapImage image = DecodeImage(bytes);

                ResetBothWorkflows();

                _floorPlan = image;
                _floorPlanBytes = bytes;

                _floorPlanFileName = Path.GetFileName(
                    dialog.FileName);

                _mapUnitsPerMeter = 35.0;
                _scaleCalibrated = false;
                _projectPath = null;
                _serverProjectId = null;
                _serverProjectName = null;

                ConfigureFloorPlan(image);
                UpdateScaleLabel();

                MarkDirty(true);

                TxtStatus.Text =
                    "Floor plan loaded. Save it as a " +
                    "new .wifimap project.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Unable to load image:\n" +
                    ex.Message,
                    "Floor Plan Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }


        // ==========================================
        // DECODE EMBEDDED FLOOR PLAN
        // ==========================================

        private static BitmapImage DecodeImage(
            byte[] bytes)
        {
            using MemoryStream stream = new(
                bytes,
                writable: false);

            BitmapImage image = new();

            image.BeginInit();

            image.CacheOption =
                BitmapCacheOption.OnLoad;

            image.StreamSource = stream;

            image.EndInit();

            if ((long)image.PixelWidth *
                image.PixelHeight > 20_000_000L)
            {
                throw new InvalidDataException(
                    "Floor plan exceeds 20 million pixels.");
            }

            image.Freeze();

            return image;
        }


        // ==========================================
        // CONFIGURE SHARED MAP DIMENSIONS
        // ==========================================

        private void ConfigureFloorPlan(BitmapImage image)
        {
            double width = image.Width;
            double height = image.Height;

            CanvasContainer.Width = width;
            CanvasContainer.Height = height;

            ImgFloorPlan.Width = width;
            ImgFloorPlan.Height = height;

            ImgHeatMapOverlay.Width = width;
            ImgHeatMapOverlay.Height = height;

            SurveyCanvas.Width = width;
            SurveyCanvas.Height = height;

            PlanningCanvas.Width = width;
            PlanningCanvas.Height = height;

            ImgFloorPlan.Source = image;

            TxtPlaceholder.Visibility =
                Visibility.Collapsed;
        }

        private void UpdateScaleLabel()
        {
            TxtScaleDisplay.Text =
                $"Scale: {_mapUnitsPerMeter:F1} map units/m"
                +
                (_scaleCalibrated
                    ? " (calibrated)"
                    : " (default — calibrate)");
        }


        // ==========================================
        // SWITCH WORKSPACES
        // ==========================================

        private void ModeTabs_SelectionChanged(
            object sender,
            SelectionChangedEventArgs e)
        {
            if (!ReferenceEquals(
                    e.OriginalSource,
                    ModeTabs) ||
                SurveyCanvas == null ||
                PlanningCanvas == null ||
                TxtWorkspaceTitle == null ||
                TxtStatus == null)
            {
                return;
            }

            CancelCalibration();
            AbortDrawing();

            bool survey = IsSurveyActive;

            SurveyCanvas.Visibility = survey
                ? Visibility.Visible
                : Visibility.Collapsed;

            PlanningCanvas.Visibility = survey
                ? Visibility.Collapsed
                : Visibility.Visible;

            TxtWorkspaceTitle.Text = survey
                ? "Live Wi-Fi Survey"
                : "Predictive Wi-Fi Planning";

            TxtWorkspaceSubtitle.Text = survey
                ? "Actual measurements and IDW interpolation"
                : "Simulated router placement and wall-aware coverage";

            TxtModeBadge.Text = survey
                ? "MEASURED"
                : "SIMULATED";

            TxtMapHint.Text = survey
                ? "Stand at a real location, then click " +
                  "the matching spot on the plan."
                : "Click to place a router, or select " +
                  "Draw Walls and drag a segment.";

            RefreshCurrentOverlay(false);
        }


        // ==========================================
        // PREDICTIVE DRAWING TOOL CHANGED
        // ==========================================

        private void PlanTool_Changed(
            object sender,
            RoutedEventArgs e)
        {
            if (PanelWallMaterial == null ||
                RadioDrawWalls == null)
            {
                return;
            }

            PanelWallMaterial.Visibility =
                RadioDrawWalls.IsChecked == true
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }

        private void CmbWallMaterial_SelectionChanged(
            object sender,
            SelectionChangedEventArgs e)
        {
            if (PanelCustomWallLoss == null)
                return;

            bool custom =
                CmbWallMaterial.SelectedItem
                    is ComboBoxItem item &&
                item.Tag?.ToString() == "Custom";

            PanelCustomWallLoss.Visibility = custom
                ? Visibility.Visible
                : Visibility.Collapsed;
        }


        // ==========================================
        // RENDER CURRENT WORKSPACE
        // ==========================================

        private void RefreshCurrentOverlay(bool notify)
        {
            if (ImgHeatMapOverlay == null)
                return;

            ImgHeatMapOverlay.Source = null;

            if (!HasFloorPlan)
            {
                if (notify)
                {
                    MessageBox.Show(
                        "Load a floor plan first.",
                        "No Floor Plan");
                }

                return;
            }

            Canvas canvas = IsSurveyActive
                ? SurveyCanvas
                : PlanningCanvas;

            int width = Math.Max(
                1,
                (int)Math.Ceiling(canvas.Width));

            int height = Math.Max(
                1,
                (int)Math.Ceiling(canvas.Height));

            try
            {
                if (IsSurveyActive)
                {
                    if (_samples.Count < 3)
                    {
                        if (notify)
                        {
                            MessageBox.Show(
                                "Collect at least three measurements " +
                                "in different locations.",
                                "More Measurements Needed",
                                MessageBoxButton.OK,
                                MessageBoxImage.Information);
                        }

                        return;
                    }

                    ImgHeatMapOverlay.Source =
                        HeatMapRenderer.RenderIdwHeatMap(
                            width,
                            height,
                            _samples,
                            _mapUnitsPerMeter);
                }
                else
                {
                    if (!_routerPosition.HasValue)
                    {
                        if (notify)
                        {
                            MessageBox.Show(
                                "Place a virtual router first.",
                                "Router Needed",
                                MessageBoxButton.OK,
                                MessageBoxImage.Information);
                        }

                        return;
                    }

                    ImgHeatMapOverlay.Source =
                        HeatMapRenderer.RenderPredictiveHeatMap(
                            width,
                            height,
                            _routerPosition.Value,
                            _walls,
                            _mapUnitsPerMeter);
                }
            }
            catch (Exception ex)
            {
                TxtStatus.Text =
                    "Heat map rendering failed: " +
                    ex.Message;

                if (notify)
                {
                    MessageBox.Show(
                        ex.Message,
                        "Rendering Error",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
            }
        }


        // ==========================================
        // UPDATE WORKSPACE COUNTERS
        // ==========================================

        private void UpdateCounters()
        {
            TxtSurveyCount.Text =
                $"{_samples.Count} measurements"
                +
                (_samples.Count < 3
                    ? " (3 needed for IDW)"
                    : " (IDW ready)");

            TxtPlanningCount.Text =
                $"{_walls.Count} walls | "
                +
                (_routerPosition.HasValue
                    ? "Router placed"
                    : "No virtual router");
        }


        // ==========================================
        // RESET BOTH WORKSPACES
        // ==========================================

        private void ResetBothWorkflows()
        {
            _surveyRevision++;
            CancelCalibration();
            AbortDrawing();

            _samples.Clear();
            _surveyBssid = null;
            _surveySsid = null;

            _walls.Clear();
            _routerPosition = null;
            _routerMarker = null;

            SurveyCanvas.Children.Clear();
            PlanningCanvas.Children.Clear();

            CmbSelectedNetwork.Items.Clear();

            ImgHeatMapOverlay.Source = null;

            _planningRevision++;

            ClearSuggestion();

            UpdateCounters();
        }


        // ==========================================
        // LOGOUT
        // ==========================================

        private void BtnAccountSettings_Click(object sender, RoutedEventArgs e)
        {
            if (SessionService.CurrentToken is not string token) return;
            var settings = new AccountSettingsWindow(token) { Owner = this };
            settings.ShowDialog();
            if (!settings.RequiresSignIn) return;
            SessionService.ClearSession();
            _allowClose = true;
            new MainWindow().Show();
            Close();
        }

        private async void BtnLogout_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (!ConfirmDiscard())
                return;

            IsEnabled = false;
            bool revoked = await SessionService.LogoutAsync();
            if (!revoked)
                MessageBox.Show("Logged out locally, but the server could not confirm session revocation. Sign in again to replace the old session.", "Session", MessageBoxButton.OK, MessageBoxImage.Warning);

            _allowClose = true;
            MainWindow login = new();

            login.Show();

            Close();
        }
    }
}

~~~~

## WifiHeatMap1/HeatMapRenderer.cs

~~~~csharp
﻿
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WifiHeatMap1
{
    public static class HeatMapRenderer
    {
        // ==========================================
        // MEASURED COVERAGE: IDW
        // ==========================================

        public static WriteableBitmap RenderIdwHeatMap(
            int width,
            int height,
            List<SamplePoint> samples,
            double pixelsPerMeter = 35.0,
            int step = 4)
        {
            if (width <= 0 || height <= 0)
                throw new ArgumentOutOfRangeException(nameof(width));

            WriteableBitmap bitmap = new(
                width,
                height,
                96,
                96,
                PixelFormats.Bgra32,
                null);

            if (samples.Count == 0)
                return bitmap;

            step = Math.Max(1, step);

            byte[] pixels = new byte[
                checked(width * height * 4)];

            double radius = pixelsPerMeter * 12.0;

            for (int y = 0; y < height; y += step)
            {
                for (int x = 0; x < width; x += step)
                {
                    double weightTotal = 0;
                    double rssiTotal = 0;
                    double nearestDistance = double.MaxValue;

                    foreach (SamplePoint sample in samples)
                    {
                        double distance = Math.Sqrt(
                            Math.Pow(
                                x - sample.Position.X, 2)
                            +
                            Math.Pow(
                                y - sample.Position.Y, 2));

                        nearestDistance = Math.Min(
                            nearestDistance, distance);

                        double weight =
                            1.0 /
                            Math.Pow(
                                Math.Max(1.0, distance), 2);

                        weightTotal += weight;
                        rssiTotal += weight * sample.Rssi;
                    }

                    if (nearestDistance > radius)
                        continue;

                    double estimate =
                        rssiTotal / weightTotal -
                        3.0 * (
                            nearestDistance / pixelsPerMeter);

                    PaintBlock(
                        pixels,
                        width,
                        height,
                        x,
                        y,
                        step,
                        RssiToColor(estimate));
                }
            }

            bitmap.WritePixels(
                new Int32Rect(0, 0, width, height),
                pixels,
                width * 4,
                0);

            return bitmap;
        }

        // ==========================================
        // SHARED PREDICTIVE RSSI MODEL
        // ==========================================

        public static double PredictRssi(
            Point router,
            Point receiver,
            IReadOnlyList<WallSegment> walls,
            double pixelsPerMeter,
            double txPowerDbm = 20)
        {
            if (pixelsPerMeter <= 0 ||
                !double.IsFinite(pixelsPerMeter))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(pixelsPerMeter));
            }

            double distanceMapUnits =
                (receiver - router).Length;

            double distanceMeters = Math.Max(
                0.5,
                distanceMapUnits / pixelsPerMeter);

            double pathLoss =
                20.0 * Math.Log10(distanceMeters) + 40.0;

            double wallLoss = 0.0;

            foreach (WallSegment wall in walls)
            {
                if (wall.IntersectsLine(router, receiver))
                {
                    wallLoss += wall.AttenuationDb;
                }
            }

            return txPowerDbm - pathLoss - wallLoss;
        }

        // ==========================================
        // PREDICTIVE HEAT MAP
        // ==========================================

        public static WriteableBitmap RenderPredictiveHeatMap(
            int width,
            int height,
            Point router,
            List<WallSegment> walls,
            double pixelsPerMeter = 35.0,
            double txPowerDbms = 20,
            int step = 4)
        {
            if (width <= 0 || height <= 0)
                throw new ArgumentOutOfRangeException(nameof(width));

            WriteableBitmap bitmap = new(
                width,
                height,
                96,
                96,
                PixelFormats.Bgra32,
                null);

            byte[] pixels = new byte[
                checked(width * height * 4)];

            step = Math.Max(1, step);

            for (int y = 0; y < height; y += step)
            {
                for (int x = 0; x < width; x += step)
                {
                    double rssi = PredictRssi(
                        router,
                        new Point(x, y),
                        walls,
                        pixelsPerMeter,
                        txPowerDbms);

                    PaintBlock(
                        pixels,
                        width,
                        height,
                        x,
                        y,
                        step,
                        RssiToColor(rssi));
                }
            }

            bitmap.WritePixels(
                new Int32Rect(0, 0, width, height),
                pixels,
                width * 4,
                0);

            return bitmap;
        }

        // ==========================================
        // WRITE COLORED PIXELS
        // ==========================================

        private static void PaintBlock(
            byte[] pixels,
            int width,
            int height,
            int x,
            int y,
            int step,
            Color color)
        {
            for (int dy = 0;
                 dy < step && y + dy < height;
                 dy++)
            {
                for (int dx = 0;
                     dx < step && x + dx < width;
                     dx++)
                {
                    int index =
                        ((y + dy) * width + x + dx) * 4;

                    pixels[index] = color.B;
                    pixels[index + 1] = color.G;
                    pixels[index + 2] = color.R;
                    pixels[index + 3] = color.A;
                }
            }
        }

        // ==========================================
        // RSSI COLOR GRADIENT
        // ==========================================

        public static Color RssiToColor(double rssi)
        {
            double norm = rssi <= -67
                ? 0.5 * Math.Clamp((rssi + 85.0) / 18.0, 0.0, 1.0)
                : 0.5 + 0.5 * Math.Clamp((rssi + 67.0) / 17.0, 0.0, 1.0);
            const byte alpha = 160;
            // Weak red, medium yellow, strong green.
            byte red = (byte)Math.Round(255 * Math.Min(1.0, 2.0 * (1.0 - norm)));
            byte green = (byte)Math.Round(255 * Math.Min(1.0, 2.0 * norm));
            return Color.FromArgb(alpha, red, green, 0);
        }
    }
}

~~~~

## WifiHeatMap1/IndoorAreaMask.cs

~~~~csharp
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace WifiHeatMap1
{
    internal sealed class IndoorAreaMask
    {
        private const int Size = 512;
        public string DetectionMode { get; }
        private readonly bool[] indoor;
        private readonly bool[] manualWalls;
        private readonly double width, height;
        private readonly int imageWidth, imageHeight, offsetX, offsetY;

        private IndoorAreaMask(bool[] mask, double w, double h,
            int iw, int ih, int ox, int oy, string detectionMode, bool[]? hardWalls = null)
        {
            indoor = mask; width = w; height = h;
            manualWalls = hardWalls ?? new bool[Size * Size];
            DetectionMode = detectionMode;
            imageWidth = iw; imageHeight = ih; offsetX = ox; offsetY = oy;
        }

        public bool Contains(Point p)
        {
            if (p.X < 0 || p.Y < 0 || p.X >= width || p.Y >= height)
                return false;
            int x = offsetX + Math.Min(imageWidth - 1, (int)(p.X / width * imageWidth));
            int y = offsetY + Math.Min(imageHeight - 1, (int)(p.Y / height * imageHeight));
            return indoor[y * Size + x];
        }

        public BitmapSource Preview()
        {
            byte[] pixels = new byte[imageWidth * imageHeight * 4];
            for (int y=0; y<imageHeight; y++)
                for (int x=0; x<imageWidth; x++)
                {
                    bool inside = indoor[(y+offsetY)*Size+x+offsetX];
                    int i=(y*imageWidth+x)*4;
                    pixels[i+1]=inside ? (byte)220 : (byte)0;
                    pixels[i+2]=inside ? (byte)0 : (byte)230;
                    pixels[i+3]=100;
                }
            var bitmap=BitmapSource.Create(imageWidth,imageHeight,96,96,PixelFormats.Bgra32,null,pixels,imageWidth*4);
            bitmap.Freeze();
            return bitmap;
        }

        // Available on a clean clone without downloading an unverified model.
        private static IndoorAreaMask DetectClassical(BitmapSource image, double width, double height,
            IReadOnlyList<WallSegment> walls)
        {
            var classical = ClassicalIndoorAreaMask.Detect(image, width, height, walls);
            double scale = Size / (double)Math.Max(image.PixelWidth, image.PixelHeight);
            int iw = Math.Max(1, (int)Math.Round(image.PixelWidth * scale));
            int ih = Math.Max(1, (int)Math.Round(image.PixelHeight * scale));
            int ox = (Size - iw) / 2, oy = (Size - ih) / 2;
            var mask = new bool[Size * Size];
            for (int y = 0; y < ih; y++)
                for (int x = 0; x < iw; x++)
                    mask[(y+oy)*Size+x+ox] = classical.Contains(
                        new Point((x+0.5)*width/iw,(y+0.5)*height/ih));
            var hardWalls = RasterizeWalls(walls,width,height,iw,ih,ox,oy);
            for (int i=0;i<mask.Length;i++) if(hardWalls[i]) mask[i]=false;
            return new IndoorAreaMask(mask,width,height,iw,ih,ox,oy,
                "Classical fallback (AI model missing; verify outdoor areas)", hardWalls);
        }

        public static IndoorAreaMask Detect(BitmapSource image,
            double width, double height, IReadOnlyList<WallSegment> walls)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Models", "floorplan_ai.onnx");
            if (!File.Exists(path))
                return DetectClassical(image, width, height, walls);

            // Preserve aspect ratio; pad unused pixels with white.
            double scale = Size / (double)Math.Max(image.PixelWidth, image.PixelHeight);
            int iw = Math.Max(1, (int)Math.Round(image.PixelWidth * scale));
            int ih = Math.Max(1, (int)Math.Round(image.PixelHeight * scale));
            var resized = new TransformedBitmap(image,
                new ScaleTransform((double)iw / image.PixelWidth, (double)ih / image.PixelHeight));
            var rgb = new FormatConvertedBitmap(resized, PixelFormats.Bgra32, null, 0);
            iw = rgb.PixelWidth; ih = rgb.PixelHeight;
            int ox = (Size - iw) / 2, oy = (Size - ih) / 2;
            byte[] pixels = new byte[iw * ih * 4];
            rgb.CopyPixels(pixels, iw * 4, 0);
            var input = new DenseTensor<float>(new[] {1, 3, Size, Size});
            input.Buffer.Span.Fill(1f);
            for (int y = 0; y < ih; y++)
                for (int x = 0; x < iw; x++)
                {
                    int i = (y * iw + x) * 4;
                    float alpha = pixels[i+3] / 255f;
                    for (int ch = 0; ch < 3; ch++)
                    {
                        float value = pixels[i+2-ch] * alpha + 255f * (1-alpha);
                        input[0,ch,y+oy,x+ox] = 2f * value / 255f - 1f;
                    }
                }

            using var session = new InferenceSession(path);
            using var outputs = session.Run(new[] { NamedOnnxValue.CreateFromTensor("image", input) });
            var logits = outputs.First(v => v.Name == "segmentation").AsTensor<float>();
            if (!logits.Dimensions.SequenceEqual(new int[] {1,44,Size,Size}))
                throw new InvalidOperationException("Unexpected floor plan model output dimensions.");

            // Group probabilities across all interior room classes. A good room
            // can have uncertain kitchen/living/bedroom subtype, but still a
            // high combined probability of belonging inside the building.
            bool[] mask = new bool[Size * Size];
            bool[] barriers = new bool[Size * Size];
            bool[] hardWalls = RasterizeWalls(walls,width,height,iw,ih,ox,oy);
            Span<float> roomLogits = stackalloc float[12];
            for (int y = oy; y < oy + ih; y++)
                for (int x = ox; x < ox + iw; x++)
                {
                    for (int k=0;k<12;k++) roomLogits[k]=logits[0,21+k,y,x];
                    var evidence=RoomMaskRefinement.GroupProbabilities(roomLogits);
                    int i=y*Size+x;
                    barriers[i]=RoomMaskRefinement.IsBarrier(evidence) || hardWalls[i];
                    mask[i]=RoomMaskRefinement.IsIndoor(evidence) && !hardWalls[i];
                }

            bool ocrAvailable = OutdoorLabelRecognition.Refine(image, mask, barriers, iw, ih, ox, oy, Size);
            // An empty automatic mask can still be repaired in the preview. The
            // optimizer already rejects zero indoor receiver points.
            return new IndoorAreaMask(mask,width,height,iw,ih,ox,oy,
                ocrAvailable ? "Neural network + property coverage labels" : "Neural network + coverage gap repair (English OCR unavailable)", hardWalls);
        }

        private static bool[] RasterizeWalls(IReadOnlyList<WallSegment> walls,
            double width,double height,int iw,int ih,int ox,int oy)
        {
            var result=new bool[Size*Size];
            foreach (var wall in walls)
            {
                double x1 = ox + wall.Start.X / width * iw;
                double y1 = oy + wall.Start.Y / height * ih;
                double x2 = ox + wall.End.X / width * iw;
                double y2 = oy + wall.End.Y / height * ih;
                int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(x2-x1), Math.Abs(y2-y1))));
                for (int i = 0; i <= steps; i++)
                {
                    int x = (int)Math.Round(x1+(x2-x1)*i/steps);
                    int y = (int)Math.Round(y1+(y2-y1)*i/steps);
                    for (int dy=-1;dy<=1;dy++)
                        for (int dx=-1;dx<=1;dx++)
                            if (x+dx>=0 && x+dx<Size && y+dy>=0 && y+dy<Size)
                                {
                                    result[(y+dy)*Size+x+dx]=true;
                                }
                }
            }
            return result;
        }

        // The preview editor creates a new mask; the approved snapshot is then
        // safe to pass to the optimizer's background task. Manual wall strokes
        // always remain excluded, even when an inclusion polygon overlaps them.
        internal IndoorAreaMask WithPolygon(IReadOnlyList<Point> polygon, bool include)
        {
            if (polygon.Count<3) throw new ArgumentException("Choose at least three corners.");
            var corrected=(bool[])indoor.Clone();
            for (int y=0;y<imageHeight;y++)
                for (int x=0;x<imageWidth;x++)
                {
                    double px=(x+0.5)*width/imageWidth,py=(y+0.5)*height/imageHeight;
                    bool inside=false;
                    for(int i=0,j=polygon.Count-1;i<polygon.Count;j=i++)
                    {
                        Point a=polygon[i],b=polygon[j];
                        if ((a.Y>py)!=(b.Y>py) &&
                            px<(b.X-a.X)*(py-a.Y)/(b.Y-a.Y)+a.X) inside=!inside;
                    }
                    int cell=(y+offsetY)*Size+x+offsetX;
                    if (inside) corrected[cell]=include && !manualWalls[cell];
                }
            return new IndoorAreaMask(corrected,width,height,imageWidth,imageHeight,
                offsetX,offsetY, DetectionMode.Contains("manual correction") ? DetectionMode :
                DetectionMode+" + manual correction",manualWalls);
        }
    }
}
~~~~

## WifiHeatMap1/MainWindow.xaml

~~~~xml
﻿<Window x:Class="WifiHeatMap1.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
        xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
        xmlns:local="clr-namespace:WifiHeatMap1"
        mc:Ignorable="d"
        Title="WiFi Heat Map"
        Height="760"
        Width="850"
        FontFamily="Segoe UI, Century Gothic, sans-serif"
        WindowStartupLocation="CenterScreen"
        ResizeMode="CanMinimize">

    <Window.Resources>
        <!-- Modern Input Style -->
        <Style x:Key="ModernTextBox" TargetType="TextBox">
            <Setter Property="Height" Value="42"/>
            <Setter Property="FontSize" Value="14"/>
            <Setter Property="Padding" Value="12,8"/>
            <Setter Property="VerticalContentAlignment" Value="Center"/>
            <Setter Property="Background" Value="#FFFFFF"/>
            <Setter Property="BorderBrush" Value="#D0D5DD"/>
            <Setter Property="BorderThickness" Value="1"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="TextBox">
                        <Border x:Name="border" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="6">
                            <ScrollViewer x:Name="PART_ContentHost" Focusable="false" HorizontalScrollBarVisibility="Hidden" VerticalScrollBarVisibility="Hidden"/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsFocused" Value="True">
                                <Setter TargetName="border" Property="BorderBrush" Value="#2DBE60"/>
                                <Setter TargetName="border" Property="BorderThickness" Value="1.5"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <!-- Modern PasswordBox Style -->
        <Style x:Key="ModernPasswordBox" TargetType="PasswordBox">
            <Setter Property="Height" Value="42"/>
            <Setter Property="FontSize" Value="14"/>
            <Setter Property="Padding" Value="12,8"/>
            <Setter Property="VerticalContentAlignment" Value="Center"/>
            <Setter Property="Background" Value="#FFFFFF"/>
            <Setter Property="BorderBrush" Value="#D0D5DD"/>
            <Setter Property="BorderThickness" Value="1"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="PasswordBox">
                        <Border x:Name="border" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="6">
                            <ScrollViewer x:Name="PART_ContentHost" Focusable="false" HorizontalScrollBarVisibility="Hidden" VerticalScrollBarVisibility="Hidden"/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsFocused" Value="True">
                                <Setter TargetName="border" Property="BorderBrush" Value="#2DBE60"/>
                                <Setter TargetName="border" Property="BorderThickness" Value="1.5"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <!-- Primary Green Button -->
        <Style x:Key="GreenPrimaryButton" TargetType="Button">
            <Setter Property="Height" Value="44"/>
            <Setter Property="Background" Value="#2DBE60"/>
            <Setter Property="Foreground" Value="White"/>
            <Setter Property="FontSize" Value="15"/>
            <Setter Property="FontWeight" Value="SemiBold"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Border x:Name="border" Background="{TemplateBinding Background}" CornerRadius="6">
                            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="border" Property="Background" Value="#25A252"/>
                            </Trigger>
                            <Trigger Property="IsPressed" Value="True">
                                <Setter TargetName="border" Property="Background" Value="#1E8743"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <!-- Google Outline Button Style -->
        <Style x:Key="GoogleButton" TargetType="Button">
            <Setter Property="Height" Value="42"/>
            <Setter Property="Background" Value="#FFFFFF"/>
            <Setter Property="Foreground" Value="#3c4043"/>
            <Setter Property="BorderBrush" Value="#D0D5DD"/>
            <Setter Property="BorderThickness" Value="1"/>
            <Setter Property="FontSize" Value="14"/>
            <Setter Property="FontWeight" Value="SemiBold"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Border x:Name="border" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="6">
                            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="border" Property="Background" Value="#F8FAFC"/>
                                <Setter TargetName="border" Property="BorderBrush" Value="#B0B8C4"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
    </Window.Resources>

    <Grid Background="#F8F9FA">
        <Border Height="4" Background="#2DBE60" VerticalAlignment="Top" HorizontalAlignment="Stretch"/>

        <!-- Language Switcher Bar -->
        <StackPanel Orientation="Horizontal" HorizontalAlignment="Right" VerticalAlignment="Top" Margin="0,15,20,0" Panel.ZIndex="10">
            <Button Content="English" x:Name="BtnLangEN" Click="SwitchLang_Click" Tag="EN" Margin="0,0,5,0" Padding="10,5" Background="White" BorderBrush="#E0E0E0" Cursor="Hand" FontSize="12"/>
            <Button Content="Русский" x:Name="BtnLangRU" Click="SwitchLang_Click" Tag="RU" Padding="10,5" Background="White" BorderBrush="#E0E0E0" Cursor="Hand" FontSize="12"/>
        </StackPanel>

        <ScrollViewer VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled">
            <StackPanel HorizontalAlignment="Center" VerticalAlignment="Center" Margin="0,40,0,40">

                <!-- Header Logo Icon -->
                <Viewbox Width="48" Height="48" Margin="0,0,0,14" HorizontalAlignment="Center">
                    <Canvas Width="24" Height="24">
                        <Path Fill="#2DBE60" Data="M12,3C7.03,3 2.73,5.1 0,8.44L12,21L24,8.44C21.27,5.1 16.97,3 12,3M12,7C15.17,7 18.06,8.19 20.25,10.15L12,18.82L3.75,10.15C5.94,8.19 8.83,7 12,7Z"/>
                    </Canvas>
                </Viewbox>

                <!-- LOGIN CONTAINER -->
                <StackPanel x:Name="LoginPanel">
                    <TextBlock x:Name="LoginTitleText" Text="Sign in" FontFamily="Georgia, Times New Roman, serif" FontSize="32" Foreground="#222222" HorizontalAlignment="Center"/>
                    <TextBlock x:Name="LoginSubtext" Text="Log in to your WiFi Heat Map account" FontSize="13" Foreground="#666666" HorizontalAlignment="Center" Margin="0,8,0,24"/>

                    <Border Width="380" Background="White" BorderBrush="#E2E8F0" BorderThickness="1" CornerRadius="8" Padding="30,26,30,26">
                        <StackPanel>

                            <!-- Google Sign-In Button -->
                            <Button Style="{StaticResource GoogleButton}" Click="GoogleSignIn_Click">
                                <StackPanel Orientation="Horizontal" HorizontalAlignment="Center">
                                    <TextBlock Text="G" Foreground="#4285F4" FontWeight="Bold" FontSize="16" Margin="0,0,10,0"/>
                                    <TextBlock x:Name="GoogleLoginText" Text="Sign in with Google"/>
                                </StackPanel>
                            </Button>

                            <!-- Divider Line with 'or' -->
                            <Grid Margin="0,18,0,18">
                                <Border Height="1" Background="#E2E8F0" VerticalAlignment="Center"/>
                                <TextBlock x:Name="LoginOrText" Text="or" Background="White" Foreground="#888888" FontSize="12" Padding="10,0" HorizontalAlignment="Center"/>
                            </Grid>

                            <TextBlock x:Name="LoginEmailLabel" Text="Email address" FontSize="13" Foreground="#333333" Margin="0,0,0,6"/>
                            <TextBox x:Name="LoginEmailTextBox" Style="{StaticResource ModernTextBox}" Margin="0,0,0,16"/>

                            <TextBlock x:Name="LoginPasswordLabel" Text="Password" FontSize="13" Foreground="#333333" Margin="0,0,0,6"/>
                            <PasswordBox x:Name="LoginPasswordBox" Style="{StaticResource ModernPasswordBox}" Margin="0,0,0,22"/>

                            <Button x:Name="LoginBtn" Content="Continue" Style="{StaticResource GreenPrimaryButton}" Click="LoginButton_Click"/>

                            <TextBlock x:Name="LoginErrorText" Foreground="#D93025" TextWrapping="Wrap" HorizontalAlignment="Center" Margin="0,12,0,0" FontSize="13"/>
                        </StackPanel>
                    </Border>

                    <StackPanel Orientation="Vertical" HorizontalAlignment="Center" Margin="0,22,0,0">
                        <TextBlock x:Name="NoAccountText" Text="Don't have an account?" Foreground="#666666" FontSize="13" HorizontalAlignment="Center"/>
                        <Button x:Name="ShowSignUpBtn" Content="Create account" Background="Transparent" Foreground="#2DBE60" BorderThickness="0" FontSize="14" FontWeight="SemiBold" Cursor="Hand" Click="ShowSignUp_Click" Margin="0,4,0,0"/>
                    </StackPanel>
                </StackPanel>

                <!-- SIGN UP CONTAINER -->
                <StackPanel x:Name="SignUpPanel" Visibility="Collapsed">
                    <TextBlock x:Name="SignUpTitleText" Text="Create account" FontFamily="Georgia, Times New Roman, serif" FontSize="32" Foreground="#222222" HorizontalAlignment="Center"/>
                    <TextBlock x:Name="SignUpSubtext" Text="Create your WiFi Heat Map account" FontSize="13" Foreground="#666666" HorizontalAlignment="Center" Margin="0,8,0,24"/>

                    <Border Width="380" Background="White" BorderBrush="#E2E8F0" BorderThickness="1" CornerRadius="8" Padding="30,26,30,26">
                        <StackPanel>

                            <!-- Google Sign-Up Button -->
                            <Button Style="{StaticResource GoogleButton}" Click="GoogleSignIn_Click">
                                <StackPanel Orientation="Horizontal" HorizontalAlignment="Center">
                                    <TextBlock Text="G" Foreground="#4285F4" FontWeight="Bold" FontSize="16" Margin="0,0,10,0"/>
                                    <TextBlock x:Name="GoogleSignUpText" Text="Sign up with Google"/>
                                </StackPanel>
                            </Button>

                            <!-- Divider Line with 'or' -->
                            <Grid Margin="0,18,0,18">
                                <Border Height="1" Background="#E2E8F0" VerticalAlignment="Center"/>
                                <TextBlock x:Name="SignUpOrText" Text="or" Background="White" Foreground="#888888" FontSize="12" Padding="10,0" HorizontalAlignment="Center"/>
                            </Grid>

                            <TextBlock x:Name="NameLabel" Text="Name" FontSize="13" Foreground="#333333" Margin="0,0,0,6"/>
                            <TextBox x:Name="NameTextBox" Style="{StaticResource ModernTextBox}" Margin="0,0,0,14"/>

                            <TextBlock x:Name="SignUpEmailLabel" Text="Email address" FontSize="13" Foreground="#333333" Margin="0,0,0,6"/>
                            <TextBox x:Name="SignUpEmailTextBox" Style="{StaticResource ModernTextBox}" Margin="0,0,0,14"/>

                            <TextBlock x:Name="SignUpPasswordLabel" Text="Password" FontSize="13" Foreground="#333333" Margin="0,0,0,6"/>
                            <PasswordBox x:Name="SignUpPasswordBox" Style="{StaticResource ModernPasswordBox}" Margin="0,0,0,14"/>

                            <TextBlock x:Name="ConfirmPasswordLabel" Text="Confirm Password" FontSize="13" Foreground="#333333" Margin="0,0,0,6"/>
                            <PasswordBox x:Name="ConfirmPasswordBox" Style="{StaticResource ModernPasswordBox}" Margin="0,0,0,22"/>

                            <Button x:Name="SignUpBtn" Content="Create account" Style="{StaticResource GreenPrimaryButton}" Click="SignUpButton_Click"/>

                            <TextBlock x:Name="SignUpErrorText" Foreground="#D93025" TextWrapping="Wrap" HorizontalAlignment="Center" Margin="0,12,0,0" FontSize="13"/>
                        </StackPanel>
                    </Border>

                    <StackPanel Orientation="Vertical" HorizontalAlignment="Center" Margin="0,22,0,0">
                        <TextBlock x:Name="AlreadyAccountText" Text="Already have an account?" Foreground="#666666" FontSize="13" HorizontalAlignment="Center"/>
                        <Button x:Name="ShowLoginBtn" Content="Sign in" Background="Transparent" Foreground="#2DBE60" BorderThickness="0" FontSize="14" FontWeight="SemiBold" Cursor="Hand" Click="ShowLogin_Click" Margin="0,4,0,0"/>
                    </StackPanel>
                </StackPanel>

            </StackPanel>
        </ScrollViewer>
    </Grid>
</Window>
~~~~

## WifiHeatMap1/MainWindow.xaml.cs

~~~~csharp
﻿using System;
using System.IO;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Google.Apis.Auth.OAuth2;
using WifiHeatMap.Networking;

namespace WifiHeatMap1
{
    public partial class MainWindow : Window
    {
        private string _currentLang = "EN";

        private const string GoogleClientId = "493364826582-rtolus8ijpt1fv36f36lp7j3qeqe6cna.apps.googleusercontent.com";

        public MainWindow()
        {
            InitializeComponent();
            ApplyLanguage("EN");

            // Check if user is already logged in on this device
            Loaded += async (_, _) => await CheckAutoLoginAsync();
        }

        private async Task CheckAutoLoginAsync()
        {
            string? token = SessionService.GetSavedSession();
            if (token is null) return;

            IsEnabled = false;
            try
            {
                ProtocolResponse response = await NetworkClient.SendAsync("VERIFY_SESSION", token);
                if (response.Code == "ConnectionFailed")
                {
                    // When Visual Studio launches both projects, the server may start slightly later.
                    await Task.Delay(700);
                    response = await NetworkClient.SendAsync("VERIFY_SESSION", token);
                }
                if (response.Success && IsLoaded)
                {
                    SessionService.SaveSession(token);
                    OpenDashboard();
                }
                else if (response.Code == "InvalidSession")
                {
                    SessionService.ClearSession();
                }
            }
            finally { IsEnabled = true; }
        }

        private async void LoginButton_Click(object sender, RoutedEventArgs e)
        {
            LoginErrorText.Text = "";
            string email = LoginEmailTextBox.Text.Trim();
            string password = LoginPasswordBox.Password;

            if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
            {
                LoginErrorText.Text = _currentLang == "RU" ? "Заполните все поля" : "Please fill in all fields";
                return;
            }

            ProtocolResponse response = await NetworkClient.SendAsync("LOGIN", email, password);

            if (response.Success && response.Token is not null)
            {
                SessionService.SaveSession(response.Token);
                OpenDashboard();
            }
            else if (response.Code is "TlsSetupRequired" or "TlsAuthenticationFailed")
            {
                LoginErrorText.Text = _currentLang == "RU" ? "Ошибка проверки сертификата TLS" : "Secure connection failed. Check the TLS setup.";
            }
            else if (response.Code is "ConnectionFailed" or "Timeout")
            {
                LoginErrorText.Text = _currentLang == "RU" ? "Сервер недоступен" : "Server unavailable. Please try again.";
            }
            else if (response.Code == "Locked")
            {
                LoginErrorText.Text = _currentLang == "RU" ? "Слишком много попыток. Подождите 5 минут." : "Too many attempts. Wait up to five minutes.";
            }
            else if (response.Code == "UseGoogleAuth")
            {
                LoginErrorText.Text = _currentLang == "RU" ? "Войдите через Google" : "Please log in using Google Auth";
            }
            else
            {
                LoginErrorText.Text = _currentLang == "RU" ? "Неверный логин или пароль" : "Invalid email or password";
            }
        }

        private async void SignUpButton_Click(object sender, RoutedEventArgs e)
        {
            SignUpErrorText.Text = "";
            string name = NameTextBox.Text.Trim();
            string email = SignUpEmailTextBox.Text.Trim();
            string password = SignUpPasswordBox.Password;
            string confirmPassword = ConfirmPasswordBox.Password;

            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
            {
                SignUpErrorText.Text = _currentLang == "RU" ? "Заполните все поля" : "Please fill in all fields";
                return;
            }

            if (password.Length < 8 || Encoding.UTF8.GetByteCount(password) > 72 ||
                !System.Net.Mail.MailAddress.TryCreate(email, out var parsed) || parsed.Address != email || !parsed.Host.Contains('.'))
            {
                SignUpErrorText.Text = _currentLang == "RU" ? "Проверьте email и длину пароля (8 символов, до 72 байт)." : "Enter a valid email and a password of at least 8 characters (up to 72 UTF-8 bytes).";
                return;
            }

            if (password != confirmPassword)
            {
                SignUpErrorText.Text = _currentLang == "RU" ? "Пароли не совпадают" : "Passwords do not match";
                return;
            }

            ProtocolResponse response = await NetworkClient.SendAsync("SIGNUP", name, email, password);

            if (response.Success)
            {
                string successMsg = _currentLang == "RU" ? "Регистрация успешна! Войдите в аккаунт." : "Registration successful! Please sign in.";
                MessageBox.Show(successMsg, "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                ShowLogin_Click(sender, e);
            }
            else if (response.Code is "TlsSetupRequired" or "TlsAuthenticationFailed")
            {
                SignUpErrorText.Text = _currentLang == "RU" ? "Ошибка проверки сертификата TLS" : "Secure connection failed. Check the TLS setup.";
            }
            else if (response.Code is "ConnectionFailed" or "Timeout")
            {
                SignUpErrorText.Text = _currentLang == "RU" ? "Сервер недоступен" : "Server unavailable. Please try again.";
            }
            else if (response.Code == "InvalidRegistration")
            {
                SignUpErrorText.Text = _currentLang == "RU" ? "Пароль: от 8 символов до 72 байт." : "Enter a valid email, name, and password (8 characters minimum, 72 UTF-8 bytes maximum).";
            }
            else if (response.Code == "EmailAlreadyExists")
            {
                SignUpErrorText.Text = _currentLang == "RU" ? "Email уже зарегистрирован" : "Email is already registered";
            }
            else
            {
                SignUpErrorText.Text = _currentLang == "RU" ? "Ошибка регистрации" : "Registration failed";
            }
        }

        private async void GoogleSignIn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                UserCredential credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(
                    new ClientSecrets { ClientId = GoogleClientId },
                    new[] { "openid", "email", "profile" },
                    "user",
                    CancellationToken.None
                );

                string idToken = credential.Token.IdToken;

                if (!string.IsNullOrEmpty(idToken))
                {
                    ProtocolResponse response = await NetworkClient.SendAsync("GOOGLE_AUTH", idToken);
                    if (response.Code == "GoogleTokenReused" && await credential.RefreshTokenAsync(CancellationToken.None)
                        && !string.IsNullOrWhiteSpace(credential.Token.IdToken))
                        response = await NetworkClient.SendAsync("GOOGLE_AUTH", credential.Token.IdToken);

                    if (response.Success && response.Token is not null)
                    {
                        SessionService.SaveSession(response.Token);
                        OpenDashboard();
                    }
                    else
                    {
                        string failMsg = _currentLang == "RU" ? "Ошибка авторизации Google на сервере." : "Google Sign-In failed on server.";
                        MessageBox.Show($"{failMsg}\nResponse: {response.Code}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Google Auth Error: {ex.Message}");
            }
        }

        private void OpenDashboard()
        {
            DashboardWindow dashboard = new DashboardWindow();
            dashboard.Show();
            this.Close();
        }

        private void SwitchLang_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string lang)
            {
                _currentLang = lang;
                ApplyLanguage(_currentLang);
            }
        }

        private void ApplyLanguage(string lang)
        {
            if (lang == "RU")
            {
                LoginTitleText.Text = "Вход";
                LoginSubtext.Text = "Войдите в свой аккаунт WiFi Heat Map";
                GoogleLoginText.Text = "Войти через Google";
                LoginOrText.Text = "или";
                LoginEmailLabel.Text = "Электронная почта";
                LoginPasswordLabel.Text = "Пароль";
                LoginBtn.Content = "Продолжить";
                NoAccountText.Text = "Нет аккаунта?";
                ShowSignUpBtn.Content = "Создать аккаунт";

                SignUpTitleText.Text = "Создать аккаунт";
                SignUpSubtext.Text = "Создайте аккаунт WiFi Heat Map";
                GoogleSignUpText.Text = "Зарегистрироваться через Google";
                SignUpOrText.Text = "или";
                NameLabel.Text = "Имя";
                SignUpEmailLabel.Text = "Электронная почта";
                SignUpPasswordLabel.Text = "Пароль";
                ConfirmPasswordLabel.Text = "Подтвердите пароль";
                SignUpBtn.Content = "Создать аккаунт";
                AlreadyAccountText.Text = "Уже есть аккаунт?";
                ShowLoginBtn.Content = "Войти";
            }
            else
            {
                LoginTitleText.Text = "Sign in";
                LoginSubtext.Text = "Log in to your WiFi Heat Map account";
                GoogleLoginText.Text = "Sign in with Google";
                LoginOrText.Text = "or";
                LoginEmailLabel.Text = "Email address";
                LoginPasswordLabel.Text = "Password";
                LoginBtn.Content = "Continue";
                NoAccountText.Text = "Don't have an account?";
                ShowSignUpBtn.Content = "Create account";

                SignUpTitleText.Text = "Create account";
                SignUpSubtext.Text = "Create your WiFi Heat Map account";
                GoogleSignUpText.Text = "Sign up with Google";
                SignUpOrText.Text = "or";
                NameLabel.Text = "Name";
                SignUpEmailLabel.Text = "Email address";
                SignUpPasswordLabel.Text = "Password";
                ConfirmPasswordLabel.Text = "Confirm Password";
                SignUpBtn.Content = "Create account";
                AlreadyAccountText.Text = "Already have an account?";
                ShowLoginBtn.Content = "Sign in";
            }
        }

        private void ShowSignUp_Click(object sender, RoutedEventArgs e)
        {
            LoginPanel.Visibility = Visibility.Collapsed;
            SignUpPanel.Visibility = Visibility.Visible;
            LoginErrorText.Text = "";
        }

        private void ShowLogin_Click(object sender, RoutedEventArgs e)
        {
            SignUpPanel.Visibility = Visibility.Collapsed;
            LoginPanel.Visibility = Visibility.Visible;
            SignUpErrorText.Text = "";
        }
    }
}
~~~~

## WifiHeatMap1/MapReportRenderer.cs

~~~~csharp
﻿
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WifiHeatMap1
{
    // Produces real floor-plan + heat-map snapshots independently of
    // whichever workspace is currently visible in the dashboard.
    public static class MapReportRenderer
    {
        public static byte[] Create(
            BitmapSource floorPlan,
            IReadOnlyList<SamplePoint> samples,
            IReadOnlyList<WallSegment> walls,
            Point? router,
            double mapUnitsPerMeter,
            bool survey,
            Point? suggestedRouter = null)
        {
            double sourceWidth = floorPlan.Width;
            double sourceHeight = floorPlan.Height;

            // Cap the longest side so PDF creation stays practical.
            double factor = Math.Min(
                1.0, 1400.0 / Math.Max(sourceWidth, sourceHeight));

            int width = Math.Max(1, (int)Math.Round(sourceWidth * factor));
            int height = Math.Max(1, (int)Math.Round(sourceHeight * factor));

            double sx = width / sourceWidth;
            double sy = height / sourceHeight;

            Point Scale(Point p) => new(p.X * sx, p.Y * sy);

            List<SamplePoint> scaledSamples = samples.Select(s => new SamplePoint
            {
                Position = Scale(s.Position),
                Rssi = s.Rssi
            }).ToList();

            List<WallSegment> scaledWalls = walls.Select(w => new WallSegment
            {
                Start = Scale(w.Start),
                End = Scale(w.End),
                Material = w.Material,
                CustomAttenuationDb = w.CustomAttenuationDb
            }).ToList();

            Point? scaledRouter = router.HasValue
                ? Scale(router.Value) : null;
            Point? scaledSuggestion = suggestedRouter.HasValue
                ? Scale(suggestedRouter.Value) : null;

            DrawingVisual visual = new();
            using (DrawingContext dc = visual.RenderOpen())
            {
                Rect area = new(0, 0, width, height);
                dc.DrawRectangle(Brushes.White, null, area);
                dc.DrawImage(floorPlan, area);

                if (survey && scaledSamples.Count >= 3)
                {
                    var overlay = HeatMapRenderer.RenderIdwHeatMap(
                        width, height, scaledSamples,
                        mapUnitsPerMeter * factor);
                    dc.DrawImage(overlay, area);
                }
                else if (!survey && scaledRouter.HasValue)
                {
                    var overlay = HeatMapRenderer.RenderPredictiveHeatMap(
                        width, height, scaledRouter.Value,
                        scaledWalls, mapUnitsPerMeter * factor);
                    dc.DrawImage(overlay, area);
                }

                if (survey)
                {
                    int index = 1;
                    foreach (SamplePoint sample in scaledSamples)
                    {
                        Point p = sample.Position;
                        dc.DrawEllipse(Brushes.DeepSkyBlue,
                            new Pen(Brushes.White, 2), p, 12, 12);
                        DrawCenteredText(dc, index.ToString(CultureInfo.InvariantCulture),
                            p, 10, Brushes.Black);
                        index++;
                    }
                }
                else
                {
                    foreach (WallSegment wall in scaledWalls)
                    {
                        dc.DrawLine(new Pen(GetWallBrush(wall.Material), 4),
                            wall.Start, wall.End);
                    }

                    if (scaledSuggestion.HasValue)
                    {
                        dc.DrawEllipse(Brushes.ForestGreen,
                            new Pen(Brushes.White, 2.5),
                            scaledSuggestion.Value, 19, 19);
                        DrawCenteredText(dc, "BEST", scaledSuggestion.Value,
                            10, Brushes.White);
                    }

                    if (scaledRouter.HasValue)
                    {
                        dc.DrawEllipse(Brushes.DarkRed,
                            new Pen(Brushes.White, 2.5),
                            scaledRouter.Value, 17, 17);
                        DrawCenteredText(dc, "AP", scaledRouter.Value,
                            12, Brushes.White);
                    }
                }
            }

            RenderTargetBitmap bitmap = new(
                width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);

            PngBitmapEncoder encoder = new();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using MemoryStream stream = new();
            encoder.Save(stream);
            return stream.ToArray();
        }

        private static void DrawCenteredText(
            DrawingContext dc,
            string text,
            Point center,
            double fontSize,
            Brush color)
        {
            FormattedText formatted = new(
                text,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI"),
                fontSize,
                color,
                1.0);

            dc.DrawText(formatted, new Point(
                center.X - formatted.Width / 2,
                center.Y - formatted.Height / 2));
        }

        private static Brush GetWallBrush(WallMaterial material) => material switch
        {
            WallMaterial.Glass => Brushes.LightBlue,
            WallMaterial.Brick => Brushes.Orange,
            WallMaterial.Concrete => Brushes.Red,
            WallMaterial.Custom => Brushes.MediumPurple,
            _ => Brushes.Gold
        };
    }
}

~~~~

## WifiHeatMap1/NetworkClient.cs

~~~~csharp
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

~~~~

## WifiHeatMap1/OutdoorLabelRecognition.cs

~~~~csharp
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace WifiHeatMap1
{
    internal static class OutdoorLabelRecognition
    {
        private static readonly HashSet<string> AmenityLabels = new(StringComparer.OrdinalIgnoreCase)
        { "TERRACE", "BALCONY", "PATIO", "COURTYARD", "PORCH", "DECK", "VERANDA" };

        private static readonly HashSet<string> ExcludedLabels = new(StringComparer.OrdinalIgnoreCase)
        { "ROAD", "STREET", "SIDEWALK", "EXTERIOR", "LANDSCAPING" };

        private static readonly HashSet<string> IndoorLabels = new(StringComparer.OrdinalIgnoreCase)
        { "LIVING", "DINING", "KITCHEN", "BEDROOM", "BATH", "BATHROOM", "HALL", "LAUNDRY",
          "GARAGE", "GYM", "CELLAR", "OFFICE", "STUDY", "TOILET", "WC", "PANTRY", "CLOSET",
          "STORAGE", "CORRIDOR" };

        public static bool Refine(BitmapSource image, bool[] mask, bool[] walls,
            int iw, int ih, int ox, int oy, int size)
        {
            var engine = OcrEngine.TryCreateFromLanguage(new Language("en-US"));
            if (engine == null)
            {
                RoomMaskRefinement.CompleteCoverage(mask,walls,size,ox,oy,iw,ih,Array.Empty<RoomMaskRefinement.LabelSeed>());
                return false;
            }

            double scale = Math.Min(2.0, OcrEngine.MaxImageDimension /
                (double)Math.Max(image.PixelWidth, image.PixelHeight));
            var resized = new TransformedBitmap(image, new ScaleTransform(scale, scale));
            var converted = new FormatConvertedBitmap(resized, PixelFormats.Bgra32, null, 0);
            int w=converted.PixelWidth, h=converted.PixelHeight;
            byte[] bytes=new byte[w*h*4];
            converted.CopyPixels(bytes,w*4,0);
            using var writer=new DataWriter();
            writer.WriteBytes(bytes);
            using var bitmap=new SoftwareBitmap(BitmapPixelFormat.Bgra8,w,h,BitmapAlphaMode.Ignore);
            bitmap.CopyFromBuffer(writer.DetachBuffer());
            var result=engine.RecognizeAsync(bitmap).AsTask().GetAwaiter().GetResult();

            var labels=new List<RoomMaskRefinement.LabelSeed>();
            foreach(var line in result.Lines)
            {
                foreach(var word in line.Words)
                {
                    string label=word.Text.Trim('.',',',':',';','(',')');
                    bool amenity=AmenityLabels.Contains(label), indoor=IndoorLabels.Contains(label);
                    bool excluded=ExcludedLabels.Contains(label);
                    if(!amenity && !indoor && !excluded) continue;
                    var rect=word.BoundingRect;
                    int sx=ox+(int)((rect.X+rect.Width/2)/w*iw);
                    int sy=oy+(int)((rect.Y+rect.Height/2)/h*ih);
                    if(sx>=ox && sx<ox+iw && sy>=oy && sy<oy+ih)
                        labels.Add(new RoomMaskRefinement.LabelSeed(sx,sy,indoor || amenity,amenity));
                }
            }
            var excludedMask=new bool[mask.Length];
            RoomMaskRefinement.ReconcileLabels(mask,walls,size,ox,oy,iw,ih,labels,excludedMask);
            RoomMaskRefinement.CompleteCoverage(mask,walls,size,ox,oy,iw,ih,labels,excludedMask);
            return true;
        }
    }
}
~~~~

## WifiHeatMap1/ProjectStorage.cs

~~~~csharp
﻿
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace WifiHeatMap1
{
    public sealed class MapPointData
    {
        public double X { get; set; }
        public double Y { get; set; }

        public static MapPointData FromPoint(Point p) =>
            new() { X = p.X, Y = p.Y };

        public Point ToPoint() => new(X, Y);
    }

    public sealed class SurveySampleData
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Rssi { get; set; }
    }

    public sealed class WallData
    {
        public double X1 { get; set; }
        public double Y1 { get; set; }
        public double X2 { get; set; }
        public double Y2 { get; set; }
        public string Material { get; set; } = "Drywall";
        public double CustomAttenuationDb { get; set; } = 3.0;
    }

    public sealed class WifiMapProject
    {
        public string Format { get; set; } = "WiFiHeatMapProject";
        public int Version { get; set; } = 1;
        public string FloorPlanFileName { get; set; } = "floorplan.png";
        public string FloorPlanBase64 { get; set; } = "";
        public double MapUnitsPerMeter { get; set; } = 35.0;
        public bool ScaleCalibrated { get; set; }
        public string? SurveyBssid { get; set; }
        public string? SurveySsid { get; set; }
        public List<SurveySampleData> Samples { get; set; } = new();
        public List<WallData> Walls { get; set; } = new();
        public MapPointData? RouterPosition { get; set; }
        public bool ShowPredictiveWorkspace { get; set; }
    }

    public sealed class LoadedWifiMapProject
    {
        public WifiMapProject Project { get; init; } = new();
        public byte[] FloorPlanBytes { get; init; } = Array.Empty<byte>();
    }

    public static class ProjectStorage
    {
        private const int MaxImageBytes = 25 * 1024 * 1024;
        private const long MaxProjectBytes = 40L * 1024 * 1024;

        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        public static void Save(
            string path,
            WifiMapProject project,
            byte[] imageBytes)
        {
            string json = Serialize(project, imageBytes);
            string temp = path + ".tmp";
            try
            {
                File.WriteAllText(temp, json);
                File.Move(temp, path, true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        public static string Serialize(WifiMapProject project, byte[] imageBytes, bool compact = false)
        {
            if (imageBytes.Length == 0 ||
                imageBytes.Length > MaxImageBytes)
            {
                throw new InvalidDataException(
                    "Floor plan image must be at most 25 MB.");
            }

            project.Format = "WiFiHeatMapProject";
            project.Version = 1;
            project.FloorPlanBase64 =
                Convert.ToBase64String(imageBytes);

            try { return JsonSerializer.Serialize(project, compact ? null : Options); }
            finally { project.FloorPlanBase64 = ""; }
        }

        public static LoadedWifiMapProject Load(string path)
        {
            if (new FileInfo(path).Length > MaxProjectBytes)
            {
                throw new InvalidDataException(
                    "Project file exceeds the 40 MB safety limit.");
            }

            return Deserialize(File.ReadAllText(path));
        }

        public static LoadedWifiMapProject Deserialize(string json)
        {
            WifiMapProject data =
                JsonSerializer.Deserialize<WifiMapProject>(
                    json, Options)
                ?? throw new InvalidDataException(
                    "Project is empty or invalid.");

            if (data.Format != "WiFiHeatMapProject" ||
                data.Version != 1)
            {
                throw new InvalidDataException(
                    "Unsupported project format or version.");
            }

            if (data.FloorPlanBase64 == null || data.FloorPlanBase64.Length > 36_000_000)
            {
                throw new InvalidDataException(
                    "Embedded floor plan is too large.");
            }

            byte[] imageBytes;

            try
            {
                imageBytes = Convert.FromBase64String(
                    data.FloorPlanBase64);
            }
            catch (FormatException ex)
            {
                throw new InvalidDataException(
                    "The embedded image is damaged.", ex);
            }

            if (imageBytes.Length == 0 ||
                imageBytes.Length > MaxImageBytes)
            {
                throw new InvalidDataException(
                    "Invalid embedded image size.");
            }

            if (!double.IsFinite(data.MapUnitsPerMeter) ||
                data.MapUnitsPerMeter <= 0 ||
                data.MapUnitsPerMeter > 100000)
            {
                throw new InvalidDataException(
                    "Invalid project scale.");
            }

            if (data.Samples == null ||
                data.Walls == null ||
                data.Samples.Count > 2000 ||
                data.Walls.Count > 5000)
            {
                throw new InvalidDataException(
                    "Project contains too many map objects.");
            }

            if (data.Samples.Count > 0 &&
                string.IsNullOrWhiteSpace(data.SurveyBssid))
            {
                throw new InvalidDataException(
                    "Survey samples have no BSSID.");
            }

            foreach (SurveySampleData s in data.Samples)
            {
                if (s == null || !ValidCoordinate(s.X, s.Y) ||
                    !double.IsFinite(s.Rssi) ||
                    s.Rssi >= 0 || s.Rssi < -120)
                {
                    throw new InvalidDataException(
                        "Invalid survey point.");
                }
            }

            foreach (WallData w in data.Walls)
            {
                if (w == null || !ValidCoordinate(w.X1, w.Y1) ||
                    !ValidCoordinate(w.X2, w.Y2) ||
                    !Enum.TryParse<WallMaterial>(
                        w.Material, false, out _) ||
                    !double.IsFinite(w.CustomAttenuationDb) ||
                    w.CustomAttenuationDb < 0 ||
                    w.CustomAttenuationDb > 100)
                {
                    throw new InvalidDataException(
                        "Invalid wall in project.");
                }
            }

            if (data.RouterPosition != null &&
                !ValidCoordinate(
                    data.RouterPosition.X,
                    data.RouterPosition.Y))
            {
                throw new InvalidDataException(
                    "Invalid router position.");
            }

            data.FloorPlanBase64 = "";

            return new LoadedWifiMapProject
            {
                Project = data,
                FloorPlanBytes = imageBytes
            };
        }

        private static bool ValidCoordinate(double x, double y) =>
            double.IsFinite(x) &&
            double.IsFinite(y) &&
            x >= 0 && y >= 0 &&
            x <= 100000 && y <= 100000;
    }
}

~~~~

## WifiHeatMap1/RouterOptimizer.cs

~~~~csharp
﻿
using System;
using System.Collections.Generic;
using System.Windows;

namespace WifiHeatMap1
{
    public sealed class RouterOptimizationResult
    {
        public Point BestPosition { get; init; }
        public double BestCoveragePercent { get; init; }
        public double? PreviousCoveragePercent { get; init; }
        public int CandidateCount { get; init; }
        public int EvaluationPointCount { get; init; }
        public string DetectionMode { get; init; } = "Unknown";
    }

    public static class RouterOptimizer
    {
        public static RouterOptimizationResult FindBest(
            double width,
            double height,
            IReadOnlyList<WallSegment> walls,
            double mapUnitsPerMeter,
            double targetRssi,
            Point? currentRouter,
            System.Windows.Media.Imaging.BitmapSource floorPlan)
        {
            return FindBest(width,height,walls,mapUnitsPerMeter,targetRssi,currentRouter,floorPlan,null);
        }

        internal static RouterOptimizationResult FindBest(double width,double height,
            IReadOnlyList<WallSegment> walls,double mapUnitsPerMeter,double targetRssi,
            Point? currentRouter,System.Windows.Media.Imaging.BitmapSource floorPlan,IndoorAreaMask? approvedMask)
        {
            if (width <= 0 ||
                height <= 0 ||
                mapUnitsPerMeter <= 0)
            {
                throw new ArgumentException(
                    "Invalid floor plan or calibration.");
            }

            var indoor = approvedMask ?? IndoorAreaMask.Detect(floorPlan, width, height, walls);
            double aspect = width / height;

            int candidateColumns = Math.Clamp(
                (int)Math.Round(Math.Sqrt(240 * aspect)),
                8, 30);

            int candidateRows = Math.Clamp(
                (int)Math.Round(240.0 / candidateColumns),
                8, 30);

            int sampleColumns = Math.Clamp(
                (int)Math.Round(Math.Sqrt(600 * aspect)),
                12, 40);

            int sampleRows = Math.Clamp(
                (int)Math.Round(600.0 / sampleColumns),
                12, 40);

            List<Point> receivers = new();

            for (int y = 0; y < sampleRows; y++)
            {
                for (int x = 0; x < sampleColumns; x++)
                {
                    Point receiver = new Point(
                        (x + 0.5) * width / sampleColumns,
                        (y + 0.5) * height / sampleRows);
                    if (indoor.Contains(receiver)) receivers.Add(receiver);
                }
            }

            if (receivers.Count == 0)
                throw new InvalidOperationException("No indoor receiver points detected.");

            double? previous = currentRouter.HasValue
                ? Score(
                    currentRouter.Value,
                    receivers,
                    walls,
                    mapUnitsPerMeter,
                    targetRssi)
                : null;

            // Evolutionary search with elitism, crossover and mutation.
            const int populationSize = 32;
            const int generations = 20;
            const int eliteCount = 4;
            Random random = new Random(42);
            Point best = default;
            double bestCoverage = -1;
            double bestMeanRssi = double.NegativeInfinity;
            int evaluated = 0;

            bool Eligible(Point p)
            {
                if (!indoor.Contains(p)) return false;
                foreach (WallSegment wall in walls)
                    if (DistanceToSegment(p, wall.Start, wall.End)
                        < 0.35 * mapUnitsPerMeter)
                        return false;
                return true;
            }

            var population = new List<(Point position, double coverage, double mean)>();

            void AddCandidate(Point p)
            {
                if (!Eligible(p)) return;
                var score = Evaluate(p, receivers, walls, mapUnitsPerMeter, targetRssi);
                evaluated++;
                population.Add((p, score.coverage, score.mean));
                if (score.coverage > bestCoverage ||
                    (score.coverage == bestCoverage && score.mean > bestMeanRssi))
                {
                    best = p;
                    bestCoverage = score.coverage;
                    bestMeanRssi = score.mean;
                }
            }

            if (currentRouter is Point current &&
                current.X >= 0 && current.X <= width &&
                current.Y >= 0 && current.Y <= height)
                AddCandidate(current);

            // Preserve the original grid search as a reliable baseline.
            for (int row = 0; row < candidateRows; row++)
                for (int col = 0; col < candidateColumns; col++)
                    AddCandidate(new Point(
                        (col + 0.5) * width / candidateColumns,
                        (row + 0.5) * height / candidateRows));

            for (int generation = 0; generation < generations && population.Count > 0; generation++)
            {
                population.Sort((a, b) =>
                {
                    int comparison = b.coverage.CompareTo(a.coverage);
                    return comparison != 0 ? comparison : b.mean.CompareTo(a.mean);
                });
                var parents = population.GetRange(0, Math.Min(eliteCount, population.Count));
                population = new List<(Point position, double coverage, double mean)>(parents);
                double mutation = 0.15 * (1.0 - (double)generation / generations) + 0.005;

                // Bounded attempts prevent an infinite loop on crowded floor plans.
                for (int attempt = 0; attempt < populationSize * 5 &&
                    population.Count < populationSize; attempt++)
                {
                    Point a = parents[random.Next(parents.Count)].position;
                    Point b = parents[random.Next(parents.Count)].position;
                    double mix = random.NextDouble();
                    Point child = random.NextDouble() < 0.1
                        ? new Point(random.NextDouble() * width, random.NextDouble() * height)
                        : new Point(
                            Math.Clamp(a.X * mix + b.X * (1 - mix) +
                                (random.NextDouble() * 2 - 1) * width * mutation, 0, width),
                            Math.Clamp(a.Y * mix + b.Y * (1 - mix) +
                                (random.NextDouble() * 2 - 1) * height * mutation, 0, height));
                    AddCandidate(child);
                }
            }

            if (evaluated == 0)
            {
                throw new InvalidOperationException(
                    "No eligible router positions were found. " +
                    "Check wall geometry or scale.");
            }

            return new RouterOptimizationResult
            {
                BestPosition = best,
                BestCoveragePercent = bestCoverage,
                PreviousCoveragePercent = previous,
                CandidateCount = evaluated,
                DetectionMode = indoor.DetectionMode,
                EvaluationPointCount = receivers.Count
            };
        }

        private static double Score(
            Point router,
            List<Point> receivers,
            IReadOnlyList<WallSegment> walls,
            double scale,
            double target)
        {
            return Evaluate(
                router,
                receivers,
                walls,
                scale,
                target).coverage;
        }

        private static (double coverage, double mean) Evaluate(
            Point router,
            List<Point> receivers,
            IReadOnlyList<WallSegment> walls,
            double scale,
            double target)
        {
            int covered = 0;
            double total = 0;

            foreach (Point receiver in receivers)
            {
                double rssi = HeatMapRenderer.PredictRssi(
                    router,
                    receiver,
                    walls,
                    scale);

                if (rssi >= target)
                    covered++;

                total += rssi;
            }

            return (
                100.0 * covered / receivers.Count,
                total / receivers.Count);
        }

        private static double DistanceToSegment(
            Point p,
            Point a,
            Point b)
        {
            Vector ab = b - a;
            double squareLength = ab.LengthSquared;

            if (squareLength <= 1e-12)
                return (p - a).Length;

            double t = Math.Clamp(
                Vector.Multiply(p - a, ab) / squareLength,
                0, 1);

            return (p - (a + t * ab)).Length;
        }
    }
}
~~~~

## WifiHeatMap1/ServerProjectsWindow.xaml

~~~~xml
<Window x:Class="WifiHeatMap1.ServerProjectsWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Server Projects" Width="690" Height="500" MinWidth="600" MinHeight="420"
        WindowStartupLocation="CenterOwner" Background="#152335" Foreground="#E7F0F7">
    <Window.Resources>
        <Style TargetType="Button">
            <Setter Property="Margin" Value="0,0,8,8"/>
            <Setter Property="Padding" Value="12,8"/>
            <Setter Property="Background" Value="#E3EDF4"/>
            <Setter Property="Foreground" Value="#152335"/>
        </Style>
    </Window.Resources>
    <Grid Margin="22">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto"/>
            <RowDefinition Height="*"/>
            <RowDefinition Height="Auto"/>
            <RowDefinition Height="Auto"/>
            <RowDefinition Height="Auto"/>
        </Grid.RowDefinitions>
        <DockPanel Margin="0,0,0,12">
            <Button DockPanel.Dock="Right" Content="Refresh" Click="Refresh_Click"/>
            <TextBlock Text="Your server projects" FontSize="22" FontWeight="SemiBold" VerticalAlignment="Center"/>
        </DockPanel>
        <ListBox x:Name="ProjectsList" Grid.Row="1" DisplayMemberPath="Name"
                 SelectionChanged="ProjectsList_SelectionChanged"
                 Background="#22374B" Foreground="#E7F0F7" BorderBrush="#456078" Padding="6"/>
        <StackPanel Grid.Row="2" Margin="0,12,0,8">
            <TextBlock Text="Project name" Margin="0,0,0,5"/>
            <TextBox x:Name="NameBox" MaxLength="80" Padding="8" Text="My WiFi Map"/>
        </StackPanel>
        <WrapPanel Grid.Row="3">
            <Button x:Name="SaveNewButton" Content="Save current as new" Click="SaveNew_Click"/>
            <Button x:Name="UpdateButton" Content="Overwrite selected" Click="Update_Click"/>
            <Button Content="Open selected" Click="Open_Click"/>
            <Button Content="Rename" Click="Rename_Click"/>
            <Button Content="Delete" Click="Delete_Click"/>
            <Button Content="Close" Click="Close_Click"/>
        </WrapPanel>
        <TextBlock x:Name="StatusText" Grid.Row="4" Foreground="#B9D1E4" TextWrapping="Wrap"/>
    </Grid>
</Window>

~~~~

## WifiHeatMap1/ServerProjectsWindow.xaml.cs

~~~~csharp
using System;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using WifiHeatMap.Networking;

namespace WifiHeatMap1;

public partial class ServerProjectsWindow : Window
{
    private readonly WifiMapProject? _snapshot;
    private readonly byte[]? _image;
    private readonly long? _currentId;
    internal LoadedWifiMapProject? OpenedProject { get; private set; }
    internal long? OpenedId { get; private set; }
    internal string? OpenedName { get; private set; }
    internal long? SavedCurrentId { get; private set; }
    internal string? SavedCurrentName { get; private set; }
    internal bool DeletedCurrent { get; private set; }
    internal string? RenamedCurrentName { get; private set; }

    internal ServerProjectsWindow(WifiMapProject? snapshot, byte[]? image, long? currentId)
    {
        InitializeComponent();
        _snapshot = snapshot;
        _image = image;
        _currentId = currentId;
        SaveNewButton.IsEnabled = UpdateButton.IsEnabled = snapshot is not null && image is not null;
        Loaded += async (_,_) => await RunAsync(RefreshAsync);
    }

    private ProjectSummary? Selected => ProjectsList.SelectedItem as ProjectSummary;
    private static string Id(long value) => value.ToString(CultureInfo.InvariantCulture);
    private string NameValue()
    {
        string name = NameBox.Text.Trim();
        if (name.Length == 0) throw new InvalidOperationException("Enter a project name.");
        return name;
    }

    private async Task RunAsync(Func<Task> action)
    {
        IsEnabled = false;
        try { await action(); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
        finally { IsEnabled = true; }
    }

    private static string Token() => SessionService.CurrentToken ??
        throw new InvalidOperationException("Sign in again before managing server projects.");

    private static void Ensure(ProtocolResponse response)
    {
        if (response.Success) return;
        throw new InvalidOperationException(response.Code switch
        {
            "InvalidSession" => "Session expired. Log out and sign in again.",
            "InvalidProject" => "Project rejected. Check the file size and contents or the 20-project limit.",
            "NotFound" => "Project not found or no longer available.",
            "Busy" => "Server is busy. Please retry.",
            "ProjectTooLarge" => "Project exceeds the server transfer limit.",
            _ => "Server request failed: " + response.Code
        });
    }

    private async Task RefreshAsync()
    {
        var r = await NetworkClient.SendAsync("LIST_PROJECTS", Token());
        Ensure(r);
        ProjectsList.ItemsSource = r.Projects ?? Array.Empty<ProjectSummary>();
        StatusText.Text = $"{ProjectsList.Items.Count} project(s). Server transfers support up to 8 MiB of JSON; local files support larger plans.";
    }

    private void ProjectsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Selected is not null) NameBox.Text = Selected.Name;
    }
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RunAsync(RefreshAsync);

    private async Task SaveAsync(bool update)
    {
        if (_snapshot is null || _image is null) throw new InvalidOperationException("Load a floor plan first.");
        var selected = Selected;
        if (update && selected is null) throw new InvalidOperationException("Select a project to overwrite.");
        if (update && MessageBox.Show("Replace the selected server project with the current map?", "Overwrite",
            MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        string name = NameValue();
        string json = await Task.Run(() => ProjectStorage.Serialize(_snapshot,_image, compact: true));
        if (Encoding.UTF8.GetByteCount(json) > FrameCodec.MaxProjectBytes)
            throw new InvalidOperationException("This map is too large for server storage. Save a local .wifimap file instead.");
        string[] args = update ? new[] {Token(),Id(selected!.Id),name} : new[] {Token(),name};
        var result = await NetworkClient.ExchangeAsync(update ? "UPDATE_PROJECT" : "SAVE_PROJECT",args,json);
        Ensure(result.Response);
        SavedCurrentId = result.Response.ProjectId ?? throw new InvalidOperationException("Missing project ID.");
        SavedCurrentName = name;
        RenamedCurrentName = null;
        DeletedCurrent = false;
        await RefreshAsync();
        StatusText.Text = "Current project saved on server.";
    }
    private async void SaveNew_Click(object sender, RoutedEventArgs e) => await RunAsync(() => SaveAsync(false));
    private async void Update_Click(object sender, RoutedEventArgs e) => await RunAsync(() => SaveAsync(true));

    private async void Open_Click(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var selected = Selected ?? throw new InvalidOperationException("Select a project.");
        var result = await NetworkClient.ExchangeAsync("LOAD_PROJECT",new[] {Token(),Id(selected.Id)},null);
        Ensure(result.Response);
        OpenedProject = await Task.Run(() => ProjectStorage.Deserialize(result.Json ?? ""));
        OpenedId = selected.Id;
        OpenedName = selected.Name;
        Close();
    });

    private async void Rename_Click(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var selected = Selected ?? throw new InvalidOperationException("Select a project.");
        string name = NameValue();
        Ensure(await NetworkClient.SendAsync("RENAME_PROJECT",Token(),Id(selected.Id),name));
        if (SavedCurrentId == selected.Id) SavedCurrentName = name;
        else if (_currentId == selected.Id) RenamedCurrentName = name;
        await RefreshAsync();
        StatusText.Text = "Project renamed.";
    });

    private async void Delete_Click(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var selected = Selected ?? throw new InvalidOperationException("Select a project.");
        if (MessageBox.Show("Permanently delete the selected server project? Local files are unaffected.",
            "Delete project",MessageBoxButton.YesNo,MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        Ensure(await NetworkClient.SendAsync("DELETE_PROJECT",Token(),Id(selected.Id)));
        if (SavedCurrentId == selected.Id) { SavedCurrentId = null; SavedCurrentName = null; DeletedCurrent = true; }
        if (_currentId == selected.Id) DeletedCurrent = true;
        await RefreshAsync();
        StatusText.Text = "Project deleted.";
    });

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

~~~~

## WifiHeatMap1/SessionService.cs

~~~~csharp
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace WifiHeatMap1;

public static class SessionService
{
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WifiHeatMap");
    private static readonly string SessionPath = Path.Combine(Folder, "session-token.dat");
    private static string? _currentToken;
    internal static string? CurrentToken => _currentToken;

    // The old roaming AppData email file is deliberately ignored.
    public static void SaveSession(string token)
    {
        _currentToken = token;
        try
        {
            Directory.CreateDirectory(Folder);
            byte[] protectedToken = ProtectedData.Protect(Encoding.UTF8.GetBytes(token),
                null, DataProtectionScope.CurrentUser);
            string temp = SessionPath + ".tmp";
            File.WriteAllBytes(temp, protectedToken);
            File.Move(temp, SessionPath, overwrite: true);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Session persistence failed: {ex.GetType().Name}");
        }
    }

    public static string? GetSavedSession()
    {
        try
        {
            if (!File.Exists(SessionPath)) return null;
            if (new FileInfo(SessionPath).Length > 4096) return null;
            byte[] plaintext = ProtectedData.Unprotect(File.ReadAllBytes(SessionPath),
                null, DataProtectionScope.CurrentUser);
            try
            {
                string token = Encoding.UTF8.GetString(plaintext);
                return token.Length == 64 ? token : null;
            }
            finally { CryptographicOperations.ZeroMemory(plaintext); }
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static void ClearSession()
    {
        _currentToken = null;
        try { File.Delete(SessionPath); }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Session removal failed: {ex.GetType().Name}");
        }
    }

    public static async Task<bool> LogoutAsync()
    {
        string? token = _currentToken;
        // Immediately remove the local session, even if the server cannot be reached.
        ClearSession();
        if (token is null) return true;
        var result = await NetworkClient.SendAsync("LOGOUT", token);
        return result.Success;
    }
}

~~~~

## WifiHeatMap1/UserManualWindow.xaml

~~~~xml
﻿<Window x:Class="WifiHeatMap1.UserManualWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="WiFi Heat Map | User Manual"
        Width="900" Height="700" MinWidth="720" MinHeight="520"
        WindowStartupLocation="CenterOwner" ShowInTaskbar="False"
        Background="#0C1624" FontFamily="Segoe UI">

    <Window.Resources>
        <Style x:Key="Heading" TargetType="TextBlock">
            <Setter Property="Foreground" Value="#72DFCC"/>
            <Setter Property="FontSize" Value="17"/>
            <Setter Property="FontWeight" Value="SemiBold"/>
            <Setter Property="Margin" Value="0,0,0,10"/>
        </Style>
        <Style x:Key="Body" TargetType="TextBlock">
            <Setter Property="Foreground" Value="#D4E1EA"/>
            <Setter Property="FontSize" Value="13"/>
            <Setter Property="TextWrapping" Value="Wrap"/>
            <Setter Property="LineHeight" Value="21"/>
        </Style>
        <Style x:Key="Card" TargetType="Border">
            <Setter Property="Background" Value="#1B3044"/>
            <Setter Property="BorderBrush" Value="#365066"/>
            <Setter Property="BorderThickness" Value="1"/>
            <Setter Property="Padding" Value="17"/>
            <Setter Property="CornerRadius" Value="10"/>
            <Setter Property="Margin" Value="0,0,0,13"/>
        </Style>
        <!-- Modern dark navigation tabs; no default white buttons. -->
        <Style TargetType="TabItem">
            <Setter Property="Foreground" Value="#D4E1EA"/>
            <Setter Property="FontSize" Value="12"/>
            <Setter Property="FontWeight" Value="SemiBold"/>
            <Setter Property="Background" Value="#1A3043"/>
            <Setter Property="Margin" Value="0,0,6,0"/>
            <Setter Property="Padding" Value="14,11"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="TabItem">
                        <Border x:Name="TabSurface"
                                Background="{TemplateBinding Background}"
                                CornerRadius="8,8,0,0"
                                Padding="{TemplateBinding Padding}"
                                BorderBrush="#365066" BorderThickness="1">
                            <ContentPresenter ContentSource="Header"
                                              HorizontalAlignment="Center"
                                              VerticalAlignment="Center"/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsSelected" Value="True">
                                <Setter TargetName="TabSurface" Property="Background" Value="#167C77"/>
                                <Setter TargetName="TabSurface" Property="BorderBrush" Value="#52D7C3"/>
                                <Setter Property="Foreground" Value="White"/>
                            </Trigger>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="TabSurface" Property="Opacity" Value="0.84"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
    </Window.Resources>

    <Grid>
        <Grid.RowDefinitions>
            <RowDefinition Height="92"/>
            <RowDefinition Height="*"/>
            <RowDefinition Height="40"/>
        </Grid.RowDefinitions>

        <Border Grid.Row="0" Background="#111F30" Padding="26,15"
                BorderBrush="#304357" BorderThickness="0,0,0,1">
            <StackPanel>
                <TextBlock Text="WiFi Heat Map | User Manual"
                           Foreground="White" FontSize="22" FontWeight="Bold"/>
                <TextBlock Text="MEASURE  •  SIMULATE  •  OPTIMIZE  •  EXPORT"
                           Foreground="#72DFCC" FontSize="11" Margin="0,6,0,0"/>
            </StackPanel>
        </Border>

        <Border Grid.Row="1" Margin="18" Padding="10" Background="#081527"
                BorderBrush="#2D4459" BorderThickness="1" CornerRadius="10">
            <TabControl Background="Transparent" BorderThickness="0">

                <TabItem Header="Quick Start">
                    <ScrollViewer Background="#081527" VerticalScrollBarVisibility="Auto">
                        <StackPanel Margin="12,19,18,15">
                            <TextBlock Text="Getting started" Style="{StaticResource Heading}"/>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="1. Load a floor plan" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="Click Load Floor Plan and choose a PNG, JPG, JPEG or BMP. The same image is shared by Live Survey and Predictive Plan."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="2. Calibrate distance" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="Click Calibrate Distance. Drag along a known length and enter its real distance in meters. Calibration is shared by both workspaces."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="3. Choose a workspace" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="Live Survey records real signal samples and generates IDW interpolation. Predictive Plan models a virtual router and wall attenuation. Switching tabs keeps their data separate."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="4. Save or export" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="Save Project creates an editable .wifimap file. Server Projects lists, saves, renames and deletes projects in your authenticated account. Account Settings changes your display name or password and can delete the account. Export PDF Report creates a shareable, read-only report."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                        </StackPanel>
                    </ScrollViewer>
                </TabItem>

                <TabItem Header="Live Survey">
                    <ScrollViewer Background="#081527" VerticalScrollBarVisibility="Auto">
                        <StackPanel Margin="12,19,18,15">
                            <TextBlock Text="Measure actual WiFi signal" Style="{StaticResource Heading}"/>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="Select the access point" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="Click Refresh Wi-Fi Networks and select an SSID/BSSID. A BSSID identifies one access-point radio. Measurements from different BSSIDs are not combined."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="Record samples" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="Stand at a real location with your laptop and click the matching location on the floor plan. Each sample records the scanned RSSI in dBm and shows a numbered blue marker."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="Generate the IDW map" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="Take at least three measurements at different places. IDW estimates RSSI between measurements. It is not a method of locating the physical router."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="Clear Measurements" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="Deletes only survey samples. The virtual router and drawn walls in Predictive Plan remain untouched."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                        </StackPanel>
                    </ScrollViewer>
                </TabItem>

                <TabItem Header="Predictive Plan">
                    <ScrollViewer Background="#081527" VerticalScrollBarVisibility="Auto">
                        <StackPanel Margin="12,19,18,15">
                            <TextBlock Text="Simulate router coverage" Style="{StaticResource Heading}"/>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="Place or move a router" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="Select Place / move virtual router and click the image. Click elsewhere to change its location. The prediction uses your calibrated scale and wall layout."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="Draw walls" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="Choose Draw wall segments, select a material, and drag along a wall. Default losses are glass 2 dB, drywall 3 dB, brick 6 dB, concrete 12 dB, or your custom value."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="Generate Prediction" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="The map is an estimated RSSI field from a simplified distance-and-wall-loss model. It does not use Live Survey samples."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="Clear Router &amp; Walls" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="Deletes the predictive router and walls without removing Live Survey measurements."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                        </StackPanel>
                    </ScrollViewer>
                </TabItem>

                <TabItem Header="Save &amp; Export">
                    <ScrollViewer Background="#081527" VerticalScrollBarVisibility="Auto">
                        <StackPanel Margin="12,19,18,15">
                            <TextBlock Text="Editable projects and PDF reports" Style="{StaticResource Heading}"/>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="Save / Open / Save As" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="A .wifimap file stores the original floor-plan image, survey BSSID and RSSI samples, calibration, walls, materials and virtual router. Open Project restores those editable objects."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="Export PDF Report" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="Click Export PDF Report in the PROJECT area and choose a .pdf filename. The report contains an overview, the measured map and sample table, predictive map and wall table, and router optimization with methodology. You can open the PDF in Google Drive, a browser or a PDF viewer."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="Your project is not changed" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="Export does not replace your .wifimap file and does not move the virtual router. The report is created from a snapshot of both workspaces, even if one tab is currently hidden."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="Sharing and privacy" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="Reports may contain a building layout, network SSID/BSSID and measurement positions. Inspect the PDF before sharing it publicly."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                        </StackPanel>
                    </ScrollViewer>
                </TabItem>

                <TabItem Header="Optimization">
                    <ScrollViewer Background="#081527" VerticalScrollBarVisibility="Auto">
                        <StackPanel Margin="12,19,18,15">
                            <TextBlock Text="Find a better simulated router position" Style="{StaticResource Heading}"/>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="Run the optimizer" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="In Predictive Plan, calibrate distance, draw walls and enter a coverage target (e.g. -67 dBm). Click Find Best Router Position. The green BEST marker is a recommendation only; Apply Suggested Position moves the router."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="Optimization in PDF reports" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="When a virtual router exists, exporting a PDF recalculates the current and best estimated coverage using grid candidates and evolutionary search from the same captured project data. It does not modify the router or your project."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="Limitations" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="The optimizer uses a property coverage mask from a compatible ONNX room-segmentation model with room-gap repair and OCR labels for patios, terraces and balconies, or a labeled classical fallback. All included areas have equal coverage weight; inspect and correct the estimated property boundary. It evaluates grid candidates and evolves candidate positions using selection, crossover and mutation. Detection can be imperfect; inspect the preview. Interference, furniture and mounting constraints are not modeled."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                            <Border Style="{StaticResource Card}">
                                <StackPanel>
                                    <TextBlock Text="Common problems" Style="{StaticResource Heading}"/>
                                    <TextBlock Text="If no WiFi networks appear, check the adapter and Windows location permission. If your heat map is empty, Live Survey needs three samples and Predictive Plan needs a router. The optimizer should be run after calibration."
                                               Style="{StaticResource Body}"/>
                                </StackPanel>
                            </Border>
                        </StackPanel>
                    </ScrollViewer>
                </TabItem>
            </TabControl>
        </Border>

        <Border Grid.Row="2" Background="#111F30" BorderBrush="#304357"
                BorderThickness="0,1,0,0">
            <TextBlock Text="WiFi Heat Map  |  User Manual  |  PDF Report Edition"
                       Foreground="#9CB1C1" FontSize="11"
                       HorizontalAlignment="Center" VerticalAlignment="Center"/>
        </Border>
    </Grid>
</Window>
~~~~

## WifiHeatMap1/UserManualWindow.xaml.cs

~~~~csharp
﻿
using System.Windows;

namespace WifiHeatMap1
{
    public partial class UserManualWindow : Window
    {
        public UserManualWindow()
        {
            InitializeComponent();
        }
    }
}

~~~~

## WifiHeatMap1/WallModel.cs

~~~~csharp
﻿using System;
using System.Windows;

namespace WifiHeatMap1
{
    public enum WallMaterial
    {
        Drywall,    // -3 dB
        Glass,      // -2 dB
        Brick,      // -6 dB
        Concrete,   // -12 dB
        Custom      // User-defined attenuation
    }

    public class WallSegment
    {
        public Point Start { get; set; }
        public Point End { get; set; }
        public WallMaterial Material { get; set; }
        public double CustomAttenuationDb { get; set; } = 3.0;

        public double AttenuationDb => Material switch
        {
            WallMaterial.Glass => 2.0,
            WallMaterial.Drywall => 3.0,
            WallMaterial.Brick => 6.0,
            WallMaterial.Concrete => 12.0,
            WallMaterial.Custom => CustomAttenuationDb,
            _ => 3.0
        };

        public bool IntersectsLine(Point p1, Point p2)
        {
            return FastLineIntersection(p1, p2, Start, End);
        }

        private static bool FastLineIntersection(Point p1, Point p2, Point p3, Point p4)
        {
            double d = (p2.X - p1.X) * (p4.Y - p3.Y) - (p2.Y - p1.Y) * (p4.X - p3.X);
            if (Math.Abs(d) < 1e-9) return false;

            double u = ((p3.X - p1.X) * (p4.Y - p3.Y) - (p3.Y - p1.Y) * (p4.X - p3.X)) / d;
            double v = ((p3.X - p1.X) * (p2.Y - p1.Y) - (p3.Y - p1.Y) * (p2.X - p1.X)) / d;

            return (u >= 0 && u <= 1 && v >= 0 && v <= 1);
        }
    }

    public class SamplePoint
    {
        public Point Position { get; set; }
        public double Rssi { get; set; }
    }
}
~~~~

## WifiHeatMap1/WifiHeatMap1.csproj

~~~~xml
﻿<Project Sdk="Microsoft.NET.Sdk">
	<PropertyGroup>
		<OutputType>WinExe</OutputType>
		<TargetFramework>net8.0-windows10.0.19041.0</TargetFramework>
		<Nullable>enable</Nullable>
		<ImplicitUsings>enable</ImplicitUsings>
		<UseWPF>true</UseWPF>
	</PropertyGroup>

	<ItemGroup>
		<PackageReference Include="Google.Apis.Auth" Version="1.78.0" />
		<PackageReference Include="System.Security.Cryptography.ProtectedData" Version="8.0.0" />
		<PackageReference Include="QuestPDF" Version="2026.9.1" />
	</ItemGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.ML.OnnxRuntime" Version="1.20.1" />
    <None Update="Models\floorplan_ai.onnx" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
  </ItemGroup>
  <ItemGroup>
    <Compile Include="..\Shared\NetworkProtocol.cs" Link="Networking\NetworkProtocol.cs" />
    <Compile Include="..\Shared\TlsConfiguration.cs" Link="Networking\TlsConfiguration.cs" />
    <Compile Include="..\Shared\NetworkSettings.cs" Link="Networking\NetworkSettings.cs" />
  </ItemGroup>
</Project>

~~~~

## WifiHeatMap1/WifiPdfReportService.cs

~~~~csharp
﻿
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

// Fix CS0104 ambiguous references.
using Document = QuestPDF.Fluent.Document;
using Colors = QuestPDF.Helpers.Colors;
using IContainer = QuestPDF.Infrastructure.IContainer;

namespace WifiHeatMap1
{
    public sealed class PdfSurveySample
    {
        public int Number { get; init; }
        public double X { get; init; }
        public double Y { get; init; }
        public double Rssi { get; init; }
    }

    public sealed class PdfWall
    {
        public int Number { get; init; }
        public string Material { get; init; } = "Drywall";
        public double LossDb { get; init; }
        public double X1 { get; init; }
        public double Y1 { get; init; }
        public double X2 { get; init; }
        public double Y2 { get; init; }
    }

    public sealed class PdfOptimization
    {
        public double? CurrentCoverage { get; init; }
        public double BestGridCoverage { get; init; }
        public double BestX { get; init; }
        public double BestY { get; init; }
        public int CandidateCount { get; init; }
        public int EvaluationPointCount { get; init; }
    }

    public sealed class PdfReportData
    {
        public string ProjectName { get; init; } = "Untitled project";
        public string FloorPlanName { get; init; } = "floorplan.png";
        public DateTime ExportedAt { get; init; }
        public double MapWidth { get; init; }
        public double MapHeight { get; init; }
        public double MapUnitsPerMeter { get; init; }
        public bool IsCalibrated { get; init; }
        public bool HasUnsavedChanges { get; init; }
        public string SurveySsid { get; init; } = "Not selected";
        public string SurveyBssid { get; init; } = "Not selected";
        public List<PdfSurveySample> Samples { get; init; } = new();
        public List<PdfWall> Walls { get; init; } = new();
        public double? RouterX { get; init; }
        public double? RouterY { get; init; }
        public double TargetRssi { get; set; } = -67;
        public PdfOptimization? Optimization { get; set; }
        public byte[] SurveyImage { get; set; } = Array.Empty<byte>();
        public byte[] PredictiveImage { get; set; } = Array.Empty<byte>();
    }

    public static class WifiPdfReportService
    {
        private const string Navy = "#172B3D";
        private const string Teal = "#137D78";
        private const string Slate = "#50667A";
        private const string Soft = "#EDF4F6";
        private const string Line = "#DCE6EB";

        public static void Generate(string path, PdfReportData data)
        {
            QuestPDF.Settings.License = LicenseType.Community;
            QuestPDF.Settings.UseSystemFonts = true;

            string temporaryPath = path + ".tmp.pdf";

            try
            {
                Document.Create(document =>
                {
                    // ==========================================
                    // PAGE 1 - PROJECT OVERVIEW
                    // ==========================================

                    document.Page(page =>
                    {
                        SetPage(page, "OVERVIEW");

                        page.Content().Column(col =>
                        {
                            col.Spacing(13);

                            col.Item()
                                .Text("WiFi Coverage Analysis")
                                .FontSize(25)
                                .Bold()
                                .FontColor(Navy);

                            col.Item()
                                .Text("Project: " + Short(data.ProjectName, 110))
                                .FontSize(12)
                                .FontColor(Slate);

                            col.Item().Text(
                                "Generated: " +
                                data.ExportedAt.ToString(
                                    "yyyy-MM-dd HH:mm",
                                    CultureInfo.InvariantCulture));

                            col.Item().Row(row =>
                            {
                                row.RelativeItem().Element(c =>
                                    Stat(c, "SURVEY SAMPLES",
                                        data.Samples.Count.ToString()));

                                row.ConstantItem(10);

                                row.RelativeItem().Element(c =>
                                    Stat(c, "WALL SEGMENTS",
                                        data.Walls.Count.ToString()));

                                row.ConstantItem(10);

                                row.RelativeItem().Element(c =>
                                    Stat(c, "VIRTUAL ROUTER",
                                        data.RouterX.HasValue
                                            ? "Placed"
                                            : "None"));
                            });

                            col.Item()
                                .Text("Project details")
                                .FontSize(15)
                                .Bold()
                                .FontColor(Teal);

                            col.Item().Text(
                                "Floor plan: " +
                                Short(data.FloorPlanName, 110));

                            col.Item().Text(
                                $"Image coordinates: " +
                                $"{data.MapWidth:F0} x " +
                                $"{data.MapHeight:F0} map units");

                            col.Item().Text(
                                $"Scale: {data.MapUnitsPerMeter:F2} " +
                                "map units/m " +
                                (data.IsCalibrated
                                    ? "(calibrated)"
                                    : "(uncalibrated default)"));

                            col.Item().Text(
                                "Survey SSID: " +
                                Short(data.SurveySsid, 110));

                            col.Item().Text(
                                "Survey BSSID: " +
                                Short(data.SurveyBssid, 110));

                            col.Item().Text(
                                $"Predictive coverage target: " +
                                $"{data.TargetRssi:F0} dBm");

                            col.Item()
                                .Text("How to interpret this report")
                                .FontSize(15)
                                .Bold()
                                .FontColor(Teal);

                            col.Item().Text(
                                "Measured coverage is estimated from real " +
                                "RSSI samples using inverse-distance " +
                                "weighting (IDW). Predictive coverage " +
                                "is calculated from a simplified " +
                                "distance-and-wall-loss model. " +
                                "The two workspaces are separate and " +
                                "are not fused into a single measurement.");

                            if (!data.IsCalibrated)
                            {
                                col.Item().Element(c =>
                                    Notice(c,
                                        "Warning: scale was not calibrated. " +
                                        "Physical distances and predictive " +
                                        "coverage scores may be misleading."));
                            }

                            if (data.HasUnsavedChanges)
                            {
                                col.Item().Element(c =>
                                    Notice(c,
                                        "This PDF includes the current " +
                                        "in-memory workspace, including " +
                                        "changes not yet saved to the " +
                                        ".wifimap project."));
                            }

                            col.Item().Element(c =>
                                Notice(c,
                                    "Privacy: this report may disclose " +
                                    "your floor plan, WiFi SSID/BSSID, " +
                                    "measurement positions and router " +
                                    "location. Review before sharing."));
                        });
                    });

                    // ==========================================
                    // PAGE 2 - LIVE SURVEY
                    // ==========================================

                    document.Page(page =>
                    {
                        SetPage(page, "LIVE SURVEY");

                        page.Content().Column(col =>
                        {
                            col.Spacing(10);

                            col.Item()
                                .Text("Measured WiFi Coverage")
                                .FontSize(21)
                                .Bold()
                                .FontColor(Navy);

                            col.Item()
                                .Text(
                                    "Actual RSSI sample points and the " +
                                    "IDW map (when 3 or more points exist).")
                                .FontColor(Slate);

                            col.Item()
                                .Height(330)
                                .Image(data.SurveyImage)
                                .FitArea();

                            col.Item()
                                .Text(
                                    $"Sample count: {data.Samples.Count}" +
                                    (data.Samples.Count >= 3
                                        ? " - IDW generated"
                                        : " - not enough samples for IDW"))
                                .FontColor(Teal)
                                .SemiBold();

                            if (data.Samples.Count > 0)
                            {
                                col.Item().Text(
                                    $"RSSI minimum: " +
                                    $"{data.Samples.Min(s => s.Rssi):F1} dBm" +
                                    "   |   " +
                                    $"maximum: " +
                                    $"{data.Samples.Max(s => s.Rssi):F1} dBm" +
                                    "   |   " +
                                    $"mean: " +
                                    $"{data.Samples.Average(s => s.Rssi):F1} dBm");

                                col.Item()
                                    .Text("Recorded measurements (first 10)")
                                    .FontSize(12)
                                    .Bold()
                                    .FontColor(Teal);

                                col.Item().Table(t =>
                                {
                                    t.ColumnsDefinition(c =>
                                    {
                                        c.ConstantColumn(40);
                                        c.RelativeColumn();
                                        c.RelativeColumn();
                                        c.RelativeColumn();
                                    });

                                    t.Header(h =>
                                    {
                                        h.Cell()
                                            .Element(TableHead)
                                            .Text("#");

                                        h.Cell()
                                            .Element(TableHead)
                                            .Text("X");

                                        h.Cell()
                                            .Element(TableHead)
                                            .Text("Y");

                                        h.Cell()
                                            .Element(TableHead)
                                            .Text("RSSI (dBm)");
                                    });

                                    foreach (PdfSurveySample s
                                             in data.Samples.Take(10))
                                    {
                                        t.Cell()
                                            .Element(TableCell)
                                            .Text(s.Number.ToString());

                                        t.Cell()
                                            .Element(TableCell)
                                            .Text(s.X.ToString("F1"));

                                        t.Cell()
                                            .Element(TableCell)
                                            .Text(s.Y.ToString("F1"));

                                        t.Cell()
                                            .Element(TableCell)
                                            .Text(s.Rssi.ToString("F1"));
                                    }
                                });
                            }
                            else
                            {
                                col.Item()
                                    .Text(
                                        "No survey measurements were " +
                                        "recorded in this project.")
                                    .FontColor(Slate);
                            }

                            if (data.Samples.Count > 10)
                            {
                                col.Item()
                                    .Text(
                                        $"{data.Samples.Count - 10} " +
                                        "additional measurements " +
                                        "are not listed here.")
                                    .FontSize(8)
                                    .FontColor(Slate);
                            }
                        });
                    });

                    // ==========================================
                    // PAGE 3 - PREDICTIVE PLAN
                    // ==========================================

                    document.Page(page =>
                    {
                        SetPage(page, "PREDICTIVE PLANNING");

                        page.Content().Column(col =>
                        {
                            col.Spacing(10);

                            col.Item()
                                .Text("Predictive WiFi Coverage")
                                .FontSize(21)
                                .Bold()
                                .FontColor(Navy);

                            col.Item()
                                .Text(
                                    "Red AP = current router; " +
                                    "green BEST = suggested candidate. " +
                                    "Walls use material colors.")
                                .FontColor(Slate);

                            col.Item()
                                .Height(330)
                                .Image(data.PredictiveImage)
                                .FitArea();

                            col.Item()
                                .Text(
                                    data.RouterX.HasValue
                                        ? $"Current router: " +
                                          $"({data.RouterX:F1}, " +
                                          $"{data.RouterY:F1}) map units"
                                        : "No virtual router placed; " +
                                          "the image shows the floor plan " +
                                          "and walls only.")
                                .FontColor(Teal)
                                .SemiBold();

                            col.Item()
                                .Text("Walls (first 10)")
                                .FontSize(12)
                                .Bold()
                                .FontColor(Teal);

                            if (data.Walls.Count > 0)
                            {
                                col.Item().Table(t =>
                                {
                                    t.ColumnsDefinition(c =>
                                    {
                                        c.ConstantColumn(35);
                                        c.RelativeColumn();
                                        c.ConstantColumn(65);
                                        c.RelativeColumn(2);
                                    });

                                    t.Header(h =>
                                    {
                                        h.Cell()
                                            .Element(TableHead)
                                            .Text("#");

                                        h.Cell()
                                            .Element(TableHead)
                                            .Text("Material");

                                        h.Cell()
                                            .Element(TableHead)
                                            .Text("Loss");

                                        h.Cell()
                                            .Element(TableHead)
                                            .Text("Start -> End (map units)");
                                    });

                                    foreach (PdfWall w
                                             in data.Walls.Take(10))
                                    {
                                        t.Cell()
                                            .Element(TableCell)
                                            .Text(w.Number.ToString());

                                        t.Cell()
                                            .Element(TableCell)
                                            .Text(w.Material);

                                        t.Cell()
                                            .Element(TableCell)
                                            .Text($"{w.LossDb:F1} dB");

                                        t.Cell()
                                            .Element(TableCell)
                                            .Text(
                                                $"({w.X1:F0}, {w.Y1:F0})" +
                                                " -> " +
                                                $"({w.X2:F0}, {w.Y2:F0})");
                                    }
                                });
                            }
                            else
                            {
                                col.Item()
                                    .Text("No walls were drawn.")
                                    .FontColor(Slate);
                            }

                            if (data.Walls.Count > 10)
                            {
                                col.Item()
                                    .Text(
                                        $"{data.Walls.Count - 10} " +
                                        "additional wall segments " +
                                        "are not listed here.")
                                    .FontSize(8)
                                    .FontColor(Slate);
                            }
                        });
                    });

                    // ==========================================
                    // PAGE 4 - OPTIMIZATION & METHODOLOGY
                    // ==========================================

                    document.Page(page =>
                    {
                        SetPage(page, "ANALYSIS & METHODOLOGY");

                        page.Content().Column(col =>
                        {
                            col.Spacing(13);

                            col.Item()
                                .Text("Router Optimization & Methodology")
                                .FontSize(20)
                                .Bold()
                                .FontColor(Navy);

                            col.Item()
                                .Text("Optimization summary")
                                .FontSize(15)
                                .Bold()
                                .FontColor(Teal);

                            if (data.Optimization != null)
                            {
                                PdfOptimization o = data.Optimization;

                                col.Item().Row(row =>
                                {
                                    row.RelativeItem().Element(c =>
                                        Stat(c,
                                            "CURRENT COVERAGE",
                                            o.CurrentCoverage.HasValue
                                                ? $"{o.CurrentCoverage.Value:F1}%"
                                                : "N/A"));

                                    row.ConstantItem(10);

                                    row.RelativeItem().Element(c =>
                                        Stat(c,
                                            "BEST CANDIDATE",
                                            $"{o.BestGridCoverage:F1}%"));
                                });

                                col.Item().Text(
                                    $"Suggested router: " +
                                    $"({o.BestX:F1}, {o.BestY:F1}) " +
                                    "map units");

                                col.Item().Text(
                                    $"Positions tested: " +
                                    $"{o.CandidateCount}; " +
                                    $"receiver points per candidate: " +
                                    $"{o.EvaluationPointCount}.");

                                if (o.CurrentCoverage.HasValue &&
                                    o.BestGridCoverage <
                                    o.CurrentCoverage.Value)
                                {
                                    col.Item().Element(c =>
                                        Notice(c,
                                            "The best searched grid point " +
                                            "scores worse than the existing " +
                                            "router. Keep the existing " +
                                            "router unless other constraints " +
                                            "justify moving it."));
                                }
                            }
                            else
                            {
                                col.Item()
                                    .Text(
                                        "Router optimization was not " +
                                        "calculated because no virtual " +
                                        "router has been placed.")
                                    .FontColor(Slate);
                            }

                            col.Item()
                                .Text("Predictive RSSI equation")
                                .FontSize(15)
                                .Bold()
                                .FontColor(Teal);

                            col.Item()
                                .Background(Soft)
                                .Padding(12)
                                .Text(
                                    "RSSI = 20 - " +
                                    "[20 * log10(max(0.5, distance_m)) + 40] " +
                                    "- sum(wall losses)")
                                .FontSize(10)
                                .FontColor(Navy);

                            col.Item().Text(
                                "The predicted RSSI is calculated " +
                                "using the router-to-point distance " +
                                "after map calibration, with attenuation " +
                                "subtracted for each crossed wall. " +
                                "Wall assumptions: glass 2 dB, " +
                                "drywall 3 dB, brick 6 dB, " +
                                "concrete 12 dB, or the entered " +
                                "custom value.");

                            col.Item()
                                .Text("Optimization objective")
                                .FontSize(15)
                                .Bold()
                                .FontColor(Teal);

                            col.Item().Text(
                                $"The program samples points across " +
                                "detected usable property areas (including labeled patios and terraces) and counts " +
                                "what fraction have modeled RSSI >= " +
                                $"{data.TargetRssi:F0} dBm. " +
                                "Grid search and evolutionary refinement select a candidate " +
                                "with average RSSI breaking ties.");

                            col.Item()
                                .Text("Limitations")
                                .FontSize(15)
                                .Bold()
                                .FontColor(Teal);

                            col.Item().Text(
                                "This is a simplified mathematical " +
                                "simulation, not a certified radio survey. " +
                                "Property coverage detection can misclassify rooms, amenities and exterior boundaries. " +
                                "It does not establish suitable mounting " +
                                "positions, antenna patterns, interference, " +
                                "furniture or channel congestion. " +
                                "The suggested candidate is not necessarily " +
                                "the globally optimal location.");

                            col.Item().Text(
                                "The report's optimization is recalculated " +
                                "from the captured project state. " +
                                "The green BEST marker on the predictive " +
                                "map indicates the new recommendation; " +
                                "the red AP marker indicates the " +
                                "actual virtual router.")
                                .FontSize(9)
                                .FontColor(Slate);
                        });
                    });

                }).GeneratePdf(temporaryPath);

                File.Move(temporaryPath, path, true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        }

        // ==========================================
        // PDF PAGE LAYOUT
        // ==========================================

        private static void SetPage(
            PageDescriptor page,
            string section)
        {
            page.Size(PageSizes.A4);
            page.Margin(34);
            page.PageColor(Colors.White);

            page.DefaultTextStyle(t =>
                t.FontFamily("Arial")
                 .FontSize(9)
                 .FontColor(Navy));

            page.Header()
                .BorderBottom(1)
                .BorderColor(Line)
                .PaddingBottom(10)
                .Row(r =>
                {
                    r.RelativeItem()
                        .Text("WIFI HEAT MAP / NETWORK ANALYSIS")
                        .Bold()
                        .FontSize(10)
                        .FontColor(Teal);

                    r.AutoItem()
                        .Text(section)
                        .FontSize(8)
                        .FontColor(Slate);
                });

            page.Footer()
                .BorderTop(1)
                .BorderColor(Line)
                .PaddingTop(8)
                .AlignRight()
                .Text(t =>
                {
                    t.Span("WiFi Heat Map  |  Page ");
                    t.CurrentPageNumber();
                });
        }

        // ==========================================
        // STATISTICS CARD
        // ==========================================

        private static void Stat(
            IContainer container,
            string label,
            string value)
        {
            container
                .Background(Soft)
                .Border(1)
                .BorderColor(Line)
                .Padding(11)
                .Column(col =>
                {
                    col.Spacing(6);

                    col.Item()
                        .Text(label)
                        .FontSize(8)
                        .FontColor(Slate);

                    col.Item()
                        .Text(value)
                        .FontSize(17)
                        .Bold()
                        .FontColor(Teal);
                });
        }

        // ==========================================
        // WARNING BOX
        // ==========================================

        private static void Notice(
            IContainer container,
            string message)
        {
            container
                .Background("#FFF1DC")
                .Border(1)
                .BorderColor("#E6CC9A")
                .Padding(10)
                .Text(message)
                .FontColor("#75501D");
        }

        // ==========================================
        // TABLE STYLES
        // ==========================================

        private static IContainer TableHead(
            IContainer container)
        {
            return container
                .Background(Soft)
                .BorderBottom(1)
                .BorderColor(Line)
                .Padding(5);
        }

        private static IContainer TableCell(
            IContainer container)
        {
            return container
                .BorderBottom(1)
                .BorderColor(Line)
                .Padding(5);
        }

        private static string Short(
            string text,
            int max)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return "(not provided)";
            }

            return text.Length <= max
                ? text
                : text.Substring(0, max - 3) + "...";
        }
    }
}
~~~~

## WifiHeatMap1/WifiScannerService.cs

~~~~csharp
﻿
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace WifiHeatMap1
{
    // Preserves the data contract used by DashboardWindow.xaml.cs.
    public class AccessPointInfo
    {
        public string Ssid { get; set; } = string.Empty;
        public string Bssid { get; set; } = string.Empty;
        public int SignalQuality { get; set; }
        public int Rssi { get; set; }
    }

    /// <summary>
    /// A native Windows WLAN scanner implemented with C# P/Invoke.
    /// The radio driver measures RSSI; this class requests scans, reads the
    /// native BSS list and converts its results into AccessPointInfo objects.
    /// No third-party Wi-Fi library is used.
    /// </summary>
    public sealed class WifiScannerService
    {
        private const uint ClientVersion = 2;
        private const uint NotificationSourceAcm = 0x00000008;
        private const int ScanCompletedCode = 7;
        private const int ScanFailedCode = 8;
        private const uint BssTypeAny = 3;
        private const int ScanTimeoutMilliseconds = 4500;

        // Native WLAN_INTERFACE_INFO_LIST = 8-byte header + 532-byte entries.
        private const int InterfaceListHeaderSize = 8;
        private const int InterfaceEntrySize = 532;

        // Native WLAN_BSS_LIST = 8-byte header + 360-byte WLAN_BSS_ENTRY items.
        // The offsets below are from the Windows SDK's WLAN_BSS_ENTRY layout.
        private const int BssListHeaderSize = 8;
        private const int BssEntrySize = 360;
        private const int SsidLengthOffset = 0;
        private const int SsidBytesOffset = 4;
        private const int BssidOffset = 40;
        private const int RssiOffset = 56;

        private sealed class ScanState : IDisposable
        {
            public ManualResetEventSlim Completed { get; } = new(false);
            public int FailedFlag;
            public void Dispose() => Completed.Dispose();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WlanNotificationData
        {
            public uint NotificationSource;
            public int NotificationCode;
            public Guid InterfaceGuid;
            public uint DataSize;
            public IntPtr Data;
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void WlanNotificationCallback(
            ref WlanNotificationData notification, IntPtr context);

        [DllImport("wlanapi.dll", ExactSpelling = true)]
        private static extern uint WlanOpenHandle(
            uint clientVersion, IntPtr reserved,
            out uint negotiatedVersion, out IntPtr clientHandle);

        [DllImport("wlanapi.dll", ExactSpelling = true)]
        private static extern uint WlanCloseHandle(
            IntPtr clientHandle, IntPtr reserved);

        [DllImport("wlanapi.dll", ExactSpelling = true)]
        private static extern uint WlanEnumInterfaces(
            IntPtr clientHandle, IntPtr reserved,
            out IntPtr interfaceList);

        [DllImport("wlanapi.dll", ExactSpelling = true)]
        private static extern uint WlanScan(
            IntPtr clientHandle, ref Guid interfaceGuid,
            IntPtr ssid, IntPtr informationElements, IntPtr reserved);

        [DllImport("wlanapi.dll", ExactSpelling = true)]
        private static extern uint WlanGetNetworkBssList(
            IntPtr clientHandle, ref Guid interfaceGuid,
            IntPtr ssid, uint bssType,
            [MarshalAs(UnmanagedType.Bool)] bool securityEnabled,
            IntPtr reserved, out IntPtr bssList);

        [DllImport("wlanapi.dll", ExactSpelling = true)]
        private static extern uint WlanRegisterNotification(
            IntPtr clientHandle, uint notificationSource,
            [MarshalAs(UnmanagedType.Bool)] bool ignoreDuplicate,
            WlanNotificationCallback callback,
            IntPtr callbackContext, IntPtr reserved,
            out uint previousNotificationSource);

        [DllImport("wlanapi.dll", ExactSpelling = true)]
        private static extern void WlanFreeMemory(IntPtr memory);

        /// <summary>
        /// Initiates new scans, waits for completion and returns measured RSSI.
        /// This synchronous compatibility method can pause the UI for up to
        /// roughly 4.5 seconds; an async dashboard can call it via Task.Run.
        /// </summary>
        public List<AccessPointInfo> ScanNetworks()
        {
            Check(WlanOpenHandle(ClientVersion, IntPtr.Zero, out _,
                out IntPtr handle), "WlanOpenHandle");

            // Create notification events before registering the native callback.
            var scanStates = new Dictionary<Guid, ScanState>();
            WlanNotificationCallback? callback = null;

            try
            {
                List<Guid> interfaces = GetInterfaceGuids(handle);
                if (interfaces.Count == 0)
                    throw new InvalidOperationException(
                        "Windows did not find an enabled Wi-Fi adapter.");

                foreach (Guid guid in interfaces)
                    scanStates.Add(guid, new ScanState());

                callback = (ref WlanNotificationData notification,
                            IntPtr context) =>
                {
                    try
                    {
                        if (notification.NotificationSource != NotificationSourceAcm)
                            return;

                        if (notification.NotificationCode != ScanCompletedCode &&
                            notification.NotificationCode != ScanFailedCode)
                            return;

                        if (!scanStates.TryGetValue(notification.InterfaceGuid,
                            out ScanState? state))
                            return;

                        if (notification.NotificationCode == ScanFailedCode)
                            Interlocked.Exchange(ref state.FailedFlag, 1);

                        state.Completed.Set();
                    }
                    catch (Exception ex)
                    {
                        // Never let an exception escape a native callback.
                        Debug.WriteLine("WLAN notification error: " + ex.Message);
                    }
                };

                Check(WlanRegisterNotification(handle, NotificationSourceAcm,
                    false, callback, IntPtr.Zero, IntPtr.Zero, out _),
                    "WlanRegisterNotification");

                // Start all adapters before waiting, avoiding one long scan
                // delay per adapter when more than one Wi-Fi card is present.
                foreach (Guid guidValue in interfaces)
                {
                    Guid guid = guidValue;
                    Check(WlanScan(handle, ref guid, IntPtr.Zero,
                        IntPtr.Zero, IntPtr.Zero), "WlanScan");
                }

                var all = new List<AccessPointInfo>();

                foreach (Guid guidValue in interfaces)
                {
                    ScanState state = scanStates[guidValue];
                    if (!state.Completed.Wait(ScanTimeoutMilliseconds))
                        throw new TimeoutException(
                            "The Wi-Fi scan did not finish within 4.5 seconds. " +
                            "No potentially stale RSSI sample was recorded.");

                    if (Volatile.Read(ref state.FailedFlag) != 0)
                        throw new InvalidOperationException(
                            "Windows reported that the Wi-Fi scan failed.");

                    Guid guid = guidValue;
                    all.AddRange(ReadBssEntries(handle, ref guid));
                }

                // The dashboard selects an AP by BSSID. If multiple adapters
                // detect that BSSID, retain the strongest result in this scan.
                return all.GroupBy(ap => ap.Bssid,
                        StringComparer.OrdinalIgnoreCase)
                    .Select(group => group.OrderByDescending(ap => ap.Rssi).First())
                    .OrderByDescending(ap => ap.Rssi)
                    .ToList();
            }
            finally
            {
                // Closing the WLAN handle unregisters the callback.
                WlanCloseHandle(handle, IntPtr.Zero);
                GC.KeepAlive(callback);

                foreach (ScanState state in scanStates.Values)
                    state.Dispose();
            }
        }

        private static List<Guid> GetInterfaceGuids(IntPtr handle)
        {
            IntPtr nativeList = IntPtr.Zero;
            try
            {
                Check(WlanEnumInterfaces(handle, IntPtr.Zero,
                    out nativeList), "WlanEnumInterfaces");

                uint count = unchecked((uint)Marshal.ReadInt32(nativeList));
                if (count > 64)
                    throw new InvalidDataException(
                        "Windows returned an invalid Wi-Fi interface count.");

                var result = new List<Guid>();
                for (int i = 0; i < (int)count; i++)
                {
                    IntPtr entry = IntPtr.Add(nativeList,
                        InterfaceListHeaderSize + i * InterfaceEntrySize);
                    result.Add(Marshal.PtrToStructure<Guid>(entry));
                }
                return result;
            }
            finally
            {
                if (nativeList != IntPtr.Zero)
                    WlanFreeMemory(nativeList);
            }
        }

        private static List<AccessPointInfo> ReadBssEntries(
            IntPtr handle, ref Guid guid)
        {
            IntPtr nativeList = IntPtr.Zero;
            try
            {
                Check(WlanGetNetworkBssList(handle, ref guid,
                    IntPtr.Zero, BssTypeAny, false, IntPtr.Zero,
                    out nativeList), "WlanGetNetworkBssList");

                int totalSize = Marshal.ReadInt32(nativeList, 0);
                uint count = unchecked((uint)Marshal.ReadInt32(nativeList, 4));

                if (totalSize < BssListHeaderSize ||
                    count > (uint)((totalSize - BssListHeaderSize) / BssEntrySize))
                {
                    throw new InvalidDataException(
                        "Windows returned a malformed Wi-Fi BSS list.");
                }

                var result = new List<AccessPointInfo>();
                for (int i = 0; i < (int)count; i++)
                {
                    IntPtr entry = IntPtr.Add(nativeList,
                        BssListHeaderSize + i * BssEntrySize);

                    int ssidLength = Marshal.ReadInt32(entry, SsidLengthOffset);
                    if (ssidLength < 0 || ssidLength > 32)
                        continue;

                    int rssi = Marshal.ReadInt32(entry, RssiOffset);
                    if (rssi >= 0 || rssi < -120)
                        continue;

                    byte[] ssidBytes = new byte[ssidLength];
                    if (ssidLength > 0)
                    {
                        Marshal.Copy(IntPtr.Add(entry, SsidBytesOffset),
                            ssidBytes, 0, ssidLength);
                    }

                    byte[] mac = new byte[6];
                    Marshal.Copy(IntPtr.Add(entry, BssidOffset), mac, 0, 6);

                    string ssid = Encoding.UTF8.GetString(ssidBytes);
                    if (string.IsNullOrWhiteSpace(ssid))
                        ssid = "[Hidden network]";

                    result.Add(new AccessPointInfo
                    {
                        Ssid = ssid,
                        Bssid = BitConverter.ToString(mac).Replace('-', ':'),
                        Rssi = rssi,
                        // This percentage is OUR heuristic, not Windows link quality.
                        SignalQuality = Math.Clamp(2 * (rssi + 100), 0, 100)
                    });
                }
                return result;
            }
            finally
            {
                if (nativeList != IntPtr.Zero)
                    WlanFreeMemory(nativeList);
            }
        }

        private static void Check(uint result, string operation)
        {
            if (result == 0)
                return;

            if (result == 5) // ERROR_ACCESS_DENIED
            {
                throw new UnauthorizedAccessException(
                    operation + " was denied by Windows. Enable Location " +
                    "Services and desktop-app location access under " +
                    "Windows Settings > Privacy & security > Location.");
            }

            throw new Win32Exception((int)result,
                operation + " failed (Windows error " + result + "): " +
                new Win32Exception((int)result).Message);
        }
    }
}

~~~~

## WifiHeatMapServer/AuthService.cs

~~~~csharp
using Google.Apis.Auth;
using WifiHeatMap.Networking;
using System.Text;
using System.Net.Mail;

namespace WifiHeatMapServer;

internal sealed class AuthService
{
    private readonly UserRepository _users;
    private readonly SessionRepository _sessions;
    private readonly LoginAttemptLimiter _attempts;
    private readonly string _googleClientId;

    public AuthService(UserRepository users, SessionRepository sessions, LoginAttemptLimiter attempts, string googleClientId)
    {
        _users = users;
        _sessions = sessions;
        _attempts = attempts;
        _googleClientId = googleClientId;
    }

    private static ProtocolResponse Error(string code) => new(false, code);
    private static ProtocolResponse Ok(string? token = null) => new(true, "OK", token);

    public async Task<ProtocolResponse> SignUpAsync(string name, string email, string password)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200 || !IsEmail(email) || !IsPassword(password))
            return Error("InvalidRegistration");

        try
        {
            if (await _users.GetPasswordHashAsync(email) is not null)
                return Error("EmailAlreadyExists");

            string hash = BCrypt.Net.BCrypt.HashPassword(password);
            return await _users.TryCreateAsync(name, email, hash)
                ? Ok() : Error("EmailAlreadyExists");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[SignUp Error] {ex.GetType().Name}");
            return Error("DatabaseError");
        }
    }

    public async Task<ProtocolResponse> LoginAsync(string email, string password, string address)
    {
        if (!IsEmail(email) || Encoding.UTF8.GetByteCount(password) > 72)
            return Error("InvalidCredentials");
        if (!_attempts.TryBegin(email, address))
            return Error("Locked");

        try
        {
            string? hash = await _users.GetPasswordHashAsync(email);
            if (hash == UserRepository.GoogleAccountMarker) return Error("UseGoogleAuth");

            if (hash is null || !BCrypt.Net.BCrypt.Verify(password, hash))
            {
                await Task.Delay(1000);
                return Error("InvalidCredentials");
            }

            string token = await _sessions.IssueAsync(email);
            _attempts.ResetAccount(email, address);
            return Ok(token);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Login Error] {ex.GetType().Name}");
            return Error("DatabaseError");
        }
    }

    public async Task<ProtocolResponse> GoogleAuthAsync(string idToken)
    {
        try
        {
            var settings = new GoogleJsonWebSignature.ValidationSettings { Audience = new[] { _googleClientId } };
            var payload = await GoogleJsonWebSignature.ValidateAsync(idToken, settings);
            if (string.IsNullOrWhiteSpace(payload.Email) || payload.EmailVerified != true)
                return Error("InvalidGoogleToken");

            // Keep a validated token digest past its expiration window (including clock skew).
            if (!await _sessions.TryConsumeGoogleTokenAsync(idToken,
                (payload.ExpirationTimeSeconds is long expiry ? expiry : DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds()) + 300))
                return Error("GoogleTokenReused");

            // Avoid silently linking a Google identity to an existing password account.
            await _users.TryCreateAsync(payload.Name ?? "Google User", payload.Email, UserRepository.GoogleAccountMarker);
            if (await _users.GetPasswordHashAsync(payload.Email) != UserRepository.GoogleAccountMarker)
                return Error("UsePasswordLogin");

            return Ok(await _sessions.IssueAsync(payload.Email));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Google Auth Error] {ex.GetType().Name}");
            return Error("InvalidGoogleToken");
        }
    }
    private static bool IsEmail(string email) =>
        email.Length <= 254 && MailAddress.TryCreate(email, out var parsed) &&
        string.Equals(parsed.Address, email, StringComparison.Ordinal) &&
        parsed.Host.Contains('.');
    private static bool IsPassword(string password) =>
        password.Length >= 8 && Encoding.UTF8.GetByteCount(password) <= 72;

    public async Task<ProtocolResponse> AccountAsync(string command, string[] args, string address)
    {
        long? id = await _sessions.GetUserIdAsync(args[0]);
        if (id is null) return Error("InvalidSession");
        var account = await _users.GetAccountAsync(id.Value);
        if (account is null) return Error("InvalidSession");
        var (name, email, hash) = account.Value;
        bool google = hash == UserRepository.GoogleAccountMarker;
        if (command == "GET_ACCOUNT")
            return new(true, "OK", AccountName: name, AccountEmail: email, GoogleAccount: google);
        if (command == "UPDATE_PROFILE")
            return args[1].Trim().Length is > 0 and <= 200 &&
                await _users.UpdateNameAsync(id.Value, args[1].Trim()) ? Ok() : Error("InvalidProfile");

        if (command == "CHANGE_PASSWORD" && google) return Error("UseGoogleAuth");
        if (google)
        {
            // A destructive action for a federated account requires a fresh Google assertion.
            try
            {
                var payload = await GoogleJsonWebSignature.ValidateAsync(args[1],
                    new GoogleJsonWebSignature.ValidationSettings { Audience = new[] { _googleClientId } });
                if (payload.EmailVerified != true || !string.Equals(payload.Email, email, StringComparison.OrdinalIgnoreCase) ||
                    !await _sessions.TryConsumeGoogleTokenAsync(args[1],
                        (payload.ExpirationTimeSeconds is long expiry ? expiry : DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds()) + 300))
                    return Error("InvalidGoogleToken");
            }
            catch { return Error("InvalidGoogleToken"); }
        }
        else
        {
            if (!_attempts.TryBegin(email, address)) return Error("Locked");
            if (Encoding.UTF8.GetByteCount(args[1]) > 72 || !BCrypt.Net.BCrypt.Verify(args[1], hash))
            {
                await Task.Delay(1000);
                return Error("InvalidCredentials");
            }
            _attempts.ResetAccount(email, address);
        }
        // Check the session again after reauthentication.
        if (await _sessions.GetUserIdAsync(args[0]) != id) return Error("InvalidSession");
        if (command == "CHANGE_PASSWORD")
        {
            if (!IsPassword(args[2])) return Error("InvalidRegistration");
            return await _users.UpdatePasswordAsync(id.Value, hash, BCrypt.Net.BCrypt.HashPassword(args[2]))
                ? Ok() : Error("AccountChanged");
        }
        return await _users.DeleteUserAsync(id.Value, hash) ? Ok() : Error("AccountChanged");
    }
}

~~~~

## WifiHeatMapServer/ClientHandler.cs

~~~~csharp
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

~~~~

## WifiHeatMapServer/LoginAttemptLimiter.cs

~~~~csharp
namespace WifiHeatMapServer;

/// <summary>Thread-safe, bounded in-memory login attempt limiter.</summary>
internal sealed class LoginAttemptLimiter
{
    private sealed record Window(int Count, DateTimeOffset Ends);
    private readonly object _gate = new();
    private readonly Dictionary<string, Window> _accounts = new();
    private readonly Dictionary<string, Window> _addresses = new();
    private static readonly TimeSpan Duration = TimeSpan.FromMinutes(5);

    public bool TryBegin(string email, string address)
    {
        string key = email.ToUpperInvariant();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            RemoveExpired(_accounts, now);
            RemoveExpired(_addresses, now);
            if ((_accounts.Count >= 4096 && !_accounts.ContainsKey(key)) ||
                (_addresses.Count >= 4096 && !_addresses.ContainsKey(address)))
                return false;

            _accounts.TryGetValue(key, out var account);
            _addresses.TryGetValue(address, out var ip);
            if ((account?.Count ?? 0) >= 5 || (ip?.Count ?? 0) >= 30)
                return false;

            // Reserve an attempt before password verification to prevent parallel guessing.
            _accounts[key] = new Window((account?.Count ?? 0) + 1, account?.Ends ?? now + Duration);
            _addresses[address] = new Window((ip?.Count ?? 0) + 1, ip?.Ends ?? now + Duration);
            return true;
        }
    }

    public void ResetAccount(string email, string address)
    {
        lock (_gate) _accounts.Remove(email.ToUpperInvariant());
    }

    private static void RemoveExpired(Dictionary<string, Window> windows, DateTimeOffset now)
    {
        foreach (string key in windows.Where(item => item.Value.Ends <= now).Select(item => item.Key).ToArray())
            windows.Remove(key);
    }
}

~~~~

## WifiHeatMapServer/Program.cs

~~~~csharp
using System.Net;
using WifiHeatMap.Networking;

namespace WifiHeatMapServer;

internal static class Program
{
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
            string dbPath = NetworkSettings.DatabasePath;
            var users = new UserRepository(dbPath);
            await users.InitializeAsync();
            var sessions = new SessionRepository(dbPath);
            await sessions.InitializeAsync();
            var auth = new AuthService(users, sessions, new LoginAttemptLimiter(), GoogleClientId);
            var protocol = new RequestRouter(auth, sessions);
            var projects = new ProjectRepository(dbPath);
            await projects.InitializeAsync();
            var handler = new ClientHandler(protocol, certificate, new ProjectProtocol(projects, sessions));
            var server = new TcpServer(NetworkSettings.BindAddress, NetworkSettings.Port, handler);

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

~~~~

## WifiHeatMapServer/ProjectProtocol.cs

~~~~csharp
using System.Text;
using System.Text.Json;
using WifiHeatMap.Networking;

namespace WifiHeatMapServer;

internal sealed class ProjectProtocol
{
    private readonly ProjectRepository _projects;
    private readonly SessionRepository _sessions;
    private readonly SemaphoreSlim _transfers = new(4, 4);

    public ProjectProtocol(ProjectRepository projects, SessionRepository sessions)
    {
        _projects = projects;
        _sessions = sessions;
    }

    public static bool IsProjectCommand(string? command) =>
        command is "LIST_PROJECTS" or "SAVE_PROJECT" or "UPDATE_PROJECT" or "LOAD_PROJECT" or "RENAME_PROJECT" or "DELETE_PROJECT";

    public async Task<bool> HandleAsync(Stream stream, ProtocolRequest request, CancellationToken ct)
    {
        async Task<bool> Reply(ProtocolResponse response)
        {
            await FrameCodec.WriteAsync(stream, response, ct);
            return response.Success;
        }

        string[]? args = request.Arguments;
        if (args is null || args.Length == 0 || args.Any(string.IsNullOrWhiteSpace))
            return await Reply(new(false, "MissingParameters"));

        long? owner = await _sessions.GetUserIdAsync(args[0]);
        if (owner is null) return await Reply(new(false, "InvalidSession"));
        long id = 0;
        string name = "";
        bool validId(int index) => long.TryParse(args[index], out id) && id > 0;
        bool validName(int index)
        {
            name = args[index].Trim();
            return name.Length is > 0 and <= 80 && !name.Any(char.IsControl);
        }

        try
        {
            switch (request.Command)
            {
                case "LIST_PROJECTS":
                    if (args.Length != 1) break;
                    return await Reply(new(true, "OK", Projects: await _projects.ListAsync(owner.Value)));
                case "RENAME_PROJECT":
                    if (args.Length != 3 || !validId(1) || !validName(2)) break;
                    return await Reply(await _projects.RenameAsync(owner.Value,id,name)
                        ? new(true,"OK") : new(false,"NotFound"));
                case "DELETE_PROJECT":
                    if (args.Length != 2 || !validId(1)) break;
                    return await Reply(await _projects.DeleteAsync(owner.Value,id)
                        ? new(true,"OK") : new(false,"NotFound"));
                case "LOAD_PROJECT":
                    if (args.Length != 2 || !validId(1)) break;
                    if (!await _transfers.WaitAsync(0,ct)) return await Reply(new(false,"Busy"));
                    try
                    {
                        string? json = await _projects.LoadAsync(owner.Value,id);
                        if (json is null) return await Reply(new(false,"NotFound"));
                        if (Encoding.UTF8.GetByteCount(json) > FrameCodec.MaxProjectBytes)
                            return await Reply(new(false,"ProjectTooLarge"));
                        // A successful control response is followed by exactly one project frame.
                        await Reply(new(true,"OK"));
                        await FrameCodec.WriteProjectAsync(stream,json,ct);
                        return true;
                    }
                    finally { _transfers.Release(); }
                case "SAVE_PROJECT":
                case "UPDATE_PROJECT":
                    bool updating = request.Command == "UPDATE_PROJECT";
                    if (updating ? args.Length != 3 || !validId(1) || !validName(2)
                        : args.Length != 2 || !validName(1)) break;
                    if (!await _transfers.WaitAsync(0,ct)) return await Reply(new(false,"Busy"));
                    try
                    {
                        await Reply(new(true,"Ready"));
                        string json = await FrameCodec.ReadProjectAsync(stream,ct);
                        // Recheck session after transfer; authorization is never supplied by client.
                        if (await _sessions.GetUserIdAsync(args[0]) != owner)
                            return await Reply(new(false,"InvalidSession"));
                        long? saved = await _projects.SaveAsync(owner.Value,updating ? id : null,name,json);
                        return await Reply(saved is null ? new(false,"NotFound") : new(true,"OK",ProjectId:saved));
                    }
                    finally { _transfers.Release(); }
            }
            return await Reply(new(false,"InvalidParameters"));
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or FormatException or InvalidOperationException or ArgumentException)
        {
            return await Reply(new(false,"InvalidProject"));
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            return await Reply(new(false,"DatabaseError"));
        }
    }
}

~~~~

## WifiHeatMapServer/ProjectRepository.cs

~~~~csharp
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

~~~~

## WifiHeatMapServer/RequestRouter.cs

~~~~csharp
using WifiHeatMap.Networking;

namespace WifiHeatMapServer;

internal sealed class RequestRouter
{
    private readonly AuthService _auth;
    private readonly SessionRepository _sessions;
    public RequestRouter(AuthService auth, SessionRepository sessions)
    {
        _auth = auth;
        _sessions = sessions;
    }

    public async Task<ProtocolResponse> ProcessAsync(ProtocolRequest request, string address)
    {
        string[]? args = request.Arguments;
        if (args is null || args.Any(string.IsNullOrWhiteSpace))
            return new(false, "MissingParameters");

        switch (request.Command)
        {
            case "GET_ACCOUNT":
            case "UPDATE_PROFILE":
            case "CHANGE_PASSWORD":
            case "DELETE_ACCOUNT":
                int expected = request.Command == "GET_ACCOUNT" ? 1 : request.Command == "CHANGE_PASSWORD" ? 3 : 2;
                if (args.Length != expected) return new(false, "MissingParameters");
                return await _auth.AccountAsync(request.Command, args, address);
            case "LOGIN":
                if (args.Length != 2) return new(false, "MissingParameters");
                return await _auth.LoginAsync(args[0], args[1], address);
            case "SIGNUP":
                if (args.Length != 3) return new(false, "MissingParameters");
                return await _auth.SignUpAsync(args[0], args[1], args[2]);
            case "GOOGLE_AUTH":
                if (args.Length != 1) return new(false, "MissingToken");
                return await _auth.GoogleAuthAsync(args[0]);
            case "VERIFY_SESSION":
                if (args.Length != 1) return new(false, "MissingToken");
                return await _sessions.GetUserIdAsync(args[0]) is not null
                    ? new(true, "OK") : new(false, "InvalidSession");
            case "LOGOUT":
                if (args.Length != 1) return new(false, "MissingToken");
                await _sessions.RevokeAsync(args[0]);
                return new(true, "OK");
            default:
                return new(false, "UnknownCommand");
        }
    }
}

~~~~

## WifiHeatMapServer/SessionRepository.cs

~~~~csharp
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

~~~~

## WifiHeatMapServer/TcpServer.cs

~~~~csharp
using System.Net;
using System.Net.Sockets;

namespace WifiHeatMapServer;

/// <summary>Accepts concurrent TCP client connections and manages the listener lifetime.</summary>
internal sealed class TcpServer
{
    private readonly TcpListener _listener;
    private readonly ClientHandler _clientHandler;
    private readonly SemaphoreSlim _slots = new(32, 32);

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
                    await _slots.WaitAsync(cancellationToken);
                    TcpClient client;
                    try
                    {
                        client = await _listener.AcceptTcpClientAsync(cancellationToken);
                    }
                    catch
                    {
                        _slots.Release();
                        throw;
                    }

                    _ = Task.Run(async () =>
                    {
                        try { await _clientHandler.HandleAsync(client, cancellationToken); }
                        finally { _slots.Release(); }
                    });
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

~~~~

## WifiHeatMapServer/UserRepository.cs

~~~~csharp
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

~~~~

## WifiHeatMapServer/WifiHeatMapServer.csproj

~~~~xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="BCrypt.Net-Next" Version="4.2.0" />
    <PackageReference Include="Google.Apis.Auth" Version="1.77.0" />
    <PackageReference Include="Microsoft.Data.Sqlite" Version="8.0.0" />
  </ItemGroup>
  <ItemGroup>
    <Compile Include="..\Shared\NetworkProtocol.cs" Link="Networking\NetworkProtocol.cs" />
    <Compile Include="..\Shared\TlsConfiguration.cs" Link="Networking\TlsConfiguration.cs" />
    <Compile Include="..\Shared\NetworkSettings.cs" Link="Networking\NetworkSettings.cs" />
  </ItemGroup>
</Project>

~~~~

## tools/ModelCheck/ModelCheck.csproj

~~~~xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.ML.OnnxRuntime" Version="1.20.1" />
  </ItemGroup>
</Project>
~~~~

## tools/ModelCheck/Program.cs

~~~~csharp
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

// Exercise the exact model interface used by IndoorAreaMask. This is a
// compatibility check, not a room-classification accuracy experiment.
if (args.Length != 1 || !File.Exists(args[0]))
{
    Console.Error.WriteLine("Usage: ModelCheck <existing floorplan_ai.onnx>");
    return 2;
}

try
{
    const int size = 512;
    using var session = new InferenceSession(Path.GetFullPath(args[0]));
    if (session.InputMetadata.Count != 1 ||
        !session.InputMetadata.TryGetValue("image", out var inputMeta) ||
        inputMeta.ElementType != typeof(float) ||
        !Compatible(inputMeta.Dimensions, new[] { 1, 3, size, size }))
        throw new InvalidDataException("Expected one float RGB input named image [1,3,512,512].");
    if (!session.OutputMetadata.TryGetValue("segmentation", out var outputMeta) ||
        outputMeta.ElementType != typeof(float) ||
        !Compatible(outputMeta.Dimensions, new[] { 1, 44, size, size }))
        throw new InvalidDataException("Expected float segmentation output [1,44,512,512].");

    var image = new DenseTensor<float>(new[] { 1, 3, size, size });
    image.Buffer.Span.Fill(1f); // white pixels, normalized as in the client
    // Add a synthetic dark outline to exercise varied inputs.
    for (int c = 0; c < 3; c++)
        for (int p = 64; p < 448; p++)
        {
            image[0,c,64,p] = image[0,c,447,p] = -1f;
            image[0,c,p,64] = image[0,c,p,447] = -1f;
        }

    using var outputs = session.Run(new[] { NamedOnnxValue.CreateFromTensor("image", image) });
    var result = outputs.First(v => v.Name == "segmentation").AsTensor<float>();
    if (!result.Dimensions.SequenceEqual(new[] { 1, 44, size, size }))
        throw new InvalidDataException("Inference returned an unexpected output shape.");
    foreach (float value in result)
        if (!float.IsFinite(value))
            throw new InvalidDataException("Inference returned non-finite logits.");

    Console.WriteLine("PASS: model opened; float image [1,3,512,512] -> finite segmentation [1,44,512,512].");
    Console.WriteLine("This does not establish model provenance, semantic class order or prediction accuracy.");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"MODEL CHECK FAILED: {ex.Message}");
    return 1;
}

static bool Compatible(int[] dimensions, int[] expected) =>
    dimensions.Length == expected.Length &&
    dimensions.Zip(expected).All(pair => pair.First < 0 || pair.First == pair.Second);
~~~~

## WifiHeatMap1/RoomMaskRefinement.cs

~~~~csharp
using System;
using System.Collections.Generic;

namespace WifiHeatMap1
{
    // Pure segmentation post-processing, independently testable without WPF or ONNX.
    internal static class RoomMaskRefinement
    {
        internal readonly record struct RoomEvidence(double Indoor, double Exterior, double Wall, double Peak);
        internal readonly record struct LabelSeed(int X, int Y, bool Include, bool Amenity = false);

        internal static RoomEvidence GroupProbabilities(ReadOnlySpan<float> logits)
        {
            if (logits.Length != 12) throw new ArgumentException("Expected twelve room logits.");
            double max = double.NegativeInfinity;
            foreach (float value in logits)
            {
                if (!float.IsFinite(value)) throw new InvalidOperationException("Non-finite room logit.");
                max = Math.Max(max, value);
            }
            double inside = 0, outside = 0, wall = 0;
            for (int k = 0; k < logits.Length; k++)
            {
                double p = Math.Exp(logits[k] - max);
                if (k == 0 || k == 1) outside += p;
                else if (k == 2 || k == 8) wall += p;
                else inside += p;
            }
            double total = inside + outside + wall;
            return new RoomEvidence(inside / total, outside / total, wall / total, 1.0 / total);
        }

        internal static bool IsIndoor(RoomEvidence evidence) =>
            evidence.Indoor >= 0.55 && evidence.Peak >= 0.15 && evidence.Wall < 0.40;

        internal static bool IsBarrier(RoomEvidence evidence) =>
            evidence.Wall >= 0.40;

        // Recover complete bounded rooms using OCR labels, and prevent a terrace
        // label from wiping out rooms connected through imperfect wall predictions.
        // Unenclosed or ambiguous areas keep binary neural evidence.
        internal static void ReconcileLabels(bool[] mask, bool[] walls, int size,
            int ox, int oy, int iw, int ih, IReadOnlyList<LabelSeed> labels, bool[]? excluded = null)
        {
            bool[] blocked = (bool[])walls.Clone();
            bool InBounds(int x, int y) => x >= ox && x < ox + iw && y >= oy && y < oy + ih;
            for (int y = oy; y < oy + ih; y++)
                for (int x = ox; x < ox + iw; x++)
                    if (walls[y*size+x])
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                                if (InBounds(x+dx,y+dy)) blocked[(y+dy)*size+x+dx] = true;

            int[] componentId = new int[mask.Length];
            Array.Fill(componentId,-1);
            var components = new List<List<int>>();
            var touchesEdge = new List<bool>();
            var queue = new Queue<int>();
            for (int y = oy; y < oy + ih; y++)
                for (int x = ox; x < ox + iw; x++)
                {
                    int start = y*size+x;
                    if (blocked[start] || componentId[start] >= 0) continue;
                    int id = components.Count;
                    var component = new List<int>();
                    bool edge = false;
                    void Add(int xx,int yy)
                    {
                        if (!InBounds(xx,yy)) return;
                        int i = yy*size+xx;
                        if (blocked[i] || componentId[i] >= 0) return;
                        componentId[i] = id;
                        queue.Enqueue(i);
                    }
                    Add(x,y);
                    while (queue.Count > 0)
                    {
                        int cell = queue.Dequeue(), xx = cell % size, yy = cell / size;
                        component.Add(cell);
                        edge |= xx == ox || xx == ox+iw-1 || yy == oy || yy == oy+ih-1;
                        Add(xx-1, yy); Add(xx+1, yy); Add(xx, yy-1); Add(xx, yy+1);
                    }
                    components.Add(component);
                    touchesEdge.Add(edge);
                }

            var insideLabels = new int[components.Count];
            var outsideLabels = new int[components.Count];
            foreach (var label in labels)
            {
                if (!InBounds(label.X,label.Y)) continue;
                int id = componentId[label.Y*size+label.X];
                if (id < 0)
                {
                    // Text can land on a predicted icon/wall; use the nearest
                    // open pixel, but never search across a whole room.
                    int bestDistance = int.MaxValue;
                    for (int dy=-4;dy<=4;dy++)
                        for (int dx=-4;dx<=4;dx++)
                        {
                            int x=label.X+dx,y=label.Y+dy,dist=dx*dx+dy*dy;
                            if (!InBounds(x,y) || dist>=bestDistance || componentId[y*size+x]<0) continue;
                            id=componentId[y*size+x]; bestDistance=dist;
                        }
                }
                if (id < 0) continue;
                if (label.Include) insideLabels[id]++; else outsideLabels[id]++;
            }

            for (int id = 0; id < components.Count; id++)
            {
                var component = components[id];
                // Conflicting labels signal that walls leaked. Do not flood-fill
                // either direction; let the neural mask and manual review decide.
                if (insideLabels[id] > 0 && outsideLabels[id] > 0) continue;
                if (insideLabels[id] > 0 && !touchesEdge[id] &&
                    component.Count <= iw * ih * 0.45)
                    foreach (int cell in component) mask[cell] = true;
                else if (outsideLabels[id] > 0 && !touchesEdge[id] &&
                    component.Count <= iw * ih * 0.45)
                    foreach (int cell in component)
                    {
                        mask[cell] = false;
                        if (excluded != null) excluded[cell] = true;
                    }
                // Edge-connected outdoor areas are often huge due to open
                // boundaries; never erase all connected rooms solely from OCR.
            }
            for (int i=0;i<mask.Length;i++) if (walls[i]) mask[i]=false;
        }

        // The network predicts room types, not the property boundary. Fill
        // supported gaps between indoor regions, then include labeled outdoor
        // amenities inside a local envelope of reliable building evidence.
        // Never expand every outdoor pixel or flood an image-edge component.
        internal static void CompleteCoverage(bool[] mask, bool[] walls, int size,
            int ox, int oy, int iw, int ih, IReadOnlyList<LabelSeed> labels, bool[]? excluded = null)
        {
            bool Eligible(int i) => !walls[i] && (excluded == null || !excluded[i]);
            int minRun = Math.Max(3, iw / 120);
            int[] left = new int[ih], right = new int[ih];
            Array.Fill(left, -1);
            Array.Fill(right, -1);
            // Only sustained runs may define an outer boundary. A few isolated
            // model pixels in a garden or pool do not set the property extent.
            for (int row = 0; row < ih; row++)
            {
                int y = oy + row;
                int start = 0;
                while (start < iw)
                {
                    while (start < iw && (!mask[y * size + ox + start] ||
                        !Eligible(y * size + ox + start))) start++;
                    int end = start;
                    while (end < iw && mask[y * size + ox + end] &&
                        Eligible(y * size + ox + end)) end++;
                    if (end - start >= minRun)
                    {
                        if (left[row] < 0) left[row] = ox + start;
                        right[row] = ox + end - 1;
                    }
                    if (end == iw) break;
                    start = end + 1;
                }
            }

            // Repair gaps in the same row between supported room segments,
            // including dining rooms misclassified as exterior. Do not connect
            // widely separated buildings unless an amenity label supports it.
            int horizontalGap = Math.Max(3, (int)(iw * 0.28));
            for (int row = 0; row < ih; row++)
            {
                if (left[row] < 0) continue;
                int y=oy+row, previous=-1;
                for (int x=left[row]; x<=right[row]; x++)
                {
                    int i=y*size+x;
                    if (!mask[i] || !Eligible(i)) continue;
                    if (previous>=0 && x-previous-1<=horizontalGap)
                        for (int xx=previous+1;xx<x;xx++)
                            if (Eligible(y*size+xx)) mask[y*size+xx]=true;
                    previous=x;
                }
            }

            // Close smaller vertical holes as well; this is not unrestricted
            // morphological dilation beyond the coverage outline.
            int verticalGap=Math.Max(3,(int)(ih*0.12));
            for (int x=ox;x<ox+iw;x++)
            {
                int previous=-1;
                for(int y=oy;y<oy+ih;y++)
                {
                    int i=y*size+x;
                    if (!mask[i] || !Eligible(i)) continue;
                    if(previous>=0 && y-previous-1<=verticalGap)
                        for(int yy=previous+1;yy<y;yy++)
                            if(Eligible(yy*size+x)) mask[yy*size+x]=true;
                    previous=y;
                }
            }

            int radiusY=Math.Max(4,(int)Math.Ceiling(ih*0.26));
            int marginX=Math.Max(2,(int)Math.Ceiling(iw*0.06));
            int reachX=Math.Max(3,(int)Math.Ceiling(iw*0.18));

            foreach(var label in labels)
            {
                if(!label.Include || !label.Amenity) continue;
                int center=label.Y-oy;
                if(center<0 || center>=ih || label.X<ox || label.X>=ox+iw) continue;
                int first=Math.Max(0,center-radiusY), last=Math.Min(ih-1,center+radiusY);
                int localLeft=int.MaxValue,localRight=int.MinValue;
                for(int row=first;row<=last;row++)
                    if(left[row]>=0)
                    {
                        localLeft=Math.Min(localLeft,left[row]);
                        localRight=Math.Max(localRight,right[row]);
                    }
                if(localLeft==int.MaxValue ||
                    label.X<localLeft-marginX || label.X>localRight+marginX) continue;
                int amenityLeft=Math.Max(ox,Math.Max(localLeft,label.X-reachX));
                int amenityRight=Math.Min(ox+iw-1,Math.Min(localRight,label.X+reachX));
                // An immediately adjacent balcony/porch may extend slightly
                // beyond the room outline, but not into unbounded surroundings.
                amenityLeft=Math.Min(amenityLeft,label.X);
                amenityRight=Math.Max(amenityRight,label.X);

                for(int row=first;row<=last;row++)
                {
                    if(left[row]<0) continue; // no evidence of property at this height
                    int from=Math.Min(left[row],amenityLeft);
                    int to=Math.Max(right[row],amenityRight);
                    // The label must be reasonably close to the row footprint.
                    if(label.X<left[row]-iw*0.40 || label.X>right[row]+iw*0.55) continue;
                    int y=oy+row;
                    // Extend toward the amenity only, not the opposite side.
                    if(label.X>=left[row] && label.X<=right[row])
                    {
                        from=left[row];
                        to=right[row];
                    }
                    else if(label.X>right[row]) from=left[row];
                    else to=right[row];
                    for(int x=from;x<=to;x++)
                    {
                        int i=y*size+x;
                        if(Eligible(i)) mask[i]=true;
                    }
                }
            }
            for(int i=0;i<mask.Length;i++) if(!Eligible(i)) mask[i]=false;
        }
    }
}
~~~~
