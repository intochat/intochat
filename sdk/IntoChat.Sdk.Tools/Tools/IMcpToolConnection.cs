using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Capabilities.Tools;
using IntoChat.Contracts;
using IntoChat.Modules.Tools;

namespace IntoChat.Modules.Mcp;

[JsonConverter(typeof(JsonStringEnumConverter<McpConfirmationMode>))]
public enum McpConfirmationMode
{
    None = 0,
    OncePerSession = 1,
    EveryCall = 2,
    Changes = 3,
}

public sealed record McpConnectionConfig(
    string Url,
    string? Title = null,
    string? HeaderName = null,
    string? HeaderPrefix = null,
    string[]? AllowedTools = null,
    McpConfirmationMode ConfirmationMode = McpConfirmationMode.None,
    string? Command = null,
    string[]? Arguments = null,
    string? WorkingDirectory = null,
    int? MaxRecordsWithoutConfirmation = null);

public sealed record McpServerState(
    string Title,
    string Url,
    bool Connected,
    ToolDescriptor[] Tools,
    string? Error,
    DateTimeOffset? RefreshedAt,
    string? HeaderName = null,
    string? HeaderPrefix = null,
    string[]? AllowedTools = null,
    McpConfirmationMode ConfirmationMode = McpConfirmationMode.None,
    int? MaxRecordsWithoutConfirmation = null);

[Signal("mcp.tool-ran")]
public sealed record McpToolRan(string Tool, bool IsError, int ElapsedMs) : Signal;

[Signal("mcp.server-changed")]
public sealed record McpServerChanged(McpServerState State) : Signal;

[NeuronAlias(TypeName, Formerly = ["IntoChat.OS.Modules.Mcp.IMcpServer", "IntoChat.Modules.Mcp.IMcpServer"]), DefaultNeuronType(TypeName)]
public interface IMcpToolConnection : ITool, IToolSource
{
    const string TypeName = "mcp";

    static string KeyOf(string name) => $"connection/{TypeName}/{name}";

    static NeuronId NeuronIdOf(BrainId brain, string name) => new(brain, TypeName, KeyOf(name));

    [Orleans.ResponseTimeout("00:02:00")]
    Task<McpServerState> ConnectServer(McpConnectionConfig config, CancellationToken ct = default);

    [Orleans.ResponseTimeout("00:02:00")]
    Task<McpServerState> Configure(McpConnectionConfig config, CancellationToken ct = default);

    Task DisconnectServer(CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<McpServerState> ReadState(CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    Task<IReadOnlyList<ToolDescriptor>> Search(string query, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    Task<bool> Validate(string tool, JsonElement args, CancellationToken ct = default);
}

public sealed record McpConnectionSeed(
    string Name,
    McpConnectionConfig Config,
    string? Token = null);

public interface IMcpConnectionSeedProvider
{
    ValueTask<McpConnectionSeed?> ResolveAsync(string ownerBrainId, CancellationToken ct);
}
