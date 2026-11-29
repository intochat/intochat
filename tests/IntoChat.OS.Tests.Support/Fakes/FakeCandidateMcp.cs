using System.Text.Json;
using DigitalBrain.Signals.Watch;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Tests.Support.Fakes;

// A running candidate's MCP server as the verification check runner reaches it: every brain neuron asked for is this
// connection. It answers neurons_context for brainId and every other tool with an empty object; Answer overrides a tool.
public sealed class FakeCandidateMcp(string brainId = "owner") : IIntoChatOSBrains, IMcpToolConnection
{
    public List<string> Calls { get; } = [];
    public List<string> Connected { get; } = [];
    public Exception? ConnectError { get; set; }
    public Func<string, string, ToolResult?>? Answer { get; set; }

    public object Get(Type contract, string key) => this;

    public ISignalWatch Open(string brainId) => throw new NotSupportedException();

    public IAsyncEnumerable<T> On<T>(object neuron, Func<Task> onSubscribed, CancellationToken cancellationToken = default) where T : DigitalBrain.Signal
        => throw new NotSupportedException();

    public Task<McpServerState> ConnectServer(McpConnectionConfig config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        Connected.Add(config.Url);
        return ConnectError is { } error ? Task.FromException<McpServerState>(error) : Task.FromResult(State(config, connected: true));
    }

    public Task<McpServerState> Configure(McpConnectionConfig config, CancellationToken ct = default) => Task.FromResult(State(config, connected: false));

    public Task DisconnectServer(CancellationToken ct = default) => Task.CompletedTask;

    public Task<McpServerState> ReadState(CancellationToken ct = default) => Task.FromResult(new McpServerState("candidate", "", true, [], null, null));

    public Task<IReadOnlyList<ToolDescriptor>> Search(string query, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ToolDescriptor>>([]);

    public Task<bool> Validate(string tool, JsonElement args, CancellationToken ct = default) => Task.FromResult(true);

    public Task<ToolSet> Tools(CancellationToken ct = default) => Task.FromResult(new ToolSet("candidate", []));

    public Task<ToolResult> Run(string tool, string arguments, CancellationToken ct = default)
    {
        Calls.Add(tool);
        var answer = Answer?.Invoke(tool, arguments)
            ?? (tool == "neurons_context"
                ? new ToolResult(false, JsonSerializer.Serialize(new { brainId }), [])
                : new ToolResult(false, "{}", []));
        return Task.FromResult(answer);
    }

    public Task<JsonElement> Run(string tool, JsonElement args, CancellationToken ct) => throw new NotSupportedException();

    public Task<IReadOnlyList<string>> List() => Task.FromResult<IReadOnlyList<string>>([]);

    private static McpServerState State(McpConnectionConfig config, bool connected) => new(config.Title ?? "candidate", config.Url, connected, [], null, null);
}
