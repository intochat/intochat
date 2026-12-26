using IntoChat.Invocation;
using System.Text.Json;
using IntoChat.Capabilities.Http;
using IntoChat.Mcp;
using IntoChat.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace Zaneris.Passenger;

[GenerateSerializer, Alias("passenger.ide.state")]
internal sealed record PassengerIdeState(
    [property: Id(0)] string? WorkspacePath = null,
    [property: Id(1)] string? ExecutablePath = null)
{
    public PassengerIdeState() : this(null, null) { }
}

[GrainType(IPassengerIde.TypeName)]
internal sealed class PassengerIdeNeuron : Neuron<PassengerIdeState>, IPassengerIde
{
    private readonly PassengerBinary _binary;
    private readonly IConfiguration? _configuration;
    private string? _connectedWorkspace;
    private string? _connectedExePath;

    [ActivatorUtilitiesConstructor]
    public PassengerIdeNeuron(
        [PersistentState("passenger-ide", "brain-state")] IPersistentState<PassengerIdeState> state,
        PassengerBinary? binary = null,
        IEgress? egress = null,
        IConfiguration? configuration = null)
        : base(state)
    {
        _binary = binary ?? new PassengerBinary(egress);
        _configuration = configuration;
    }

    public async Task<PassengerSession> Open(string? workspacePath = null, CancellationToken ct = default)
    {
        var resolvedWorkspace = ResolveWorkspacePath(workspacePath);
        var exePath = await _binary.EnsureExecutableAsync(ct);
        var connectionId = IMcpToolConnection.NeuronIdOf(Id.Brain, IPassengerIde.McpConnectionName);
        var fullKey = connectionId.FullKey();
        var connection = Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).Get<IMcpToolConnection>(connectionId);
        var desiredUrl = BuildWorkspaceStdioUrl(resolvedWorkspace);
        var current = await connection.ReadState(ct);
        if (!current.Connected || !string.Equals(current.Url, desiredUrl, StringComparison.OrdinalIgnoreCase))
        {
            current = await connection.ConnectServer(
                new McpConnectionConfig(
                    Url: desiredUrl,
                    Title: "Passenger IDE",
                    ConfirmationMode: McpConfirmationMode.None,
                    Command: exePath,
                    Arguments: ["--mcp", resolvedWorkspace],
                    WorkingDirectory: resolvedWorkspace),
                ct);
        }

        if (!string.Equals(State.WorkspacePath, resolvedWorkspace, StringComparison.Ordinal)
            || !string.Equals(State.ExecutablePath, exePath, StringComparison.Ordinal))
        {
            await Store(new PassengerIdeState(resolvedWorkspace, exePath));
        }

        _connectedWorkspace = resolvedWorkspace;
        _connectedExePath = exePath;
        return new PassengerSession(PassengerBinary.Version, exePath, resolvedWorkspace, fullKey, current.Connected, current.Tools.Length);
    }

    public async Task<IReadOnlyList<ToolDescriptor>> ListTools(string? filter = null, CancellationToken ct = default)
    {
        await EnsureConnectedAsync(ct);
        var connection = Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).Get<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(Id.Brain, IPassengerIde.McpConnectionName));
        var set = await connection.Tools(ct);
        return FilterTools(set.Tools, filter);
    }

    public async Task<ToolResult> RunTool(string toolName, string argsJson = "{}", CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        var normalized = NormalizeJsonObject(argsJson);
        await EnsureConnectedAsync(ct);
        var connection = Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).Get<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(Id.Brain, IPassengerIde.McpConnectionName));
        return await connection.Run(toolName.Trim(), normalized, ct);
    }

    private Task EnsureConnectedAsync(CancellationToken ct)
    {
        var resolvedWorkspace = ResolveWorkspacePath(State.WorkspacePath);
        if (_connectedWorkspace is not null
            && _connectedExePath is not null
            && string.Equals(_connectedWorkspace, resolvedWorkspace, StringComparison.Ordinal))
        {
            return Task.CompletedTask;
        }

        return Open(resolvedWorkspace, ct);
    }

    private string ResolveWorkspacePath(string? requested)
    {
        if (!string.IsNullOrWhiteSpace(requested) && Directory.Exists(requested.Trim()))
        {
            return Path.GetFullPath(requested.Trim());
        }
        if (!string.IsNullOrWhiteSpace(State.WorkspacePath) && Directory.Exists(State.WorkspacePath))
        {
            return Path.GetFullPath(State.WorkspacePath);
        }
        var configured = _configuration?["IntoChatOS:Repositories:os"] ?? Environment.GetEnvironmentVariable("IntoChatOS__Repositories__os");
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured.Trim()))
        {
            return Path.GetFullPath(configured.Trim());
        }
        var cwd = Directory.GetCurrentDirectory();
        if (Directory.Exists(cwd)) { return Path.GetFullPath(cwd); }
        throw new DirectoryNotFoundException("No valid workspace directory was supplied for Passenger IDE.");
    }

    private static string BuildWorkspaceStdioUrl(string workspacePath)
    {
        var normalized = workspacePath.Replace('\\', '/').Trim('/');
        return $"stdio://passenger/{Uri.EscapeDataString(normalized)}";
    }

    private static IReadOnlyList<ToolDescriptor> FilterTools(ToolDescriptor[] tools, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) { return tools; }
        var term = filter.Trim();
        return
        [
            .. tools.Where(t =>
                t.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || t.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                || t.Description.Contains(term, StringComparison.OrdinalIgnoreCase)),
        ];
    }

    private static string NormalizeJsonObject(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return "{}"; }
        using var doc = JsonDocument.Parse(raw);
        return doc.RootElement.ValueKind == JsonValueKind.Object
            ? doc.RootElement.GetRawText()
            : throw new ArgumentException("Tool arguments must be a JSON object.", nameof(raw));
    }
}
