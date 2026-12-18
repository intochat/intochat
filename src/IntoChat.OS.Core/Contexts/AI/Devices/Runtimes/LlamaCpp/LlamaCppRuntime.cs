using System.ClientModel;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Threading.Channels;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenAI;

namespace IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;

internal sealed partial class LlamaCppRuntime : ILocalRuntime, IDisposable
{
    public const string DownloadHttpClientName = "devices.llama-cpp.download";
    public const string ProbeHttpClientName = "devices.llama-cpp.probe";
    private const int MaxDownloadRedirects = 5;

    private readonly Func<DevicesOptions> _optionsAccessor;
    private readonly LlamaCppProcessHost _processHost;
    private readonly IHardwareProbe _hardware;
    private readonly IEgress _egress;
    private readonly ILogger<LlamaCppRuntime> _logger;
    private readonly IReadOnlyDictionary<string, LlamaCppModelSpec> _catalog;
    private readonly Func<Hardware, LlamaCppBinaryPackage> _binarySelector;

    public LlamaCppRuntime(
        IOptionsMonitor<DevicesOptions> options,
        LlamaCppProcessHost processHost,
        IHardwareProbe hardware,
        IEgress egress,
        ILogger<LlamaCppRuntime> logger)
        : this(() => options.CurrentValue, processHost, hardware, egress, logger, LlamaCppModels.Catalog, LlamaCppModels.SelectBinaryPackage)
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    internal LlamaCppRuntime(
        DevicesOptions options,
        LlamaCppProcessHost processHost,
        IHardwareProbe hardware,
        IEgress egress,
        ILogger<LlamaCppRuntime> logger,
        IReadOnlyDictionary<string, LlamaCppModelSpec>? catalog = null,
        Func<Hardware, LlamaCppBinaryPackage>? binarySelector = null)
        : this(
            () => options,
            processHost,
            hardware,
            egress,
            logger,
            catalog ?? LlamaCppModels.Catalog,
            binarySelector ?? LlamaCppModels.SelectBinaryPackage)
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    private LlamaCppRuntime(
        Func<DevicesOptions> optionsAccessor,
        LlamaCppProcessHost processHost,
        IHardwareProbe hardware,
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

    internal bool IsBinaryReady => IsBinaryInstalled(_binarySelector(_hardware.Read()));

    internal bool IsModelReady(ModelId id)
        => IsBinaryReady && _catalog.TryGetValue(id.Value, out var spec) && IsModelInstalled(spec);

    internal VramFitReport EvaluateChatVramFit(int? contextWindowTokens = null)
        => ComputeVramFitReport(
            _hardware.Read(),
            contextWindowTokens ?? _optionsAccessor().LlamaCpp?.ContextWindowTokens ?? 16_384);

    internal static VramFitReport ComputeVramFitReport(Hardware hardware, int contextWindowTokens = 16_384)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        var verdict = LlamaCppVramFitCalculator.Evaluate(LlamaCppModels.Qwen25Coder14BUncensored, contextWindowTokens, hardware);
        var availableAfterReserve = Math.Max(0L, verdict.AvailableVramBytes - verdict.OsAndVoiceReserveBytes);
        var recommended = verdict.FitsPureVram
            ? KnownModels.Qwen25Coder14BUncensored.Id.Value
            : KnownModels.Qwen35.Id.Value;

        return new VramFitReport(
            TotalVramBytes: verdict.AvailableVramBytes,
            AvailableVramBytes: availableAfterReserve,
            RequiredBytes: verdict.TotalRequiredVramBytes,
            FitsPureVram: verdict.FitsPureVram,
            RecommendedChatModelId: recommended);
    }

    private string ModelDirectory
    {
        get
        {
            var configured = _optionsAccessor().LlamaCpp?.ModelDirectory;
            if (!string.IsNullOrWhiteSpace(configured))
            {
                return configured.Trim();
            }

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".intochat",
                "models",
                "llama-cpp");
        }
    }

    private string BinaryDirectory
    {
        get
        {
            var configured = _optionsAccessor().LlamaCpp?.BinaryDirectory;
            if (!string.IsNullOrWhiteSpace(configured))
            {
                return configured.Trim();
            }

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".intochat",
                "runtimes",
                "llama-cpp");
        }
    }

    public Task<RuntimeStatus> Probe(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new RuntimeStatus(
            Id,
            Reachable: true,
            Version: LlamaCppModels.ReleaseVersion,
            Endpoint: _processHost.ActiveEndpoint));
    }

    public async IAsyncEnumerable<ModelCard> Catalog([EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        foreach (var card in KnownModels.All)
        {
            ct.ThrowIfCancellationRequested();
            if (card.Provider == AiProvider.LlamaCpp && _catalog.ContainsKey(card.Id.Value))
            {
                yield return card;
            }
        }
    }

    public async IAsyncEnumerable<ModelCard> Installed([EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        if (!IsBinaryInstalled(_binarySelector(_hardware.Read())))
        {
            yield break;
        }

        foreach (var card in KnownModels.All)
        {
            ct.ThrowIfCancellationRequested();
            if (card.Provider == AiProvider.LlamaCpp
                && _catalog.TryGetValue(card.Id.Value, out var spec)
                && IsModelInstalled(spec))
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

        var hw = _hardware.Read();
        var binPkg = _binarySelector(hw);
        var needBinary = !IsBinaryInstalled(binPkg);
        var totalBytes = spec.TotalBytes + (needBinary ? binPkg.TotalBytes : 0L);

        Directory.CreateDirectory(ModelDirectory);
        Directory.CreateDirectory(BinaryDirectory);

        var channel = Channel.CreateUnbounded<InstallProgress>();
        var installTask = Task.Run(async () =>
        {
            long completedBytes = 0;
            try
            {
                channel.Writer.TryWrite(new InstallProgress(id, InstallState.Downloading, 0, 0, totalBytes));
                var client = _egress.Client(DownloadHttpClientName);

                if (needBinary)
                {
                    var binTargetDir = GetBinaryVersionDirectory(binPkg);
                    var binStaging = Path.Combine(BinaryDirectory, ".staging-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(binStaging);
                    try
                    {
                        var primaryFile = Path.Combine(binStaging, binPkg.PrimaryArchive.FileName);
                        completedBytes = await DownloadResumableAndVerifyAsync(
                            client,
                            binPkg.PrimaryArchive,
                            primaryFile,
                            completedBytes,
                            totalBytes,
                            bytes => channel.Writer.TryWrite(ProgressOf(id, InstallState.Downloading, bytes, totalBytes)),
                            ct).ConfigureAwait(false);

                        string? companionFile = null;
                        if (binPkg.CompanionArchive is { } companion)
                        {
                            companionFile = Path.Combine(binStaging, companion.FileName);
                            completedBytes = await DownloadResumableAndVerifyAsync(
                                client,
                                companion,
                                companionFile,
                                completedBytes,
                                totalBytes,
                                bytes => channel.Writer.TryWrite(ProgressOf(id, InstallState.Downloading, bytes, totalBytes)),
                                ct).ConfigureAwait(false);
                        }

                        var extractDir = Path.Combine(binStaging, "extract");
                        await LlamaCppProcessHost.ExtractArchiveAsync(primaryFile, extractDir, ct).ConfigureAwait(false);
                        if (companionFile is not null)
                        {
                            await LlamaCppProcessHost.ExtractArchiveAsync(companionFile, extractDir, ct).ConfigureAwait(false);
                        }

                        var exeFound = FindExecutable(extractDir, binPkg.ExecutableRelativePath);
                        if (exeFound is null)
                        {
                            channel.Writer.TryWrite(new InstallProgress(
                                id,
                                InstallState.Failed,
                                0,
                                completedBytes,
                                totalBytes,
                                $"llama.cpp archive did not contain '{binPkg.ExecutableRelativePath}'."));
                            return;
                        }

                        if (!OperatingSystem.IsWindows())
                        {
                            File.SetUnixFileMode(
                                exeFound,
                                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                        }

                        var extractedRoot = Path.GetDirectoryName(exeFound)!;
                        if (Directory.Exists(binTargetDir))
                        {
                            TryDeleteDirectory(binTargetDir);
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(binTargetDir)!);
                        Directory.Move(extractedRoot, binTargetDir);
                    }
                    finally
                    {
                        TryDeleteDirectory(binStaging);
                    }
                }

                var modelDir = GetModelFolder(spec);
                Directory.CreateDirectory(modelDir);

                var weightsFinal = Path.Combine(modelDir, spec.Weights.FileName);
                completedBytes = await EnsureAssetPresentAsync(
                    client,
                    spec.Weights,
                    weightsFinal,
                    completedBytes,
                    totalBytes,
                    bytes => channel.Writer.TryWrite(ProgressOf(id, InstallState.Downloading, bytes, totalBytes)),
                    () => channel.Writer.TryWrite(new InstallProgress(id, InstallState.Verifying, 99, completedBytes, totalBytes)),
                    ct).ConfigureAwait(false);

                if (spec.Mmproj is { } mmproj)
                {
                    var mmprojFinal = Path.Combine(modelDir, mmproj.FileName);
                    completedBytes = await EnsureAssetPresentAsync(
                        client,
                        mmproj,
                        mmprojFinal,
                        completedBytes,
                        totalBytes,
                        bytes => channel.Writer.TryWrite(ProgressOf(id, InstallState.Downloading, bytes, totalBytes)),
                        () => channel.Writer.TryWrite(new InstallProgress(id, InstallState.Verifying, 99, completedBytes, totalBytes)),
                        ct).ConfigureAwait(false);
                }

                channel.Writer.TryWrite(new InstallProgress(id, InstallState.Ready, 100, totalBytes, totalBytes));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Keep partial .part files on disk so a resumed Install continues via HTTP Range.
            }
            catch (Exception error)
            {
                _logger.LogWarning(error, "Failed installing {Model} for llama.cpp.", id.Value);
                channel.Writer.TryWrite(new InstallProgress(
                    id,
                    InstallState.Failed,
                    0,
                    completedBytes,
                    totalBytes,
                    $"Install failed: {error.Message}"));
            }
            finally
            {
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

    public async Task Remove(ModelId id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!_catalog.TryGetValue(id.Value, out var spec))
        {
            return;
        }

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

    private async Task<Uri> EnsureModelEndpointAsync(LlamaCppModelSpec spec, CancellationToken ct)
    {
        var hw = _hardware.Read();
        var binPkg = _binarySelector(hw);
        var exePath = ResolveInstalledBinaryPath(binPkg)
            ?? throw new InvalidOperationException($"llama-server is not installed. Install '{spec.Id.Value}' first.");

        var modelDir = GetModelFolder(spec);
        var weightsPath = Path.Combine(modelDir, spec.Weights.FileName);
        if (!File.Exists(weightsPath))
        {
            throw new InvalidOperationException($"GGUF weights for '{spec.Id.Value}' are not installed.");
        }

        var mmprojPath = spec.Mmproj is { } mm ? Path.Combine(modelDir, mm.FileName) : null;
        var ctxTokens = KnownModels.Find(spec.Id.Value)?.ContextWindowTokens
            ?? _optionsAccessor().LlamaCpp?.ContextWindowTokens
            ?? 16_384;

        return await _processHost.EnsureRunningAsync(
            spec,
            weightsPath,
            mmprojPath,
            exePath,
            ctxTokens,
            hw,
            ct).ConfigureAwait(false);
    }

    private string GetModelFolder(LlamaCppModelSpec spec)
        => Path.Combine(ModelDirectory, spec.Id.Value);

    private string GetBinaryVersionDirectory(LlamaCppBinaryPackage pkg)
        => Path.Combine(BinaryDirectory, pkg.Version);

    private string? ResolveInstalledBinaryPath(LlamaCppBinaryPackage pkg)
    {
        var dir = GetBinaryVersionDirectory(pkg);
        return Directory.Exists(dir) ? FindExecutable(dir, pkg.ExecutableRelativePath) : null;
    }

    private bool IsBinaryInstalled(LlamaCppBinaryPackage pkg)
        => ResolveInstalledBinaryPath(pkg) is not null;

    private bool IsModelInstalled(LlamaCppModelSpec spec)
    {
        var dir = GetModelFolder(spec);
        var weights = Path.Combine(dir, spec.Weights.FileName);
        if (!File.Exists(weights) || new FileInfo(weights).Length != spec.Weights.Bytes)
        {
            return false;
        }

        if (spec.Mmproj is { } mmproj)
        {
            var mmPath = Path.Combine(dir, mmproj.FileName);
            if (!File.Exists(mmPath) || new FileInfo(mmPath).Length != mmproj.Bytes)
            {
                return false;
            }
        }

        return true;
    }

    private static string? FindExecutable(string rootDir, string fileName)
    {
        var direct = Path.Combine(rootDir, fileName);
        if (File.Exists(direct))
        {
            return direct;
        }

        return Directory.EnumerateFiles(rootDir, fileName, SearchOption.AllDirectories).FirstOrDefault();
    }

    private static async Task<long> EnsureAssetPresentAsync(
        HttpClient client,
        LlamaCppAssetFile asset,
        string finalPath,
        long baseBytes,
        long totalBytes,
        Action<long> reportDownload,
        Action reportVerifying,
        CancellationToken ct)
    {
        if (File.Exists(finalPath) && new FileInfo(finalPath).Length == asset.Bytes)
        {
            reportVerifying();
            var existingSha = await ComputeSha256Async(finalPath, ct).ConfigureAwait(false);
            if (string.Equals(existingSha, asset.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                var updated = baseBytes + asset.Bytes;
                reportDownload(updated);
                return updated;
            }

            File.Delete(finalPath);
        }

        var partPath = finalPath + ".part";
        var afterDownload = await DownloadResumableAndVerifyAsync(
            client,
            asset,
            partPath,
            baseBytes,
            totalBytes,
            reportDownload,
            ct,
            reportVerifying).ConfigureAwait(false);

        File.Move(partPath, finalPath, overwrite: true);
        return afterDownload;
    }

    private static async Task<long> DownloadResumableAndVerifyAsync(
        HttpClient client,
        LlamaCppAssetFile asset,
        string destinationPath,
        long baseBytes,
        long totalBytes,
        Action<long> reportDownload,
        CancellationToken ct,
        Action? reportVerifying = null)
    {
        long existingOffset = 0;
        if (File.Exists(destinationPath))
        {
            var len = new FileInfo(destinationPath).Length;
            if (len > asset.Bytes)
            {
                File.Delete(destinationPath);
            }
            else
            {
                existingOffset = len;
            }
        }

        if (existingOffset < asset.Bytes)
        {
            using var response = await SendWithRedirectsAsync(client, asset.Url, existingOffset, ct).ConfigureAwait(false);
            if (existingOffset > 0 && response.StatusCode == HttpStatusCode.OK)
            {
                // Server ignored Range header; restart cleanly from byte 0.
                existingOffset = 0;
            }
            else if (response.StatusCode != HttpStatusCode.PartialContent)
            {
                response.EnsureSuccessStatusCode();
            }

            var mode = existingOffset > 0 ? FileMode.Append : FileMode.Create;
            await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var target = new FileStream(destinationPath, mode, FileAccess.Write, FileShare.None, 262_144, useAsync: true);

            var buffer = new byte[262_144];
            var reportStride = Math.Min(4_194_304L, Math.Max(1L, totalBytes / 50));
            long written = existingOffset;
            long lastReported = existingOffset;
            if (written > 0)
            {
                reportDownload(baseBytes + written);
            }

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
                    reportDownload(baseBytes + written);
                }
            }

            if (written > lastReported)
            {
                reportDownload(baseBytes + written);
            }
        }
        else
        {
            reportDownload(baseBytes + asset.Bytes);
        }

        reportVerifying?.Invoke();
        var actualSha = await ComputeSha256Async(destinationPath, ct).ConfigureAwait(false);
        if (!string.Equals(actualSha, asset.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            TryDeleteStaticFile(destinationPath);
            throw new InvalidOperationException(
                $"Checksum mismatch for '{asset.FileName}' (expected {asset.Sha256}, got {actualSha}).");
        }

        return baseBytes + asset.Bytes;
    }

    private static InstallProgress ProgressOf(ModelId id, InstallState state, long bytes, long totalBytes)
    {
        var pct = totalBytes > 0 ? Math.Clamp(bytes * 100.0 / totalBytes, 0.0, 99.0) : 0.0;
        return new InstallProgress(id, state, pct, bytes, totalBytes);
    }

    private static async Task<HttpResponseMessage> SendWithRedirectsAsync(
        HttpClient client,
        Uri initialUrl,
        long rangeOffset,
        CancellationToken ct)
    {
        var current = initialUrl;
        for (var hop = 0; ; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            if (rangeOffset > 0)
            {
                request.Headers.Range = new RangeHeaderValue(rangeOffset, null);
            }

            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!Egress.IsRedirect(response.StatusCode))
            {
                return response;
            }

            Uri? next;
            try
            {
                if (hop >= MaxDownloadRedirects)
                {
                    throw new HttpRequestException($"More than {MaxDownloadRedirects} redirects while downloading '{initialUrl}'.");
                }

                next = Egress.RedirectTarget(current, response)
                    ?? throw new HttpRequestException($"Redirect from '{current.Host}' named no Location header.");
                if (next.Scheme != Uri.UriSchemeHttps && next.Scheme != initialUrl.Scheme)
                {
                    throw new HttpRequestException($"Refusing insecure redirect from '{current}' to '{next}'.");
                }
            }
            finally
            {
                response.Dispose();
            }

            current = next;
        }
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 262_144, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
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
            _logger.LogDebug(error, "Could not delete llama.cpp directory {Path}.", path);
        }
    }

    private static void TryDeleteStaticFile(string path, ILogger? logger = null)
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
            if (logger is not null) { Warn_deleting_mismatched_llama_cpp_file(logger, error, path); }
        }
    }

    private sealed partial class LazyLlamaCppChatClient(string modelId, Func<CancellationToken, Task<Uri>> ensureEndpoint) : IChatClient
    {
        private static readonly TimeSpan InferenceNetworkTimeout = TimeSpan.FromMinutes(15);
        private readonly ChatClientMetadata _metadata = new("llama-cpp", defaultModelId: modelId);

        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var inner = await ResolveClientAsync(cancellationToken).ConfigureAwait(false);
            return await inner.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var inner = await ResolveClientAsync(cancellationToken).ConfigureAwait(false);
            await foreach (var update in inner.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
            {
                yield return update;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
        {
            ArgumentNullException.ThrowIfNull(serviceType);
            if (serviceKey is not null)
            {
                return null;
            }

            if (serviceType == typeof(ChatClientMetadata))
            {
                return _metadata;
            }

            return serviceType.IsInstanceOfType(this) ? this : null;
        }

        public void Dispose() { }

        private async Task<IChatClient> ResolveClientAsync(CancellationToken ct)
        {
            var endpoint = await ensureEndpoint(ct).ConfigureAwait(false);
            var clientOptions = new OpenAIClientOptions
            {
                Endpoint = endpoint,
                NetworkTimeout = InferenceNetworkTimeout,
            };
            return new OpenAIClient(new ApiKeyCredential("local"), clientOptions)
                .GetChatClient(modelId)
                .AsIChatClient();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "deleting mismatched llama.cpp file '{path}'")]
    private static partial void Warn_deleting_mismatched_llama_cpp_file(ILogger logger, Exception exception, string path);
}
