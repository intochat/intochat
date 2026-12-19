using System.Globalization;
using DigitalBrain;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Voice;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.AI.Models;

public sealed class LocalModelReadinessProbe
{
    private readonly LocalRuntimeInventory _inventory;
    private readonly IHardwareProbe? _hardware;
    private readonly IVoiceActivityDetector? _vad;
    private readonly IOptionsMonitor<DevicesOptions>? _devicesOptions;
    private readonly string? _sherpaModelDirectory;
    private readonly int _contextWindowTokens;

    [ActivatorUtilitiesConstructor]
    public LocalModelReadinessProbe(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _inventory = new LocalRuntimeInventory(services, logger: services.GetService<ILogger<LocalRuntimeInventory>>());
        _hardware = services.GetService<IHardwareProbe>();
        _vad = services.GetService<IVoiceActivityDetector>();
        _devicesOptions = services.GetService<IOptionsMonitor<DevicesOptions>>();
        _sherpaModelDirectory = _devicesOptions?.CurrentValue.SherpaOnnx.ModelDirectory;
        _contextWindowTokens = _devicesOptions?.CurrentValue.LlamaCpp.ContextWindowTokens ?? 16_384;
    }

    internal LocalModelReadinessProbe(
        IEnumerable<ILocalRuntime> runtimes,
        IHardwareProbe? hardware = null,
        IVoiceActivityDetector? vad = null,
        string? sherpaModelDirectory = null,
        int contextWindowTokens = 16_384,
        ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(runtimes);
        _inventory = new LocalRuntimeInventory(runtimes, logger: loggerFactory?.CreateLogger<LocalRuntimeInventory>());
        _hardware = hardware;
        _vad = vad;
        _sherpaModelDirectory = sherpaModelDirectory;
        _contextWindowTokens = contextWindowTokens;
    }

    public Task<LocalModelReadinessSnapshot> ProbeAsync(CancellationToken ct = default)
        => ProbeAsync(brain: null, ct);

    public Task<LocalModelReadinessSnapshot> ProbeAsync(BrainId? brain, CancellationToken ct = default)
        => _inventory.EvaluateReadinessAsync(
            hardware: _hardware?.Read(),
            vad: _vad,
            sherpaModelDirectory: _sherpaModelDirectory ?? _devicesOptions?.CurrentValue.SherpaOnnx.ModelDirectory,
            contextWindowTokens: _devicesOptions?.CurrentValue.LlamaCpp.ContextWindowTokens ?? _contextWindowTokens,
            brain: brain,
            ct: ct);

    internal static string FormatUnavailableMessage(LocalModelReadinessSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var parts = new List<string>();
        if (snapshot.MissingOrUnhealthy.Length > 0)
        {
            parts.Add($"Missing or unhealthy local models: {string.Join("; ", snapshot.MissingOrUnhealthy)}.");
        }

        var vramGiB = snapshot.VramFitReport.TotalVramBytes / (1024d * 1024d * 1024d);
        parts.Add(string.Create(
            CultureInfo.InvariantCulture,
            $"VRAM={vramGiB:F1} GiB, recommended chat model='{snapshot.VramFitReport.RecommendedChatModelId}' (pureVRAM={snapshot.VramFitReport.FitsPureVram})."));
        parts.Add("Run 'dotnet run intochat.cs ensure-local-models' to verify or install local models.");
        return string.Join(' ', parts);
    }
}
