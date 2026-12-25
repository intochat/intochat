using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Http;
using IntoChat.Confirmation;
using IntoChat.Invocation;
using IntoChat.Modules.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;

namespace IntoChat.Modules.Mcp;

internal static class McpToolConnectionBridgeRegistration
{
    private static readonly ConditionalWeakTable<IServiceProvider, ConcurrentDictionary<NeuronId, McpToolConnection>> Cache = new();

#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.RegisterStateless<IMcpToolConnection>(
            IMcpToolConnection.TypeName,
            static (sp, id) => Cache.GetOrCreateValue(sp).GetOrAdd(
                id,
                key => new McpToolConnection(
                    key,
                    sp,
                    sp.GetService<IEgress>(),
                    sp.GetService<IHttpClientFactory>(),
                    sp.GetService<ILogger<McpToolConnection>>())));
    }
}

internal sealed partial class McpToolConnection : OsConnectionServiceBase<McpToolConnectionState>, IMcpToolConnection
{
    private readonly ILogger _log;
    private readonly McpClientSession _session;

    private IConfirmations? Confirmations
        => HasContract(IConfirmations.NeuronType)
            ? Get<IConfirmations>(new NeuronId(Id.Brain, IConfirmations.NeuronType, IConfirmations.NeuronKey))
            : null;

    [ActivatorUtilitiesConstructor]
    public McpToolConnection(
        NeuronId id,
        IServiceProvider services,
        IEgress? egress = null,
        IHttpClientFactory? clients = null,
        ILogger<McpToolConnection>? logger = null)
        : base(id, services, "mcp.tool")
    {
        _log = (ILogger?)logger ?? NullLogger<McpToolConnection>.Instance;
        _session = new McpClientSession(egress, _log, clients);
    }

    public Task<IReadOnlyList<string>> List()
    {
        var tools = Snapshot.Connected ? McpClientSession.FilterAllowedTools(Snapshot.Tools, Snapshot.AllowedTools) : [];
        return Task.FromResult<IReadOnlyList<string>>(tools.Select(static t => t.Name).ToList());
    }

    public Task<ToolSet> Tools(CancellationToken ct = default)
        => Task.FromResult(Snapshot.Connected
            ? new ToolSet(Snapshot.Title, McpClientSession.FilterAllowedTools(Snapshot.Tools, Snapshot.AllowedTools))
            : new ToolSet("", []));

    public Task<McpServerState> ReadState(CancellationToken ct = default)
        => Task.FromResult(McpToolStateMapper.ToServerState(Snapshot));

    public Task<IReadOnlyList<ToolDescriptor>> Search(string query, CancellationToken ct = default)
    {
        var visible = Snapshot.Connected ? McpClientSession.FilterAllowedTools(Snapshot.Tools, Snapshot.AllowedTools) : [];
        if (string.IsNullOrWhiteSpace(query)) { return Task.FromResult<IReadOnlyList<ToolDescriptor>>(visible); }
        var trimmed = query.Trim();
        return Task.FromResult<IReadOnlyList<ToolDescriptor>>(visible.Where(t =>
            t.Name.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
            || t.Title.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
            || t.Description.Contains(trimmed, StringComparison.OrdinalIgnoreCase)).ToList());
    }

    public Task<bool> Validate(string tool, JsonElement args, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tool) || !Snapshot.Connected || !McpClientSession.IsToolAllowed(tool, Snapshot.AllowedTools)) { return Task.FromResult(false); }
        var descriptor = Snapshot.Tools.FirstOrDefault(t => string.Equals(t.Name, tool.Trim(), StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(descriptor is not null && args.ValueKind is JsonValueKind.Object or JsonValueKind.Undefined or JsonValueKind.Null);
    }

    public async Task<McpServerState> ConnectServer(McpConnectionConfig config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        var endpoint = McpClientSession.ValidateEndpoint(config.Url, config.Command);
        var normalized = McpToolStateMapper.NormalizeConfig(config, endpoint);
        McpToolStateMapper.ValidateHeaderName(normalized.HeaderName);
        await _session.DropAsync().ConfigureAwait(true);
        var tools = await ProbeServerForConnectAsync(config, endpoint, normalized, ct).ConfigureAwait(true);
        var connected = McpToolStateMapper.BuildConnectedState(Snapshot, normalized, config, tools, NowUtc(), fromNeuronConnect: false);
        await McpToolLifecycle.SaveServerStateAsync(this, connected, publishConnectionEvent: true).ConfigureAwait(true);
        return McpToolStateMapper.ToServerState(connected);
    }

    public Task<McpServerState> Configure(McpConnectionConfig config, CancellationToken ct = default)
        => ConnectServer(config, ct);

    public async Task DisconnectServer(CancellationToken ct = default)
    {
        await _session.DropAsync().ConfigureAwait(true);
        var disconnected = McpToolStateMapper.WithoutConfirmationState(Snapshot) with { Connected = false, Status = ConnectionStatus.Disconnected };
        await McpToolLifecycle.SaveServerStateAsync(this, disconnected, publishConnectionEvent: false).ConfigureAwait(true);
    }

    public async Task<JsonElement> Run(string tool, JsonElement args, CancellationToken ct = default)
    {
        ValidateToolCallArgs(tool, args);
        var argumentsString = args.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? "{}" : args.GetRawText();
        var result = await Run(tool, argumentsString, ct).ConfigureAwait(true);
        if (result.IsError) { throw new ToolExecutionException(tool, result.Text); }
        return ToolResultJson.From(result.Text, _log);
    }

    public async Task<ToolResult> Run(string tool, string arguments, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tool);
        if (!Snapshot.Connected) { throw new InvalidOperationException("The MCP server is not connected; connect first."); }
        if (!McpClientSession.IsToolAllowed(tool, Snapshot.AllowedTools))
        {
            throw new ToolExecutionException(tool, $"Tool '{tool}' was not found in MCP server '{Snapshot.Title}'.", isNotFound: true);
        }
        var gate = await McpConfirmationGate.CheckAsync(
            Snapshot,
            Id,
            Caller,
            Confirmations,
            tool,
            next => McpToolLifecycle.SaveServerStateAsync(this, next, false),
            Services.GetService<CallerAuthority>(),
            arguments).ConfigureAwait(true);
        if (gate is not null) { return gate; }
        var endpoint = McpClientSession.ValidateEndpoint(Snapshot.Url, Snapshot.Command);
        var clock = Stopwatch.StartNew();
        var result = await _session.CallToolAsync(endpoint, CreateClientAsync, tool, arguments, ct).ConfigureAwait(true);
        await PublishAsync(new McpToolRan(tool, result.IsError, (int)clock.ElapsedMilliseconds)).ConfigureAwait(true);
        return result;
    }

    [On]
    public async Task OnConfirmationAnswered(ConfirmationAnswered answered)
    {
        ArgumentNullException.ThrowIfNull(answered);
        if (McpConfirmationGate.ResolvePending(Snapshot, answered) is { } next) { await McpToolLifecycle.SaveServerStateAsync(this, next, publishConnectionEvent: false).ConfigureAwait(true); }
    }

    protected override async Task OnConnectedAsync()
    {
        await _session.DropAsync().ConfigureAwait(true);
        var config = await UseCredentialAsync((c, _) => Task.FromResult(McpToolStateMapper.ParseConfigOnly(c.Value, Snapshot, _log)), CancellationToken.None).ConfigureAwait(true);
        if (!McpToolLifecycle.TryPrepareEndpoint(config, out var endpoint)) { await McpToolLifecycle.FailValidationAsync(this, config).ConfigureAwait(true); return; }
        var normalized = McpToolStateMapper.NormalizeConfig(config, endpoint);
        await SaveQuietly(McpToolStateMapper.BuildPendingState(Snapshot, normalized, NowUtc())).ConfigureAwait(true);
        await McpToolLifecycle.CompleteConnectProbeAsync(this, endpoint, normalized, config).ConfigureAwait(true);
    }

    protected override async Task<ConnectionProbeResult> ProbeAsync(Credential credential, CancellationToken ct)
    {
        var config = McpToolStateMapper.ParseConfigOnly(credential.Value, Snapshot, _log);
        if (!McpToolLifecycle.TryPrepareEndpoint(config, out var endpoint))
        {
            return ConnectionProbeResult.Failing("Invalid MCP server URL. Absolute HTTP/HTTPS URL or stdio command required.");
        }
        var normalized = McpToolStateMapper.NormalizeConfig(config, endpoint);
        try
        {
            ToolDescriptor[] tools;
            if (!string.IsNullOrWhiteSpace(config.Command))
            {
                tools = await _session.ListToolsAsync(
                    endpoint,
                    (_, token) => _session.CreateStdioClientAsync(normalized.Title, config.Command, config.Arguments, config.WorkingDirectory, token),
                    ct).ConfigureAwait(true);
            }
            else
            {
                var headers = McpClientSession.BuildHeaders(normalized.HeaderName, normalized.HeaderPrefix, McpToolStateMapper.ExtractToken(credential.Value));
                tools = await _session.ProbeAsync(endpoint, headers, ct).ConfigureAwait(true);
            }
            return ConnectionProbeResult.Connected($"Connected to {normalized.Title} ({tools.Length} tools).");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WarnProbeFailed(_log, ex, normalized.Url);
            return ConnectionProbeResult.Failing($"Probe failed: {ex.Message}");
        }
    }

    protected override async Task OnDisconnectedAsync()
    {
        await _session.DropAsync().ConfigureAwait(true);
        var disconnected = McpToolStateMapper.WithoutConfirmationState(Snapshot) with { Connected = false, Tools = [] };
        await Commit(disconnected, new ConnectionUpdated(Key.Connector, Key.Connection), new McpServerChanged(McpToolStateMapper.ToServerState(disconnected))).ConfigureAwait(true);
    }

    public ValueTask DisposeAsync() => new(_session.DropAsync());

    private async Task<ToolDescriptor[]> ProbeServerForConnectAsync(McpConnectionConfig config, Uri endpoint, McpNormalizedConfig normalized, CancellationToken ct)
    {
        try
        {
            Func<Uri, CancellationToken, Task<McpClient>> connect = !string.IsNullOrWhiteSpace(config.Command)
                ? (_, token) => _session.CreateStdioClientAsync(normalized.Title, config.Command, config.Arguments, config.WorkingDirectory, token)
                : CreateClientAsync;
            return await _session.ListToolsAsync(endpoint, connect, ct).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            var failed = McpToolStateMapper.BuildFailedState(Snapshot, normalized, config, error.Message, NowUtc());
            await McpToolLifecycle.SaveServerStateAsync(this, failed, publishConnectionEvent: false).ConfigureAwait(true);
            throw new InvalidOperationException($"MCP server {normalized.Url} is unreachable: {error.Message}", error);
        }
    }

    private void ValidateToolCallArgs(string tool, JsonElement args)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tool);
        if (!Snapshot.Connected) { throw new ToolExecutionException(tool, $"MCP server '{Snapshot.Title}' is not connected."); }
        if (!McpClientSession.IsToolAllowed(tool, Snapshot.AllowedTools)
            || (Snapshot.Tools.Length > 0 && Snapshot.Tools.FirstOrDefault(t => string.Equals(t.Name, tool.Trim(), StringComparison.OrdinalIgnoreCase)) is null))
        {
            throw new ToolExecutionException(tool, $"Tool '{tool}' was not found in MCP server '{Snapshot.Title}'.", isNotFound: true);
        }
        if (args.ValueKind is not (JsonValueKind.Object or JsonValueKind.Undefined or JsonValueKind.Null))
        {
            throw new ToolExecutionException(tool, "Tool arguments must be a JSON object.", isValidationError: true);
        }
    }

    internal McpToolConnectionState CurrentSnapshot => Snapshot;
    internal NeuronId NeuronId => Id;
    internal (string Brain, string Connector, string Connection) KeyRef => Key;
    internal ILogger LogRef => _log;
    internal McpClientSession Session => _session;
    internal DateTimeOffset NowUtc() => Clock.GetUtcNow();
    internal Task CommitStateAsync(McpToolConnectionState state, params Signal[] signals) => Commit(state, signals);
    internal Task RecordStateAsync(McpToolConnectionState state, Signal signal) => Record(state, signal);
    internal Task PublishEventAsync(Signal signal) => PublishAsync(signal);
    internal Task MarkFailingAsync(string message) => MarkFailing(message);

    internal Task<McpClient> CreateClientAsync(Uri endpoint, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(Snapshot.Command))
        {
            return _session.CreateStdioClientAsync(Snapshot.Title, Snapshot.Command, Snapshot.Arguments, Snapshot.WorkingDirectory, ct);
        }
        if (Snapshot.Secrets.Count == 0) { return _session.CreateClientAsync(endpoint, headers: null, ct); }
        return UseCredentialAsync((credential, token) =>
        {
            var headers = McpClientSession.BuildHeaders(Snapshot.HeaderName, Snapshot.HeaderPrefix, McpToolStateMapper.ExtractToken(credential.Value));
            return _session.CreateClientAsync(endpoint, headers, token);
        }, ct);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Probing MCP server '{Url}' failed.")]
    private static partial void WarnProbeFailed(ILogger logger, Exception exception, string url);
}
