using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;

internal abstract partial class LlamaCppProcessHost : IDisposable
{
    public abstract Uri? ActiveEndpoint { get; }

    public abstract ModelId? ActiveModel { get; }

    public abstract Task<Uri> EnsureRunningAsync(
        LlamaCppModelSpec spec,
        string weightsPath,
        string? mmprojPath,
        string serverExecutablePath,
        int contextWindowTokens,
        Hardware hardware,
        CancellationToken ct);

    public abstract Task StopIfModelAsync(ModelId id, CancellationToken ct);

    public abstract void Dispose();

    internal static async Task ExtractArchiveAsync(string archivePath, string destinationDir, CancellationToken ct)
    {
        Directory.CreateDirectory(destinationDir);
        if (archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            await Task.Run(() => ZipFile.ExtractToDirectory(archivePath, destinationDir, overwriteFiles: true), ct).ConfigureAwait(false);
            return;
        }

        var result = await HostProcess.RunAsync(new HostProcessRequest("tar", ["-xzf", archivePath, "-C", destinationDir]), ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"tar -xzf exited with code {result.ExitCode}: {result.Error.Trim()}");
        }
    }
}

internal sealed partial class ManagedLlamaCppProcessHost : LlamaCppProcessHost
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    private readonly IEgress _egress;
    private readonly ILogger<ManagedLlamaCppProcessHost> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _runCts;
    private Task<HostProcessResult>? _runTask;
    private ModelId? _activeModel;
    private Uri? _activeEndpoint;
    private int _disposed;

    public ManagedLlamaCppProcessHost(IEgress egress, ILogger<ManagedLlamaCppProcessHost> logger)
    {
        ArgumentNullException.ThrowIfNull(egress);
        ArgumentNullException.ThrowIfNull(logger);
        _egress = egress;
        _logger = logger;
    }

    public override Uri? ActiveEndpoint => Volatile.Read(ref _activeEndpoint);

    public override ModelId? ActiveModel => _activeModel;

    public override async Task<Uri> EnsureRunningAsync(
        LlamaCppModelSpec spec,
        string weightsPath,
        string? mmprojPath,
        string serverExecutablePath,
        int contextWindowTokens,
        Hardware hardware,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(weightsPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(serverExecutablePath);
        ArgumentNullException.ThrowIfNull(hardware);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

            if (_runTask is { IsCompleted: false } && _activeModel == spec.Id && _activeEndpoint is { } running)
            {
                return running;
            }

            await StopCurrentLockedAsync().ConfigureAwait(false);

            var port = AllocateLoopbackPort();
            var args = LlamaCppModels.BuildServerArguments(spec, weightsPath, mmprojPath, port, contextWindowTokens, hardware);
            var stderrTail = new Queue<string>(32);
            var stderrLock = new Lock();

            void CaptureLine(string line)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    return;
                }

                lock (stderrLock)
                {
                    if (stderrTail.Count >= 32)
                    {
                        stderrTail.Dequeue();
                    }
                    stderrTail.Enqueue(line);
                }
            }

            var request = new HostProcessRequest(serverExecutablePath, args)
            {
                WorkingDirectory = Path.GetDirectoryName(serverExecutablePath) ?? Environment.CurrentDirectory,
                KeepOutput = false,
                KillWithParent = true,
                Forward = ["CUDA*", "PATH", "LD_LIBRARY_PATH", "DYLD_LIBRARY_PATH"],
                OnErrorLine = CaptureLine,
                OnOutputLine = CaptureLine,
            };

            var runCts = new CancellationTokenSource();
            var runTask = Task.Run(() => HostProcess.RunAsync(request, runCts.Token), CancellationToken.None);

            var baseUri = new Uri($"http://127.0.0.1:{port}/v1", UriKind.Absolute);
            var healthUri = new Uri($"http://127.0.0.1:{port}/health", UriKind.Absolute);

            try
            {
                await WaitForHealthyAsync(runTask, healthUri, stderrTail, stderrLock, ct).ConfigureAwait(false);
            }
            catch
            {
                await StopRunAsync(runCts, runTask).ConfigureAwait(false);
                throw;
            }

            _runCts = runCts;
            _runTask = runTask;
            _activeModel = spec.Id;
            Volatile.Write(ref _activeEndpoint, baseUri);
            return baseUri;
        }
        finally
        {
            _gate.Release();
        }
    }

    public override async Task StopIfModelAsync(ModelId id, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_activeModel == id)
            {
                await StopCurrentLockedAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public override void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _gate.Wait();
        try
        {
            StopCurrentLockedAsync().GetAwaiter().GetResult();
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }

    private async Task WaitForHealthyAsync(
        Task<HostProcessResult> runTask,
        Uri healthUri,
        Queue<string> stderrTail,
        Lock stderrLock,
        CancellationToken ct)
    {
        var client = _egress.Client(LlamaCppRuntime.ProbeHttpClientName);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(StartupTimeout);

        while (true)
        {
            timeoutCts.Token.ThrowIfCancellationRequested();

            if (runTask.IsCompleted)
            {
                string logs;
                lock (stderrLock)
                {
                    logs = string.Join(" | ", stderrTail);
                }

                var exitDetail = runTask.IsFaulted
                    ? runTask.Exception?.GetBaseException().Message ?? "process failed"
                    : $"code {runTask.GetAwaiter().GetResult().ExitCode}";
                throw new InvalidOperationException(
                    $"llama-server exited early ({exitDetail})" + (logs.Length > 0 ? $": {logs}" : "."));
            }

            try
            {
                using var response = await client.GetAsync(healthUri, timeoutCts.Token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    return;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error) when (error is HttpRequestException or TaskCanceledException or OperationCanceledException)
            {
                Warn_polling_llama_server_health_at(_logger, error, healthUri);
            }

            await Task.Delay(PollInterval, timeoutCts.Token).ConfigureAwait(false);
        }
    }

    private async Task StopCurrentLockedAsync()
    {
        var cts = _runCts;
        var task = _runTask;
        _runCts = null;
        _runTask = null;
        _activeModel = null;
        Volatile.Write(ref _activeEndpoint, null);

        if (cts is not null && task is not null)
        {
            await StopRunAsync(cts, task).ConfigureAwait(false);
        }
    }

    private async Task StopRunAsync(CancellationTokenSource cts, Task<HostProcessResult> task)
    {
        try
        {
            await cts.CancelAsync().ConfigureAwait(false);
            await task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            Warn_stopping_managed_llama_server_HostPr(_logger, error);
        }
        finally
        {
            cts.Dispose();
        }
    }

    private static int AllocateLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "polling llama-server health at {healthUri}")]
    private static partial void Warn_polling_llama_server_health_at(ILogger logger, Exception exception, Uri healthUri);
    [LoggerMessage(Level = LogLevel.Warning, Message = "stopping managed llama-server HostProcess")]
    private static partial void Warn_stopping_managed_llama_server_HostPr(ILogger logger, Exception exception);
}
