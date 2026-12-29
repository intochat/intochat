using IntoChat.Access;
using IntoChat.Capabilities.Connections;
using IntoChat.Host.Configuration;
using IntoChat.Host.Orleans;
using IntoChat.Kernel;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Retry;

namespace IntoChat.Mcp;

internal sealed partial class McpServersBootstrap : IHostedService, IDisposable
{
    private const int MaxAttempts = 5;
    private static readonly TimeSpan DefaultBackoff = TimeSpan.FromMilliseconds(500);

    private readonly IServiceProvider _services;
    private readonly IOptions<McpModuleOptions> _options;
    private readonly IHostApplicationLifetime? _lifetime;
    private readonly IBrainObserver? _brains;
    private readonly ILogger _logger;
    private readonly IReadOnlyList<IMcpConnectionSeedProvider> _seedProviders;
    private readonly INeuronProxies? _neuronProxies;
    private readonly TimeSpan _retryBackoff;
    private readonly Lock _lock = new();
    private CancellationTokenSource? _cts;
    private CancellationTokenRegistration _startedRegistration;
    private Task? _bootstrapTask;
    private bool _disposed;

    [ActivatorUtilitiesConstructor]
    public McpServersBootstrap(
        IServiceProvider services,
        IOptions<McpModuleOptions> options,
        IHostApplicationLifetime? lifetime = null,
        IBrainObserver? brains = null,
        ILogger<McpServersBootstrap>? logger = null,
        IEnumerable<IMcpConnectionSeedProvider>? seedProviders = null)
        : this(services, options, lifetime, brains, logger, seedProviders, null, null) { }

    internal McpServersBootstrap(
        IServiceProvider services,
        IOptions<McpModuleOptions> options,
        IHostApplicationLifetime? lifetime,
        IBrainObserver? brains,
        ILogger<McpServersBootstrap>? logger = null,
        IEnumerable<IMcpConnectionSeedProvider>? seedProviders = null,
        INeuronProxies? neuronProxies = null,
        TimeSpan? retryBackoff = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        _services = services;
        _options = options;
        _lifetime = lifetime;
        _brains = brains;
        _logger = (ILogger?)logger ?? NullLogger<McpServersBootstrap>.Instance;
        _seedProviders = seedProviders?.ToArray() ?? [];
        _neuronProxies = neuronProxies;
        _retryBackoff = retryBackoff ?? DefaultBackoff;
    }

    private IMcpToolConnection ResolveToolConnection(NeuronId id)
        => _neuronProxies?.Get<IMcpToolConnection>(id) ?? SiloNeurons.Get<IMcpToolConnection>(_services, id);

    private IConnection ResolveConnection(NeuronId id)
        => _neuronProxies?.Get<IConnection>(id) ?? SiloNeurons.Get<IConnection>(_services, id);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_options.Value.Servers is not { Count: > 0 } && _seedProviders.Count == 0) { return Task.CompletedTask; }
        if (_lifetime is not null) { _startedRegistration = _lifetime.ApplicationStarted.Register(BeginBootstrap); }
        else { BeginBootstrap(); }
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _startedRegistration.Dispose();
        Task? bootstrapTask;
        CancellationTokenSource? cts;
        lock (_lock) { cts = _cts; bootstrapTask = _bootstrapTask; _cts = null; _bootstrapTask = null; }
        if (cts is not null) { await cts.CancelAsync().ConfigureAwait(false); cts.Dispose(); }
        if (bootstrapTask is not null)
        {
            try { await bootstrapTask.WaitAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { DebugBootstrapWaitCanceled(_logger); }
        }
    }

    internal Task WaitForCompletionAsync(CancellationToken cancellationToken = default)
    {
        Task? task;
        lock (_lock) { task = _bootstrapTask; }
        return task is null ? Task.CompletedTask : task.WaitAsync(cancellationToken);
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _startedRegistration.Dispose();
        CancellationTokenSource? cts;
        lock (_lock) { cts = _cts; _cts = null; _bootstrapTask = null; }
        if (cts is not null) { cts.Cancel(); cts.Dispose(); }
    }

    private void BeginBootstrap()
    {
        lock (_lock)
        {
            if (_disposed || _bootstrapTask is not null) { return; }
            _cts = _lifetime is not null ? CancellationTokenSource.CreateLinkedTokenSource(_lifetime.ApplicationStopping) : new CancellationTokenSource();
            var token = _cts.Token;
            _bootstrapTask = Task.Run(() => RunBootstrapAsync(token), token);
        }
    }

    private async Task RunBootstrapAsync(CancellationToken cancellationToken)
    {
        if (_brains is null) { return; }
        var servers = _options.Value.Servers ?? new Dictionary<string, McpServerOptions>(StringComparer.OrdinalIgnoreCase);
        if (servers.Count == 0 && _seedProviders.Count == 0) { return; }
        var reconciled = new HashSet<(string Brain, string Server)>();
        var seeded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pipeline = BuildRetryPipeline();
        try
        {
            await pipeline.ExecuteAsync(async token =>
            {
                if (!await ExecutePassAsync(servers, reconciled, seeded, token).ConfigureAwait(false))
                {
                    throw new TimeoutException("MCP bootstrap pass still has pending work.");
                }
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnBootstrapIncomplete(_logger, error, MaxAttempts);
        }
    }

    private ResiliencePipeline BuildRetryPipeline() => new ResiliencePipelineBuilder
    {
        TimeProvider = _services.GetService<TimeProvider>() ?? TimeProvider.System,
    }.AddRetry(new RetryStrategyOptions
    {
        MaxRetryAttempts = MaxAttempts - 1,
        Delay = _retryBackoff > TimeSpan.Zero ? _retryBackoff : TimeSpan.FromMilliseconds(1),
        BackoffType = DelayBackoffType.Linear,
        ShouldHandle = new PredicateBuilder().Handle<Exception>(static ex => ex is not OperationCanceledException),
    }).Build();

    private async Task<bool> ExecutePassAsync(
        Dictionary<string, McpServerOptions> servers,
        HashSet<(string Brain, string Server)> reconciled,
        HashSet<string> seeded,
        CancellationToken cancellationToken)
    {
        var brainIds = await ListBrainsAsync(cancellationToken).ConfigureAwait(false);
        var anyPending = false;
        foreach (var brainId in brainIds.Where(static b => !string.IsNullOrWhiteSpace(b)))
        {
            anyPending |= await ReconcileBrainServersAsync(new BrainId(brainId), brainId, servers, reconciled, cancellationToken).ConfigureAwait(false);
        }
        if (brainIds.Contains(IntoChatOSNames.DefaultOwnerBrainId, StringComparer.Ordinal))
        {
            anyPending |= await McpServerSeeder.ApplyOwnerSeedsAsync(_services, _seedProviders, ResolveToolConnection, ResolveConnection, new BrainId(IntoChatOSNames.DefaultOwnerBrainId), seeded, _logger, cancellationToken).ConfigureAwait(false);
        }
        return !anyPending;
    }

    private async Task<string[]> ListBrainsAsync(CancellationToken cancellationToken)
    {
        var edge = _services.GetService<CallerAuthority>();
        using (edge?.Enter(edge.RelayedPerson(IntoChatOSNames.DefaultOwnerBrainId, IntoChatOSNames.DefaultOwnerBrainId, new BrainId(IntoChatOSNames.DefaultOwnerBrainId))))
        {
            return await _brains!.Brains(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<bool> ReconcileBrainServersAsync(
        BrainId brain, string brainId, Dictionary<string, McpServerOptions> servers, HashSet<(string, string)> reconciled, CancellationToken cancellationToken)
    {
        var anyPending = false;
        foreach (var (name, serverOptions) in servers)
        {
            if (serverOptions is null || reconciled.Contains((brainId, name))) { continue; }
            try { await ReconcileServerAsync(brain, name, serverOptions, cancellationToken).ConfigureAwait(false); reconciled.Add((brainId, name)); }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                anyPending = true;
                DebugReconcileDeferred(_logger, error, name, brainId);
            }
        }
        return anyPending;
    }

    private async Task ReconcileServerAsync(BrainId brain, string name, McpServerOptions serverOptions, CancellationToken cancellationToken)
    {
        var edge = _services.GetService<CallerAuthority>();
        using var edgeScope = edge?.Enter(edge.Module(McpHosting.ManifestName, brain));
        var server = ResolveToolConnection(IMcpToolConnection.NeuronIdOf(brain, name));
        var state = await server.ReadState(cancellationToken).ConfigureAwait(false);
        if (!serverOptions.Enabled) { if (state.Connected) { await server.DisconnectServer(cancellationToken).ConfigureAwait(false); } return; }
        var title = string.IsNullOrWhiteSpace(serverOptions.Title) ? name : serverOptions.Title.Trim();
        var url = !string.IsNullOrWhiteSpace(serverOptions.Command)
            ? McpClientSession.ValidateEndpoint(serverOptions.Url, serverOptions.Command).AbsoluteUri
            : serverOptions.Url;
        if (!state.Connected || !string.Equals(state.Url, url, StringComparison.Ordinal)
            || !SameTools(state.AllowedTools, serverOptions.AllowedTools) || state.ConfirmationMode != serverOptions.ConfirmationMode)
        {
            await server.ConnectServer(
                new McpConnectionConfig(
                    url,
                    title,
                    AllowedTools: serverOptions.AllowedTools,
                    ConfirmationMode: serverOptions.ConfirmationMode,
                    Command: serverOptions.Command,
                    Arguments: serverOptions.Arguments,
                    WorkingDirectory: serverOptions.WorkingDirectory),
                cancellationToken).ConfigureAwait(false);
        }
    }

    internal static string SerializeSeedPayload(McpConnectionConfig config, string token) => McpServerSeeder.SerializeSeedPayload(config, token);

    private static bool SameTools(string[]? left, string[]? right)
        => left is null && right is null || (left is not null && right is not null && left.SequenceEqual(right, StringComparer.Ordinal));

    [LoggerMessage(Level = LogLevel.Warning, Message = "MCP server bootstrap did not complete cleanly after {Attempts} attempts.")]
    private static partial void WarnBootstrapIncomplete(ILogger logger, Exception error, int attempts);

    [LoggerMessage(Level = LogLevel.Debug, Message = "MCP server '{Server}' for brain '{Brain}' deferred; retrying.")]
    private static partial void DebugReconcileDeferred(ILogger logger, Exception error, string server, string brain);

    [LoggerMessage(Level = LogLevel.Debug, Message = "MCP server bootstrap wait canceled during shutdown.")]
    private static partial void DebugBootstrapWaitCanceled(ILogger logger);
}
