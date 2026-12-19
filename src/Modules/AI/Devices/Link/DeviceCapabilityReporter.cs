using System.Runtime.InteropServices;
using System.Security.Cryptography;
using DigitalBrain.Identity.Local.Machine;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Devices.Link;

internal sealed partial class DeviceCapabilityReporter
{
    private readonly CloudClient _cloud;
    private readonly ILocalRuntime[] _runtimes;
    private readonly MachineId _thisMachine;
    private readonly ILogger _logger;
    private readonly TimeProvider _clock;
    private readonly Func<string>? _deviceNameProvider;
    private readonly IOptionsMonitor<DevicesOptions>? _options;
    private readonly IConnectedComputeRouter? _computeRouter;
    private readonly IClientCodeSandboxConsent? _consentStore;
    private readonly IClientResourceConsent? _resourceConsent;
    private readonly ILocalPcResourceExecutor? _localResourceExecutor;
    private readonly IClientEngineeringConsent? _engineeringConsent;
    private readonly SemaphoreSlim _syncGate = new(1, 1);

    private volatile IReadOnlyDictionary<string, (ILocalRuntime Runtime, ModelCard Card)> _advertised =
        new Dictionary<string, (ILocalRuntime Runtime, ModelCard Card)>(StringComparer.OrdinalIgnoreCase);

    private volatile bool _modelsDirty = true;
    private bool _reportedOnce;
    private bool _computeReportedOnce;
    private bool _lastAdvertisedSandboxReady;
    private bool _lastAdvertisedAllowClientCodeSandbox;
    private bool _lastAdvertisedAllowFolders;
    private bool _lastAdvertisedAllowConsole;
    private bool _lastAdvertisedAllowConnectedEngineering;
    private ComputeConsentMode _lastAdvertisedConsentMode = ComputeConsentMode.ExplicitToggle;
    private DateTimeOffset _lastComputeHeartbeatAt = DateTimeOffset.MinValue;

    public DeviceCapabilityReporter(
        CloudClient cloud,
        IEnumerable<ILocalRuntime> runtimes,
        MachineId thisMachine,
        ILogger logger,
        TimeProvider clock,
        Func<string>? deviceNameProvider = null,
        IOptionsMonitor<DevicesOptions>? options = null,
        IConnectedComputeRouter? computeRouter = null,
        IClientCodeSandboxConsent? consentStore = null,
        IClientResourceConsent? resourceConsent = null,
        ILocalPcResourceExecutor? localResourceExecutor = null,
        IClientEngineeringConsent? engineeringConsent = null)
    {
        _cloud = cloud;
        _runtimes = LocalRuntimeSurvey.Order(runtimes);
        _thisMachine = thisMachine;
        _logger = logger;
        _clock = clock;
        _deviceNameProvider = deviceNameProvider;
        _options = options;
        _computeRouter = computeRouter;
        _consentStore = consentStore;
        _resourceConsent = resourceConsent;
        _localResourceExecutor = localResourceExecutor;
        _engineeringConsent = engineeringConsent;
    }

    public void MarkModelsDirty() => _modelsDirty = true;

    public void MarkLinkChanged()
    {
        _modelsDirty = true;
        _computeReportedOnce = false;
    }

    public bool TryGetAdvertisedModel(string modelId, out (ILocalRuntime Runtime, ModelCard Card) target)
        => _advertised.TryGetValue(modelId, out target);

    public ComputeCapabilityOptions CurrentComputeOptions()
        => _options?.CurrentValue.Compute ?? new ComputeCapabilityOptions();

    public bool EffectiveAllowClientCodeSandbox(ComputeCapabilityOptions compute)
        => _consentStore is not null ? _consentStore.Resolve(compute.AllowClientCodeSandbox) : compute.AllowClientCodeSandbox;

    public bool EffectiveAllowWindowsFolderGateway() => _resourceConsent?.AllowWindowsFolderGateway ?? false;
    public bool EffectiveAllowConsole() => _resourceConsent?.AllowConsole ?? false;
    public bool EffectiveAllowConnectedEngineering() => _engineeringConsent?.AllowConnectedEngineering ?? false;

    public ComputeCapabilityAdvertisement BuildComputeCapabilityAdvertisement(LinkSecrets secrets, string[]? consentedFolderLabels = null)
    {
        var compute = CurrentComputeOptions();
        var allowClientCodeSandbox = EffectiveAllowClientCodeSandbox(compute);
        var sandboxReady = compute.IsClientCodeSandboxConsentedWith(allowClientCodeSandbox);
        var allowFolders = EffectiveAllowWindowsFolderGateway();
        var allowConsole = EffectiveAllowConsole();
        var allowEngineering = EffectiveAllowConnectedEngineering();
        return new ComputeCapabilityAdvertisement(
            MachineId: _thisMachine.Value,
            DeviceName: DeviceName(),
            ConsentMode: compute.ConsentMode,
            SandboxReady: sandboxReady,
            SandboxRuntime: "unit-host",
            OsDescription: RuntimeInformation.OSDescription,
            MaxConcurrency: compute.MaxConcurrency,
            HeartbeatAt: _clock.GetUtcNow(),
            KeyThumbprint: ComputeKeyThumbprint(secrets.PrivateKeyPkcs8),
            AllowClientCodeSandbox: allowClientCodeSandbox,
            AdvertisedCapabilities: ClientComputeConsentPolicy.CapabilitiesFor(sandboxReady, allowFolders, allowConsole, allowEngineering),
            AllowWindowsFolderGateway: allowFolders,
            AllowConsole: allowConsole,
            ConsentedFolderLabels: allowFolders ? consentedFolderLabels : null,
            ConsoleRequiresPersonApproval: true,
            AllowConnectedEngineering: allowEngineering);
    }

    public async Task SyncMetadataAsync(LinkSecrets secrets, CancellationToken ct)
    {
        await _syncGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await ReportReadyModelsIfNeededAsync(ct).ConfigureAwait(false);
            await ReportComputeCapabilityIfNeededAsync(secrets, ct).ConfigureAwait(false);
        }
        finally { _syncGate.Release(); }
    }

    public async Task ResetAsync(CancellationToken ct)
    {
        await _syncGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _advertised = new Dictionary<string, (ILocalRuntime Runtime, ModelCard Card)>(StringComparer.OrdinalIgnoreCase);
            _reportedOnce = false;
            _modelsDirty = true;
            _computeReportedOnce = false;
            _lastAdvertisedSandboxReady = false;
            _lastAdvertisedAllowClientCodeSandbox = false;
            _lastAdvertisedAllowFolders = false;
            _lastAdvertisedAllowConsole = false;
            _lastAdvertisedAllowConnectedEngineering = false;
            _lastComputeHeartbeatAt = DateTimeOffset.MinValue;
        }
        finally { _syncGate.Release(); }
    }

    private string DeviceName()
    {
        var custom = _deviceNameProvider?.Invoke();
        return !string.IsNullOrWhiteSpace(custom)
            ? custom.Trim()
            : string.IsNullOrWhiteSpace(Environment.MachineName) ? _thisMachine.Value : Environment.MachineName;
    }

    private static string? ComputeKeyThumbprint(byte[]? pkcs8)
    {
        if (pkcs8 is not { Length: > 0 }) { return null; }
        using var key = ECDsa.Create();
        key.ImportPkcs8PrivateKey(pkcs8, out _);
        return DeviceKeys.Thumbprint(key.ExportSubjectPublicKeyInfo());
    }
}
