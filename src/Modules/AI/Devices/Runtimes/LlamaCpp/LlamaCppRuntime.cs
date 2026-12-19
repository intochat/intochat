using System.Runtime.CompilerServices;
using System.Threading.Channels;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;

internal sealed partial class LlamaCppRuntime : ILocalRuntime, IDisposable, IAsyncDisposable
{
    public const string DownloadHttpClientName = "devices.llama-cpp.download";
    public const string ProbeHttpClientName = "devices.llama-cpp.probe";

    private readonly Func<DevicesOptions> _optionsAccessor;
    private readonly LlamaCppProcessHost _processHost;
    private readonly IHardwareProbe? _hardware;
    private readonly IEgress _egress;
    private readonly ILogger<LlamaCppRuntime> _logger;
    private readonly IReadOnlyDictionary<string, LlamaCppModelSpec> _catalog;
    private readonly Func<Hardware, LlamaCppBinaryPackage> _binarySelector;

    public LlamaCppRuntime(
        IOptionsMonitor<DevicesOptions> options,
        LlamaCppProcessHost processHost,
        IHardwareProbe? hardware,
        IEgress egress,
        ILogger<LlamaCppRuntime> logger)
        : this(() => options.CurrentValue, processHost, hardware, egress, logger, LlamaCppModels.Catalog, LlamaCppModels.SelectBinaryPackage)
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    internal LlamaCppRuntime(
        DevicesOptions options,
        LlamaCppProcessHost processHost,
        IHardwareProbe? hardware,
        IEgress egress,
        ILogger<LlamaCppRuntime> logger,
        IReadOnlyDictionary<string, LlamaCppModelSpec>? catalog = null,
        Func<Hardware, LlamaCppBinaryPackage>? binarySelector = null)
        : this(() => options, processHost, hardware, egress, logger, catalog ?? LlamaCppModels.Catalog, binarySelector ?? LlamaCppModels.SelectBinaryPackage)
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    private LlamaCppRuntime(
        Func<DevicesOptions> optionsAccessor,
        LlamaCppProcessHost processHost,
        IHardwareProbe? hardware,
        IEgress egress,
        ILogger<LlamaCppRuntime> logger,
        IReadOnlyDictionary<string, LlamaCppModelSpec> catalog,
        Func<Hardware, LlamaCppBinaryPackage> binarySelector)
    {
        _optionsAccessor = optionsAccessor;
        _processHost = processHost;
        _hardware = hardware;
        _egress = egress;
        _logger = logger;
        _catalog = catalog;
        _binarySelector = binarySelector;
    }

    public RuntimeId Id => RuntimeId.LlamaCpp;

    private Hardware ReadHardware() => _hardware?.Read() ?? new Hardware(0, 0, []);

    internal bool IsBinaryReady => IsBinaryInstalled(_binarySelector(ReadHardware()));

    internal bool IsModelReady(ModelId id)
        => IsBinaryReady && _catalog.TryGetValue(id.Value, out var spec) && IsModelInstalled(spec);

    internal VramFitReport EvaluateChatVramFit(int? contextWindowTokens = null)
        => ComputeVramFitReport(ReadHardware(), contextWindowTokens ?? _optionsAccessor().LlamaCpp?.ContextWindowTokens ?? 16_384);

    internal static VramFitReport ComputeVramFitReport(Hardware hardware, int contextWindowTokens = 16_384)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        var verdict = LlamaCppVramFitCalculator.Evaluate(LlamaCppModels.Qwen25Coder14BUncensored, contextWindowTokens, hardware);
        var availableAfterReserve = Math.Max(0L, verdict.AvailableVramBytes - verdict.OsAndVoiceReserveBytes);
        var recommended = verdict.FitsPureVram ? KnownModels.Qwen25Coder14BUncensored.Id.Value : KnownModels.Qwen35.Id.Value;
        return new VramFitReport(verdict.AvailableVramBytes, availableAfterReserve, verdict.TotalRequiredVramBytes, verdict.FitsPureVram, recommended);
    }

    private string ModelDirectory
        => !string.IsNullOrWhiteSpace(_optionsAccessor().LlamaCpp?.ModelDirectory)
            ? _optionsAccessor().LlamaCpp!.ModelDirectory!.Trim()
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat", "models", "llama-cpp");

    private string BinaryDirectory
        => !string.IsNullOrWhiteSpace(_optionsAccessor().LlamaCpp?.BinaryDirectory)
            ? _optionsAccessor().LlamaCpp!.BinaryDirectory!.Trim()
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat", "runtimes", "llama-cpp");

    public Task<RuntimeStatus> Probe(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new RuntimeStatus(Id, Reachable: true, Version: LlamaCppModels.ReleaseVersion, Endpoint: _processHost.ActiveEndpoint));
    }

    public async IAsyncEnumerable<ModelCard> Catalog([EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        foreach (var card in KnownModels.All)
        {
            ct.ThrowIfCancellationRequested();
            if (card.Provider == AiProvider.LlamaCpp && _catalog.ContainsKey(card.Id.Value)) { yield return card; }
        }
    }

    public async IAsyncEnumerable<ModelCard> Installed([EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        if (!IsBinaryInstalled(_binarySelector(ReadHardware()))) { yield break; }

        foreach (var card in KnownModels.All)
        {
            ct.ThrowIfCancellationRequested();
            if (card.Provider == AiProvider.LlamaCpp && _catalog.TryGetValue(card.Id.Value, out var spec) && IsModelInstalled(spec))
            {
                yield return card;
            }
        }
    }

    public Task<IReadOnlyCollection<ModelId>> Loaded(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        IReadOnlyCollection<ModelId> loaded = _processHost.ActiveModel is { } active ? [active] : [];
        return Task.FromResult(loaded);
    }

    public async IAsyncEnumerable<InstallProgress> Install(ModelId id, [EnumeratorCancellation] CancellationToken ct)
    {
        if (!_catalog.TryGetValue(id.Value, out var spec))
        {
            yield return new InstallProgress(id, InstallState.Failed, 0, 0, 0, $"llama.cpp does not serve model '{id.Value}'.");
            yield break;
        }

        var channel = Channel.CreateUnbounded<InstallProgress>();
        var installTask = Task.Run(() => RunInstallAsync(id, spec, channel.Writer, ct), CancellationToken.None);
        try
        {
            await foreach (var progress in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false)) { yield return progress; }
        }
        finally { await installTask.ConfigureAwait(false); }

        ct.ThrowIfCancellationRequested();
    }

    public async Task Remove(ModelId id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!_catalog.TryGetValue(id.Value, out var spec)) { return; }
        await _processHost.StopIfModelAsync(id, ct).ConfigureAwait(false);
        TryDeleteDirectory(GetModelFolder(spec));
    }

    public IChatClient Chat(ModelId id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id.Value);
        if (!_catalog.TryGetValue(id.Value, out var spec))
        {
            throw new ArgumentException($"llama.cpp does not serve model '{id.Value}'.", nameof(id));
        }

        return new IntoChat.OS.Modules.AI.Agents.ToolCallRecoveryChatClient(
            new LazyLlamaCppChatClient(id.Value, ct => EnsureModelEndpointAsync(spec, ct)),
            _logger);
    }

    public void Dispose() => _processHost.Dispose();
    public ValueTask DisposeAsync() => _processHost.DisposeAsync();

    private async Task<Uri> EnsureModelEndpointAsync(LlamaCppModelSpec spec, CancellationToken ct)
    {
        var hw = ReadHardware();
        var exePath = ResolveInstalledBinaryPath(_binarySelector(hw))
            ?? throw new InvalidOperationException($"llama-server is not installed. Install '{spec.Id.Value}' first.");

        var modelDir = GetModelFolder(spec);
        var weightsPath = Path.Combine(modelDir, spec.Weights.FileName);
        if (!File.Exists(weightsPath)) { throw new InvalidOperationException($"GGUF weights for '{spec.Id.Value}' are not installed."); }

        var mmprojPath = spec.Mmproj is { } mm ? Path.Combine(modelDir, mm.FileName) : null;
        var ctxTokens = KnownModels.Find(spec.Id.Value)?.ContextWindowTokens ?? _optionsAccessor().LlamaCpp?.ContextWindowTokens ?? 16_384;
        return await _processHost.EnsureRunningAsync(spec, weightsPath, mmprojPath, exePath, ctxTokens, hw, ct).ConfigureAwait(false);
    }

    private string GetModelFolder(LlamaCppModelSpec spec) => Path.Combine(ModelDirectory, spec.Id.Value);
    private string GetBinaryVersionDirectory(LlamaCppBinaryPackage pkg) => Path.Combine(BinaryDirectory, pkg.Version);

    private string? ResolveInstalledBinaryPath(LlamaCppBinaryPackage pkg)
    {
        var dir = GetBinaryVersionDirectory(pkg);
        return Directory.Exists(dir) ? FindExecutable(dir, pkg.ExecutableRelativePath) : null;
    }

    private bool IsBinaryInstalled(LlamaCppBinaryPackage pkg) => ResolveInstalledBinaryPath(pkg) is not null;

    private bool IsModelInstalled(LlamaCppModelSpec spec)
    {
        var dir = GetModelFolder(spec);
        var weights = Path.Combine(dir, spec.Weights.FileName);
        if (!File.Exists(weights) || new FileInfo(weights).Length != spec.Weights.Bytes) { return false; }
        if (spec.Mmproj is { } mmproj)
        {
            var mmPath = Path.Combine(dir, mmproj.FileName);
            if (!File.Exists(mmPath) || new FileInfo(mmPath).Length != mmproj.Bytes) { return false; }
        }

        return true;
    }
}
