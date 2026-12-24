using System.Net;
using System.Net.Sockets;
using IntoChat.Capabilities.Http;
using IntoChat.Host.Execution;
using IntoChat.Modules.AI.Models;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Devices.Runtimes.LlamaCpp;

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
            if (_runTask is { IsCompleted: false } && _activeModel == spec.Id && _activeEndpoint is { } running) { return running; }
            await StopCurrentLockedAsync().ConfigureAwait(false);
            return await StartServerLockedAsync(spec, weightsPath, mmprojPath, serverExecutablePath, contextWindowTokens, hardware, ct).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private async Task<Uri> StartServerLockedAsync(
        LlamaCppModelSpec spec,
        string weightsPath,
        string? mmprojPath,
        string serverExecutablePath,
        int contextWindowTokens,
        Hardware hardware,
        CancellationToken ct)
    {
        var port = AllocateLoopbackPort();
        var args = LlamaCppModels.BuildServerArguments(spec, weightsPath, mmprojPath, port, contextWindowTokens, hardware);
        var stderrTail = new Queue<string>(32);
        var stderrLock = new Lock();
        var request = BuildServerRequest(serverExecutablePath, args, line => RecordStderrLine(stderrTail, stderrLock, line));

        var runCts = new CancellationTokenSource();
        var runTask = Task.Run(() => HostProcess.RunAsync(request, runCts.Token), CancellationToken.None);
        var baseUri = new Uri($"http://127.0.0.1:{port}/v1", UriKind.Absolute);

        try { await WaitForHealthyAsync(runTask, new Uri($"http://127.0.0.1:{port}/health", UriKind.Absolute), stderrTail, stderrLock, ct).ConfigureAwait(false); }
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

    private static HostProcessRequest BuildServerRequest(string serverExecutablePath, string[] args, Action<string> captureLine)
        => new(serverExecutablePath, args)
        {
            WorkingDirectory = Path.GetDirectoryName(serverExecutablePath) ?? Environment.CurrentDirectory,
            KeepOutput = false,
            KillWithParent = true,
            Forward = ["CUDA*", "PATH", "LD_LIBRARY_PATH", "DYLD_LIBRARY_PATH"],
            OnErrorLine = captureLine,
            OnOutputLine = captureLine,
        };

    private static void RecordStderrLine(Queue<string> stderrTail, Lock stderrLock, string line)
    {
        if (string.IsNullOrWhiteSpace(line)) { return; }
        lock (stderrLock)
        {
            if (stderrTail.Count >= 32) { stderrTail.Dequeue(); }
            stderrTail.Enqueue(line);
        }
    }

    public override async Task StopIfModelAsync(ModelId id, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try { if (_activeModel == id) { await StopCurrentLockedAsync().ConfigureAwait(false); } }
        finally { _gate.Release(); }
    }

    public override void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) { return; }

        var cts = Interlocked.Exchange(ref _runCts, null);
        _runTask = null;
        _activeModel = null;
        Volatile.Write(ref _activeEndpoint, null);
        if (cts is not null)
        {
            try { cts.Cancel(); }
            finally { cts.Dispose(); }
        }

        _gate.Dispose();
    }

    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) { return; }

        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try { await StopCurrentLockedAsync().ConfigureAwait(false); }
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
            if (runTask.IsCompleted) { await ThrowEarlyExitAsync(runTask, stderrTail, stderrLock).ConfigureAwait(false); }
            if (await TryPollHealthOnceAsync(client, healthUri, ct, timeoutCts.Token).ConfigureAwait(false)) { return; }
            await Task.Delay(PollInterval, timeoutCts.Token).ConfigureAwait(false);
        }
    }

    private async Task<bool> TryPollHealthOnceAsync(HttpClient client, Uri healthUri, CancellationToken callerCt, CancellationToken timeoutCt)
    {
        try
        {
            using var response = await client.GetAsync(healthUri, timeoutCt).ConfigureAwait(false);
            return response.StatusCode == HttpStatusCode.OK;
        }
        catch (OperationCanceledException) when (callerCt.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            Warn_polling_llama_server_health_at(_logger, error, healthUri);
            return false;
        }
    }

    private static async Task ThrowEarlyExitAsync(Task<HostProcessResult> runTask, Queue<string> stderrTail, Lock stderrLock)
    {
        string logs;
        lock (stderrLock) { logs = string.Join(" | ", stderrTail); }

        string exitDetail = runTask.IsFaulted
            ? runTask.Exception?.GetBaseException().Message ?? "process failed"
            : $"code {(await runTask.ConfigureAwait(false)).ExitCode}";

        throw new InvalidOperationException($"llama-server exited early ({exitDetail})" + (logs.Length > 0 ? $": {logs}" : "."));
    }

    private async Task StopCurrentLockedAsync()
    {
        var cts = Interlocked.Exchange(ref _runCts, null);
        var task = Interlocked.Exchange(ref _runTask, null);
        _activeModel = null;
        Volatile.Write(ref _activeEndpoint, null);

        if (cts is not null && task is not null) { await StopRunAsync(cts, task).ConfigureAwait(false); }
        else { cts?.Dispose(); }
    }

    private async Task StopRunAsync(CancellationTokenSource cts, Task<HostProcessResult> task)
    {
        try
        {
            await cts.CancelAsync().ConfigureAwait(false);
            await task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (Exception error) when (error is OperationCanceledException or TimeoutException or IOException or InvalidOperationException or ObjectDisposedException) { Warn_stopping_managed_llama_server_HostPr(_logger, error); }
        finally { cts.Dispose(); }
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
