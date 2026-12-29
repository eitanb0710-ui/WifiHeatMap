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
