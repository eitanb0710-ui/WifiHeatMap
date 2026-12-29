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
