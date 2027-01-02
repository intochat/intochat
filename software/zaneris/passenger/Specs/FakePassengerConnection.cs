using System.Text.Json;
using IntoChat.Sdk.Tools;

namespace Zaneris.Software.Passenger.Specs;

/// <summary>
/// Stands in for the OS's MCP connection and the Passenger process behind it. It starts only from a real installed
/// program over a real folder, and answers from the files in the folder it was started on.
/// </summary>
internal sealed class FakePassengerConnection : IMcpToolConnection
{
    private static readonly ToolDescriptor[] PassengerTools =
    [
        new("find_symbol", "Find symbol", "Finds a class", """{"type":"object","required":["query"]}""", ReadOnly: true),
        new("rename", "Rename", "Renames a symbol", """{"type":"object","required":["to"]}""", ReadOnly: false),
    ];

    private string? _folder;
    private string _url = string.Empty;

    public int Starts { get; private set; }

    public void Stop() => _folder = null;

    public async Task<McpServerState> ConnectServer(McpConnectionConfig config, CancellationToken ct = default)
    {
        if (!File.Exists(config.Command)) { throw new FileNotFoundException("Passenger is not installed.", config.Command); }
        if (config.Arguments is not ["--mcp", var folder] || !Directory.Exists(folder)) { throw new ArgumentException("Passenger was not given a folder.", nameof(config)); }

        await Task.Yield();
        Starts++;
        (_folder, _url) = (folder, config.Url);
        return await ReadState(ct);
    }

    public Task<McpServerState> ReadState(CancellationToken ct = default)
        => Task.FromResult(new McpServerState("Passenger IDE", _url, _folder is not null, _folder is null ? [] : PassengerTools, Error: null, RefreshedAt: null));

    public Task<ToolSet> Tools(CancellationToken ct = default)
        => Task.FromResult(_folder is null ? new ToolSet("", []) : new ToolSet("Passenger IDE", PassengerTools));

    public Task<ToolResult> Run(string tool, string arguments, CancellationToken ct = default)
    {
        if (_folder is null) { throw new InvalidOperationException("The MCP server is not connected; connect first."); }
        if (tool != "find_symbol") { throw new NotSupportedException(tool); }

        using var json = JsonDocument.Parse(arguments);
        var name = json.RootElement.GetProperty("query").GetString();
        var file = Directory.EnumerateFiles(_folder, "*.cs", SearchOption.AllDirectories)
            .FirstOrDefault(path => File.ReadAllText(path).Contains($"class {name};", StringComparison.Ordinal));
        return Task.FromResult(file is null
            ? new ToolResult(IsError: true, $"No class named '{name}'", [])
            : new ToolResult(IsError: false, Path.GetRelativePath(_folder, file).Replace('\\', '/'), []));
    }

    public Task<McpServerState> Configure(McpConnectionConfig config, CancellationToken ct = default) => throw new NotSupportedException();

    public Task DisconnectServer(CancellationToken ct = default) => throw new NotSupportedException();

    public Task<IReadOnlyList<ToolDescriptor>> Search(string query, CancellationToken ct = default) => throw new NotSupportedException();

    public Task<bool> Validate(string tool, JsonElement args, CancellationToken ct = default) => throw new NotSupportedException();

    public Task<JsonElement> Run(string tool, JsonElement args, CancellationToken ct) => throw new NotSupportedException();

    public Task<IReadOnlyList<string>> List() => throw new NotSupportedException();
}
