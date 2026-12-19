using System.Runtime.CompilerServices;
using System.Threading.Channels;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices.Voice;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Devices.Runtimes.SherpaOnnx;

internal sealed partial class SherpaOnnxRuntime : ILocalRuntime, IVoiceActivityDetector, IDisposable
{
    public const string HttpClientName = "devices.sherpa-onnx";

    private sealed record InstallTargetSpec(
        bool IsKokoro,
        Uri ArchiveUrl,
        string ArchiveSha256,
        string ArchiveName,
        string ExtractedDirName,
        string ExpectedModelFileName,
        string Label,
        string TargetDirectory,
        long TotalBytes);

    private readonly Func<DevicesOptions> _optionsAccessor;
    private readonly ISherpaVoiceEngine _api;
    private readonly IHttpClientFactory _http;
    private readonly TimeProvider _clock;
    private readonly ILogger<SherpaOnnxRuntime> _logger;
    private readonly SherpaModelAssets _assets;
    private readonly Lock _gate = new();
    private ISherpaTts? _tts;
    private ISherpaTts? _supertonicTts;
    private bool _disposed;

    [ActivatorUtilitiesConstructor]
    public SherpaOnnxRuntime(
        IOptionsMonitor<DevicesOptions> options,
        IHttpClientFactory http,
        TimeProvider clock,
        ILogger<SherpaOnnxRuntime> logger,
        ISherpaVoiceEngine? api = null)
        : this(() => options.CurrentValue, api ?? UnavailableSherpaVoiceEngine.Instance, http, clock, logger, SherpaModelAssets.Default)
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    internal SherpaOnnxRuntime(
        DevicesOptions options,
        ISherpaVoiceEngine api,
        IHttpClientFactory http,
        TimeProvider clock,
        ILogger<SherpaOnnxRuntime> logger,
        SherpaModelAssets? assets = null)
        : this(() => options, api, http, clock, logger, assets ?? SherpaModelAssets.Default)
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    private SherpaOnnxRuntime(
        Func<DevicesOptions> optionsAccessor,
        ISherpaVoiceEngine api,
        IHttpClientFactory http,
        TimeProvider clock,
        ILogger<SherpaOnnxRuntime> logger,
        SherpaModelAssets assets)
    {
        _optionsAccessor = optionsAccessor;
        _api = api;
        _http = http;
        _clock = clock;
        _logger = logger;
        _assets = assets;
    }

    public RuntimeId Id => RuntimeId.SherpaOnnx;

    public bool Ready => File.Exists(VadModelFile) && (IsKokoroInstalled() || IsSupertonicInstalled());

    private string ModelDirectory
        => !string.IsNullOrWhiteSpace(_optionsAccessor().SherpaOnnx?.ModelDirectory)
            ? _optionsAccessor().SherpaOnnx!.ModelDirectory!.Trim()
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat", "models", "sherpa-onnx");

    private string KokoroDirectory => Path.Combine(ModelDirectory, SherpaModels.KokoroDirectoryName);
    private string KokoroModelFile => Path.Combine(KokoroDirectory, SherpaModels.KokoroModelFileName);
    private string SupertonicDirectory => Path.Combine(ModelDirectory, SherpaModels.SupertonicDirectoryName);
    private string SupertonicVocoderFile => Path.Combine(SupertonicDirectory, SherpaModels.SupertonicVocoderFileName);
    private string VadModelFile => Path.Combine(ModelDirectory, SherpaModels.VadFileName);

    public Task<RuntimeStatus> Probe(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new RuntimeStatus(Id, Reachable: true, Version: SherpaModels.SdkVersion, Endpoint: null));
    }

    public async IAsyncEnumerable<ModelCard> Catalog([EnumeratorCancellation] CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await Task.CompletedTask.ConfigureAwait(false);
        yield return KnownModels.Kokoro82M;
        yield return KnownModels.Supertonic3;
    }

    public async IAsyncEnumerable<ModelCard> Installed([EnumeratorCancellation] CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await Task.CompletedTask.ConfigureAwait(false);
        if (IsInstalled()) { yield return KnownModels.Kokoro82M; }
        if (IsSupertonicReady()) { yield return KnownModels.Supertonic3; }
    }

    public async IAsyncEnumerable<InstallProgress> Install(ModelId id, [EnumeratorCancellation] CancellationToken ct)
    {
        if (!TryBuildInstallSpec(id, out var spec, out var error))
        {
            yield return new InstallProgress(id, InstallState.Failed, 0, 0, 0, error);
            yield break;
        }

        var channel = Channel.CreateUnbounded<InstallProgress>();
        var installTask = Task.Run(() => RunInstallAsync(id, spec!, channel.Writer, ct), CancellationToken.None);
        try
        {
            await foreach (var progress in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false)) { yield return progress; }
        }
        finally { await installTask.ConfigureAwait(false); }

        ct.ThrowIfCancellationRequested();
    }

    public Task Remove(ModelId id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (id == KnownModels.Kokoro82M.Id)
        {
            ResetKokoroTts();
            TryDeleteDirectory(KokoroDirectory);
            if (!IsSupertonicInstalled()) { TryDeleteFile(VadModelFile); }
        }
        else if (id == KnownModels.Supertonic3.Id)
        {
            ResetSupertonicTts();
            TryDeleteDirectory(SupertonicDirectory);
            if (!IsKokoroInstalled()) { TryDeleteFile(VadModelFile); }
        }

        return Task.CompletedTask;
    }

    public IChatClient Chat(ModelId id) => throw new NotSupportedException("sherpa-onnx serves speech only.");

    public ITextToSpeechClient? Speak(ModelId id)
    {
        if (id == KnownModels.Kokoro82M.Id && IsInstalled())
        {
            lock (_gate) { ObjectDisposedException.ThrowIf(_disposed, this); }
            return new KokoroSpeechClient(GetOrCreateTts, TryGetOrCreateSupertonicTts, isSupertonicPrimary: false, KnownModels.Kokoro82M.Id.Value);
        }

        if (id == KnownModels.Supertonic3.Id && IsSupertonicReady())
        {
            lock (_gate) { ObjectDisposedException.ThrowIf(_disposed, this); }
            return new KokoroSpeechClient(GetOrCreateSupertonicTts, tryResolveMultilingualTts: null, isSupertonicPrimary: true, KnownModels.Supertonic3.Id.Value);
        }

        return null;
    }

    public IVoiceActivity Open(int sampleRate = 16_000)
        => Ready
            ? new SileroVoiceActivity(_api.CreateVad(VadModelFile, sampleRate))
            : throw new InvalidOperationException("Silero VAD is not installed. Install Kokoro 82M or Supertonic 3 first.");

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) { return; }
            _disposed = true;
        }

        ResetKokoroTts();
        ResetSupertonicTts();
    }

    private bool IsKokoroInstalled() => File.Exists(KokoroModelFile);
    private bool IsSupertonicInstalled() => File.Exists(SupertonicVocoderFile);
    private bool IsInstalled() => IsKokoroInstalled() && File.Exists(VadModelFile);
    private bool IsSupertonicReady() => IsSupertonicInstalled() && File.Exists(VadModelFile);

    private ISherpaTts GetOrCreateTts()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!IsInstalled()) { throw new InvalidOperationException("Kokoro 82M is not installed."); }
            return _tts ??= _api.CreateTts(KokoroDirectory);
        }
    }

    private ISherpaTts GetOrCreateSupertonicTts()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!IsSupertonicReady()) { throw new InvalidOperationException("Supertonic 3 is not installed."); }
            return _supertonicTts ??= _api.CreateSupertonicTts(SupertonicDirectory);
        }
    }

    private ISherpaTts? TryGetOrCreateSupertonicTts()
    {
        lock (_gate)
        {
            return _disposed || !IsSupertonicInstalled() ? null : _supertonicTts ??= _api.CreateSupertonicTts(SupertonicDirectory);
        }
    }

    private void ResetKokoroTts()
    {
        ISherpaTts? existing;
        lock (_gate) { existing = _tts; _tts = null; }
        existing?.Dispose();
    }

    private void ResetSupertonicTts()
    {
        ISherpaTts? existing;
        lock (_gate) { existing = _supertonicTts; _supertonicTts = null; }
        existing?.Dispose();
    }
}
