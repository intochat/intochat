using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Threading.Channels;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices.Voice;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Devices.Runtimes.SherpaOnnx;

internal sealed class SherpaOnnxRuntime : ILocalRuntime, IVoiceActivityDetector, IDisposable
{
    public const string HttpClientName = "devices.sherpa-onnx";

    private readonly Func<DevicesOptions> _optionsAccessor;
    private readonly ISherpaApi _api;
    private readonly IHttpClientFactory _http;
    private readonly TimeProvider _clock;
    private readonly ILogger<SherpaOnnxRuntime> _logger;
    private readonly SherpaModelAssets _assets;
    private readonly Lock _gate = new();
    private ISherpaTts? _tts;
    private ISherpaTts? _supertonicTts;
    private bool _disposed;

    public SherpaOnnxRuntime(
        IOptionsMonitor<DevicesOptions> options,
        ISherpaApi api,
        IHttpClientFactory http,
        TimeProvider clock,
        ILogger<SherpaOnnxRuntime> logger)
        : this(() => options.CurrentValue, api, http, clock, logger, SherpaModelAssets.Default)
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    internal SherpaOnnxRuntime(
        DevicesOptions options,
        ISherpaApi api,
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
        ISherpaApi api,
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
    {
        get
        {
            var configured = _optionsAccessor().SherpaOnnx?.ModelDirectory;
            if (!string.IsNullOrWhiteSpace(configured))
            {
                return configured.Trim();
            }

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".intochat",
                "models",
                "sherpa-onnx");
        }
    }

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
        if (IsInstalled())
        {
            yield return KnownModels.Kokoro82M;
        }
        if (IsSupertonicReady())
        {
            yield return KnownModels.Supertonic3;
        }
    }

    public async IAsyncEnumerable<InstallProgress> Install(ModelId id, [EnumeratorCancellation] CancellationToken ct)
    {
        var isKokoro = id == KnownModels.Kokoro82M.Id;
        var isSupertonic = id == KnownModels.Supertonic3.Id;
        if (!isKokoro && !isSupertonic)
        {
            yield return new InstallProgress(id, InstallState.Failed, 0, 0, 0, $"sherpa-onnx does not serve model '{id.Value}'.");
            yield break;
        }

        if (isSupertonic && (_assets.SupertonicArchiveUrl is null || string.IsNullOrWhiteSpace(_assets.SupertonicArchiveSha256)))
        {
            yield return new InstallProgress(id, InstallState.Failed, 0, 0, 0, "Supertonic 3 assets are not configured.");
            yield break;
        }

        var archiveUrl = isKokoro ? _assets.KokoroArchiveUrl : _assets.SupertonicArchiveUrl!;
        var expectedArchiveSha = isKokoro ? _assets.KokoroArchiveSha256 : _assets.SupertonicArchiveSha256!;
        var archiveName = isKokoro ? SherpaModels.KokoroArchiveName : SherpaModels.SupertonicArchiveName;
        var extractedDirName = isKokoro ? SherpaModels.KokoroDirectoryName : SherpaModels.SupertonicDirectoryName;
        var expectedModelFileName = isKokoro ? SherpaModels.KokoroModelFileName : SherpaModels.SupertonicVocoderFileName;
        var label = isKokoro ? "Kokoro" : "Supertonic 3";
        var targetDirectory = isKokoro ? KokoroDirectory : SupertonicDirectory;
        var totalBytes = isKokoro ? _assets.TotalBytes : _assets.SupertonicTotalBytes;

        var rootDir = ModelDirectory;
        Directory.CreateDirectory(rootDir);
        var stagingDir = Path.Combine(rootDir, ".staging-" + Guid.NewGuid().ToString("N"));
        var extractDir = Path.Combine(stagingDir, "extract");
        var archiveFile = Path.Combine(stagingDir, archiveName);
        var vadTempFile = Path.Combine(stagingDir, SherpaModels.VadFileName);
        Directory.CreateDirectory(extractDir);

        var channel = Channel.CreateUnbounded<InstallProgress>();
        var installTask = Task.Run(async () =>
        {
            long downloadedTotal = 0;
            try
            {
                channel.Writer.TryWrite(new InstallProgress(id, InstallState.Downloading, 0, 0, totalBytes));

                using var client = _http.CreateClient(HttpClientName);

                downloadedTotal = await DownloadFileAsync(
                    client,
                    archiveUrl,
                    archiveFile,
                    baseBytes: 0,
                    totalBytes,
                    bytes => channel.Writer.TryWrite(ProgressOf(id, InstallState.Downloading, bytes, totalBytes)),
                    ct).ConfigureAwait(false);

                downloadedTotal = await DownloadFileAsync(
                    client,
                    _assets.VadUrl,
                    vadTempFile,
                    baseBytes: downloadedTotal,
                    totalBytes,
                    bytes => channel.Writer.TryWrite(ProgressOf(id, InstallState.Downloading, bytes, totalBytes)),
                    ct).ConfigureAwait(false);

                channel.Writer.TryWrite(new InstallProgress(id, InstallState.Verifying, 99, downloadedTotal, totalBytes));

                var actualArchiveSha = await ComputeSha256Async(archiveFile, ct).ConfigureAwait(false);
                if (!string.Equals(actualArchiveSha, expectedArchiveSha, StringComparison.OrdinalIgnoreCase))
                {
                    channel.Writer.TryWrite(new InstallProgress(
                        id,
                        InstallState.Failed,
                        0,
                        downloadedTotal,
                        totalBytes,
                        $"{label} archive checksum mismatch (expected {expectedArchiveSha}, got {actualArchiveSha})."));
                    return;
                }

                var actualVadSha = await ComputeSha256Async(vadTempFile, ct).ConfigureAwait(false);
                if (!string.Equals(actualVadSha, _assets.VadSha256, StringComparison.OrdinalIgnoreCase))
                {
                    channel.Writer.TryWrite(new InstallProgress(
                        id,
                        InstallState.Failed,
                        0,
                        downloadedTotal,
                        totalBytes,
                        $"Silero VAD checksum mismatch (expected {_assets.VadSha256}, got {actualVadSha})."));
                    return;
                }

                await ExtractTarBz2Async(archiveFile, extractDir, ct).ConfigureAwait(false);
                var extractedDir = Path.Combine(extractDir, extractedDirName);
                var extractedModel = Path.Combine(extractedDir, expectedModelFileName);
                if (!File.Exists(extractedModel))
                {
                    channel.Writer.TryWrite(new InstallProgress(
                        id,
                        InstallState.Failed,
                        0,
                        downloadedTotal,
                        totalBytes,
                        $"Extracted {label} archive did not contain {extractedDirName}/{expectedModelFileName}."));
                    return;
                }

                if (isKokoro)
                {
                    ResetKokoroTts();
                }
                else
                {
                    ResetSupertonicTts();
                }

                var backupDir = targetDirectory + ".old-" + _clock.GetUtcNow().ToUnixTimeMilliseconds();
                if (Directory.Exists(targetDirectory))
                {
                    Directory.Move(targetDirectory, backupDir);
                }

                try
                {
                    Directory.Move(extractedDir, targetDirectory);
                    File.Move(vadTempFile, VadModelFile, overwrite: true);
                }
                catch
                {
                    if (!Directory.Exists(targetDirectory) && Directory.Exists(backupDir))
                    {
                        Directory.Move(backupDir, targetDirectory);
                    }

                    throw;
                }

                TryDeleteDirectory(backupDir);
                channel.Writer.TryWrite(new InstallProgress(id, InstallState.Ready, 100, totalBytes, totalBytes));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Propagated after reader loop finishes; staging cleaned in finally.
            }
            catch (Exception error)
            {
                _logger.LogWarning(error, "Failed installing {Model} for sherpa-onnx.", id.Value);
                channel.Writer.TryWrite(new InstallProgress(
                    id,
                    InstallState.Failed,
                    0,
                    downloadedTotal,
                    totalBytes,
                    $"Install failed: {error.Message}"));
            }
            finally
            {
                TryDeleteDirectory(stagingDir);
                channel.Writer.TryComplete();
            }
        }, CancellationToken.None);

        try
        {
            await foreach (var progress in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                yield return progress;
            }
        }
        finally
        {
            await installTask.ConfigureAwait(false);
        }

        ct.ThrowIfCancellationRequested();
    }

    public Task Remove(ModelId id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (id == KnownModels.Kokoro82M.Id)
        {
            ResetKokoroTts();
            TryDeleteDirectory(KokoroDirectory);
            if (!IsSupertonicInstalled())
            {
                TryDeleteFile(VadModelFile);
            }
            return Task.CompletedTask;
        }

        if (id == KnownModels.Supertonic3.Id)
        {
            ResetSupertonicTts();
            TryDeleteDirectory(SupertonicDirectory);
            if (!IsKokoroInstalled())
            {
                TryDeleteFile(VadModelFile);
            }
            return Task.CompletedTask;
        }

        return Task.CompletedTask;
    }

    public IChatClient Chat(ModelId id)
        => throw new NotSupportedException("sherpa-onnx serves speech only.");

    public ITextToSpeechClient? Speak(ModelId id)
    {
        if (id == KnownModels.Kokoro82M.Id)
        {
            if (!IsInstalled())
            {
                return null;
            }

            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
            }

            return new KokoroSpeechClient(
                GetOrCreateTts,
                TryGetOrCreateSupertonicTts,
                isSupertonicPrimary: false,
                KnownModels.Kokoro82M.Id.Value);
        }

        if (id == KnownModels.Supertonic3.Id)
        {
            if (!IsSupertonicReady())
            {
                return null;
            }

            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
            }

            return new KokoroSpeechClient(
                GetOrCreateSupertonicTts,
                tryResolveMultilingualTts: null,
                isSupertonicPrimary: true,
                KnownModels.Supertonic3.Id.Value);
        }

        return null;
    }

    public IVoiceActivity Open(int sampleRate = 16_000)
    {
        if (!Ready)
        {
            throw new InvalidOperationException("Silero VAD is not installed. Install Kokoro 82M or Supertonic 3 first.");
        }

        return new SileroVoiceActivity(_api.CreateVad(VadModelFile, sampleRate));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        ResetTts();
    }

    private bool IsKokoroInstalled() => File.Exists(KokoroModelFile);

    private bool IsSupertonicInstalled() => File.Exists(SupertonicVocoderFile);

    private bool IsInstalled()
        => IsKokoroInstalled() && File.Exists(VadModelFile);

    private bool IsSupertonicReady()
        => IsSupertonicInstalled() && File.Exists(VadModelFile);

    private ISherpaTts GetOrCreateTts()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!IsInstalled())
            {
                throw new InvalidOperationException("Kokoro 82M is not installed.");
            }

            return _tts ??= _api.CreateTts(KokoroDirectory);
        }
    }

    private ISherpaTts GetOrCreateSupertonicTts()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!IsSupertonicReady())
            {
                throw new InvalidOperationException("Supertonic 3 is not installed.");
            }

            return _supertonicTts ??= _api.CreateSupertonicTts(SupertonicDirectory);
        }
    }

    private ISherpaTts? TryGetOrCreateSupertonicTts()
    {
        lock (_gate)
        {
            if (_disposed || !IsSupertonicInstalled())
            {
                return null;
            }

            return _supertonicTts ??= _api.CreateSupertonicTts(SupertonicDirectory);
        }
    }

    private void ResetKokoroTts()
    {
        ISherpaTts? existing;
        lock (_gate)
        {
            existing = _tts;
            _tts = null;
        }

        existing?.Dispose();
    }

    private void ResetSupertonicTts()
    {
        ISherpaTts? existing;
        lock (_gate)
        {
            existing = _supertonicTts;
            _supertonicTts = null;
        }

        existing?.Dispose();
    }

    private void ResetTts()
    {
        ResetKokoroTts();
        ResetSupertonicTts();
    }

    private static InstallProgress ProgressOf(ModelId id, InstallState state, long bytes, long totalBytes)
    {
        var pct = totalBytes > 0 ? Math.Clamp(bytes * 100.0 / totalBytes, 0.0, 99.0) : 0.0;
        return new InstallProgress(id, state, pct, bytes, totalBytes);
    }

    private static async Task<long> DownloadFileAsync(
        HttpClient client,
        Uri url,
        string destination,
        long baseBytes,
        long totalBytes,
        Action<long> report,
        CancellationToken ct)
    {
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var target = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 81_920, useAsync: true);

        var buffer = new byte[81_920];
        var reportStride = Math.Min(1_048_576L, Math.Max(1L, totalBytes / 10));
        long written = 0;
        long lastReported = 0;
        while (true)
        {
            var read = await source.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            written += read;
            if (written - lastReported >= reportStride || baseBytes + written == totalBytes)
            {
                lastReported = written;
                report(baseBytes + written);
            }
        }

        var finalTotal = baseBytes + written;
        if (written > lastReported)
        {
            report(finalTotal);
        }

        return finalTotal;
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81_920, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    private static async Task ExtractTarBz2Async(string archivePath, string destinationDir, CancellationToken ct)
    {
        var result = await HostProcess.RunAsync(new HostProcessRequest("tar", ["-xjf", archivePath, "-C", destinationDir]), ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"tar -xjf exited with code {result.ExitCode}: {result.Error.Trim()}");
        }
    }

    private void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(error, "Could not delete sherpa-onnx directory {Path}.", path);
        }
    }

    private void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(error, "Could not delete sherpa-onnx file {Path}.", path);
        }
    }
}
