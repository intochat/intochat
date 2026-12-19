using DigitalBrain;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Devices.Link;

internal sealed partial class DeviceCapabilityReporter
{
    private readonly record struct ComputeStateSnapshot(
        ComputeCapabilityOptions Compute,
        bool SandboxReady,
        bool AllowSandbox,
        bool AllowFolders,
        bool AllowConsole,
        bool AllowEngineering);

    private async Task ReportReadyModelsIfNeededAsync(CancellationToken ct)
    {
        var ready = await CollectReadyModelsAsync(ct).ConfigureAwait(false);
        if (_reportedOnce && !_modelsDirty && SameModelKeys(ready, _advertised)) { return; }

        var advertised = ready.Values
            .Select(static entry => new AdvertisedModel(entry.Card.Id.Value, entry.Card.Name, entry.Card.Family, entry.Card.Can & ~Abilities.Tools))
            .OrderBy(static m => m.Id, StringComparer.Ordinal)
            .ToArray();
        await _cloud.ReportModelsAsync(new ModelsReport(DeviceName(), advertised), ct).ConfigureAwait(false);
        _advertised = ready;
        _reportedOnce = true;
        _modelsDirty = false;
    }

    private async Task ReportComputeCapabilityIfNeededAsync(LinkSecrets secrets, CancellationToken ct)
    {
        var compute = CurrentComputeOptions();
        var allowSandbox = EffectiveAllowClientCodeSandbox(compute);
        var state = new ComputeStateSnapshot(
            compute,
            compute.IsClientCodeSandboxConsentedWith(allowSandbox),
            allowSandbox,
            EffectiveAllowWindowsFolderGateway(),
            EffectiveAllowConsole(),
            EffectiveAllowConnectedEngineering());
        var now = _clock.GetUtcNow();
        var interval = TimeSpan.FromSeconds(Math.Clamp(compute.HeartbeatIntervalSeconds, 1, 300));
        var stateChanged = HasComputeStateChanged(state);
        if (!stateChanged && now - _lastComputeHeartbeatAt < interval) { return; }

        var anyConsented = state.SandboxReady || state.AllowFolders || state.AllowConsole || state.AllowEngineering;
        if (!anyConsented && !stateChanged) { _lastComputeHeartbeatAt = now; return; }

        await PublishComputeHeartbeatAsync(secrets, state, anyConsented, now, ct).ConfigureAwait(false);
    }

    private bool HasComputeStateChanged(ComputeStateSnapshot s)
        => !_computeReportedOnce
            || _lastAdvertisedSandboxReady != s.SandboxReady
            || _lastAdvertisedConsentMode != s.Compute.ConsentMode
            || _lastAdvertisedAllowClientCodeSandbox != s.AllowSandbox
            || _lastAdvertisedAllowFolders != s.AllowFolders
            || _lastAdvertisedAllowConsole != s.AllowConsole
            || _lastAdvertisedAllowConnectedEngineering != s.AllowEngineering;

    private async Task PublishComputeHeartbeatAsync(LinkSecrets secrets, ComputeStateSnapshot state, bool anyConsented, DateTimeOffset now, CancellationToken ct)
    {
        var folderLabels = state.AllowFolders ? await TryReadFolderLabelsAsync(ct).ConfigureAwait(false) : null;
        var advertisement = BuildComputeCapabilityAdvertisement(secrets, folderLabels);
        await _cloud.ReportComputeCapabilityAsync(advertisement, ct).ConfigureAwait(false);

        if (_computeRouter is not null)
        {
            var ownerBrain = new BrainId(IntoChatOSNames.DefaultOwnerBrainId);
            await _computeRouter.RecordHeartbeatAsync(ownerBrain, advertisement, ct).ConfigureAwait(false);
            if (!anyConsented) { await _computeRouter.MarkOfflineAsync(ownerBrain, _thisMachine.Value, ct).ConfigureAwait(false); }
        }

        _computeReportedOnce = true;
        _lastAdvertisedSandboxReady = state.SandboxReady;
        _lastAdvertisedAllowClientCodeSandbox = state.AllowSandbox;
        _lastAdvertisedAllowFolders = state.AllowFolders;
        _lastAdvertisedAllowConsole = state.AllowConsole;
        _lastAdvertisedAllowConnectedEngineering = state.AllowEngineering;
        _lastAdvertisedConsentMode = state.Compute.ConsentMode;
        _lastComputeHeartbeatAt = now;
    }

    private async Task<string[]?> TryReadFolderLabelsAsync(CancellationToken ct)
    {
        if (_localResourceExecutor is null) { return null; }
        try { return await _localResourceExecutor.GetConsentedFolderLabelsAsync(ct).ConfigureAwait(false); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Could not enumerate consented folder labels for capability heartbeat.");
            return null;
        }
    }

    private async Task<Dictionary<string, (ILocalRuntime Runtime, ModelCard Card)>> CollectReadyModelsAsync(CancellationToken ct)
    {
        var ready = new Dictionary<string, (ILocalRuntime Runtime, ModelCard Card)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (runtime, _, installed) in await LocalRuntimeSurvey.ReadAsync(_runtimes, ct, _logger).ConfigureAwait(false))
        {
            foreach (var card in installed.Where(static card => card.Can.HasFlag(Abilities.Text)))
            {
                ready.TryAdd(card.Id.Value, (runtime, card));
            }
        }

        return ready;
    }

    private static bool SameModelKeys(
        IReadOnlyDictionary<string, (ILocalRuntime Runtime, ModelCard Card)> a,
        IReadOnlyDictionary<string, (ILocalRuntime Runtime, ModelCard Card)> b)
        => a.Count == b.Count && a.Keys.All(b.ContainsKey);
}
