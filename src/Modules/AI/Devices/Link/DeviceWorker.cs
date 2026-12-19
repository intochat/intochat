using DigitalBrain.Identity.Local.Machine;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Retry;

namespace IntoChat.OS.Modules.Devices.Link;

internal sealed partial class DeviceWorker : BackgroundService
{
    internal static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan ErrorDelay = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan InitialBackoffDelay = TimeSpan.FromMilliseconds(500);
    internal static readonly TimeSpan MaxBackoffDelay = TimeSpan.FromSeconds(30);
    internal const int MaxConcurrentCalls = 16;

    private readonly CloudClient _cloud;
    private readonly DeviceCredentials _credentials;
    private readonly ILogger<DeviceWorker> _logger;
    private readonly TimeProvider _clock;
    private readonly IServiceProvider? _services;
    private readonly IClientCodeSandboxConsent? _consentStore;
    private readonly IClientResourceConsent? _resourceConsent;
    private readonly IClientEngineeringConsent? _engineeringConsent;
    private readonly Func<double> _jitterProvider;
    private readonly DeviceCapabilityReporter _capabilities;
    private readonly RemoteSynapseWorker _tunnel;
    private readonly SemaphoreSlim _wakeSignal = new(0, 1);
    private readonly SemaphoreSlim _heartbeatWake = new(0, 1);

    public DeviceWorker(
        CloudClient cloud,
        DeviceCredentials credentials,
        IEnumerable<ILocalRuntime> runtimes,
        MachineId thisMachine,
        ILogger<DeviceWorker> logger,
        TimeProvider? clock = null,
        Func<string>? deviceNameProvider = null,
        IServiceProvider? services = null,
        IOptionsMonitor<DevicesOptions>? options = null,
        IConnectedComputeRouter? computeRouter = null,
        ILocalSandboxExecutor? localSandbox = null,
        IClientCodeSandboxConsent? consentStore = null,
        IClientResourceConsent? resourceConsent = null,
        ILocalPcResourceExecutor? localResourceExecutor = null,
        Func<double>? jitterProvider = null,
        IClientEngineeringConsent? engineeringConsent = null,
        ILocalEngineeringExecutor? localEngineeringExecutor = null,
        ILocalDevBoxExecutor? localDevBoxExecutor = null)
    {
        _cloud = cloud;
        _credentials = credentials;
        _logger = logger;
        _clock = clock ?? TimeProvider.System;
        _services = services;
        _consentStore = consentStore;
        _resourceConsent = resourceConsent;
        _engineeringConsent = engineeringConsent;
        _jitterProvider = jitterProvider ?? DefaultJitter;

        _capabilities = new DeviceCapabilityReporter(
            cloud, runtimes, thisMachine, logger, _clock, deviceNameProvider, options, computeRouter,
            consentStore, resourceConsent, localResourceExecutor, engineeringConsent);
        _tunnel = new RemoteSynapseWorker(
            cloud,
            BuildHandlers(thisMachine, logger, localSandbox, localResourceExecutor, localEngineeringExecutor, localDevBoxExecutor),
            logger);

        _consentStore?.Changed += OnSandboxConsentChanged;
        _resourceConsent?.Changed += OnResourceConsentChanged;
        _engineeringConsent?.Changed += OnEngineeringConsentChanged;
    }

    private List<IRemoteSynapseHandler> BuildHandlers(
        MachineId thisMachine,
        ILogger logger,
        ILocalSandboxExecutor? localSandbox,
        ILocalPcResourceExecutor? localResourceExecutor,
        ILocalEngineeringExecutor? localEngineeringExecutor,
        ILocalDevBoxExecutor? localDevBoxExecutor)
    {
        var handlers = new List<IRemoteSynapseHandler>(5) { new ChatSynapseHandler(_capabilities, logger, _clock) };
        if (localSandbox is not null) { handlers.Add(new SandboxSynapseHandler(localSandbox, _capabilities, thisMachine, logger, _clock)); }
        if (localResourceExecutor is not null) { handlers.Add(new PcResourceSynapseHandler(localResourceExecutor, _capabilities, thisMachine, logger, _clock)); }
        if (localEngineeringExecutor is not null) { handlers.Add(new EngineeringSynapseHandler(localEngineeringExecutor, _capabilities, thisMachine, logger, _clock)); }
        if (localDevBoxExecutor is not null) { handlers.Add(new DevBoxSynapseHandler(localDevBoxExecutor, _capabilities, thisMachine, logger, _clock)); }
        return handlers;
    }

    internal void NotifyLinkChanged()
    {
        _capabilities.MarkLinkChanged();
        ReleaseSignal(_wakeSignal);
        ReleaseSignal(_heartbeatWake);
    }

    internal void NotifyInstallChanged(InstallChanged signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (signal.State is InstallState.Ready or InstallState.Cancelled or InstallState.Failed)
        {
            _capabilities.MarkModelsDirty();
            ReleaseSignal(_heartbeatWake);
        }
    }

    internal void NotifyModelsChanged()
    {
        _capabilities.MarkModelsDirty();
        ReleaseSignal(_heartbeatWake);
    }

    public override void Dispose()
    {
        _consentStore?.Changed -= OnSandboxConsentChanged;
        _resourceConsent?.Changed -= OnResourceConsentChanged;
        _engineeringConsent?.Changed -= OnEngineeringConsentChanged;
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var pipeline = CreateSessionRetryPipeline(stoppingToken);
        await pipeline.ExecuteAsync(RunOuterIterationAsync, stoppingToken).ConfigureAwait(false);
    }

    private ResiliencePipeline CreateSessionRetryPipeline(CancellationToken stoppingToken)
        => new ResiliencePipelineBuilder { TimeProvider = _clock }
            .AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts = int.MaxValue,
                Delay = InitialBackoffDelay,
                MaxDelay = MaxBackoffDelay,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                ShouldHandle = new PredicateBuilder().Handle<Exception>(ex => ex is not OperationCanceledException),
                DelayGenerator = args => new ValueTask<TimeSpan?>(ComputeBackoffDelay(args.AttemptNumber + 1, _jitterProvider)),
                OnRetry = async args => await HandleOuterRetryAsync(args.Outcome.Exception!, args.RetryDelay, stoppingToken).ConfigureAwait(false),
            })
            .Build();

    internal async Task Tick(CancellationToken ct = default)
    {
        var secrets = await _credentials.Read(ct).ConfigureAwait(false);
        if (secrets is null)
        {
            await _capabilities.ResetAsync(ct).ConfigureAwait(false);
            return;
        }

        await _capabilities.SyncMetadataAsync(secrets, ct).ConfigureAwait(false);
        if (await _cloud.PollTunnelAsync(ct).ConfigureAwait(false) is { } call)
        {
            await _tunnel.ExecuteAsync(call, ct).ConfigureAwait(false);
        }
    }

    internal IReadOnlyCollection<string> ServedCapabilities => _tunnel.Capabilities;

    internal static TimeSpan ComputeBackoffDelay(int consecutiveFailures, Func<double>? jitterProvider = null)
    {
        var exponent = Math.Clamp(consecutiveFailures - 1, 0, 10);
        var cappedMs = Math.Min(InitialBackoffDelay.TotalMilliseconds * (1 << exponent), MaxBackoffDelay.TotalMilliseconds);
        var sample = Math.Clamp((jitterProvider ?? DefaultJitter)(), 0.0, 1.0);
        var jitteredMs = Math.Min(cappedMs * (0.75 + (0.5 * sample)), MaxBackoffDelay.TotalMilliseconds);
        return TimeSpan.FromMilliseconds(Math.Max(1.0, jitteredMs));
    }

    internal ComputeCapabilityAdvertisement BuildComputeCapabilityAdvertisement(LinkSecrets secrets, string[]? consentedFolderLabels = null)
        => _capabilities.BuildComputeCapabilityAdvertisement(secrets, consentedFolderLabels);

    private static double DefaultJitter() => Random.Shared.NextDouble();
}
