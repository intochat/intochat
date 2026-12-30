using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.Updates;
using Velopack;
using Velopack.Sources;

namespace IntoChat.OS.Supervisor.Updates;

public interface IUpdateHostCallbacks
{
    Task DrainChildrenAsync();

    void RequestHostExit();
}

public sealed class VelopackAppUpdater : IAsyncDisposable
{
    public const string FeedUrlEnvironmentVariable = "INTOCHAT_UPDATE_FEED_URL";
    public const string ReleaseChannelEnvironmentVariable = "INTOCHAT_CHANNEL";
    public const string CheckDelayMsEnvironmentVariable = "INTOCHAT_UPDATE_CHECK_DELAY_MS";
    public const string CheckIntervalMsEnvironmentVariable = "INTOCHAT_UPDATE_CHECK_INTERVAL_MS";
    public const string UpdaterUrlEnvironmentVariable = "INTOCHAT_UPDATER_URL";
    public const string UpdaterTokenEnvironmentVariable = "INTOCHAT_UPDATER_TOKEN";
    public const string UpdaterTokenHeaderName = "X-IntoChat-Updater-Token";
    public const string DefaultGitHubRepoUrl = "https://github.com/intochat/intochat";

    private readonly TimeProvider _clock;
    private readonly IUpdateHostCallbacks? _hostCallbacks;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SemaphoreSlim _ipcConcurrency = new(8, 8);
    private readonly UpdateManager? _manager;
    private UpdateInfo? _pendingUpdate;
    private AppUpdateStatus _status;
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private HttpListener? _ipcListener;
    private Task? _ipcTask;
    private string? _ipcToken;
    private bool _applyInvoked;

    public VelopackAppUpdater(
        TimeProvider? clock = null,
        IUpdateHostCallbacks? hostCallbacks = null,
        string? feedUrlOverride = null,
        string? releaseChannel = null,
        string? explicitRidChannel = null,
        bool createManager = true)
    {
        _clock = clock ?? TimeProvider.System;
        _hostCallbacks = hostCallbacks;

        var channel = string.IsNullOrWhiteSpace(releaseChannel)
            ? (Environment.GetEnvironmentVariable(ReleaseChannelEnvironmentVariable) ?? "stable")
            : releaseChannel.Trim();
        var ridChannel = string.IsNullOrWhiteSpace(explicitRidChannel)
            ? ResolveRidChannel()
            : explicitRidChannel.Trim();
        var feedUrl = feedUrlOverride ?? Environment.GetEnvironmentVariable(FeedUrlEnvironmentVariable);

        if (createManager)
        {
            try
            {
                var source = ResolveUpdateSource(feedUrl, channel);
                _manager = new UpdateManager(source, new UpdateOptions { ExplicitChannel = ridChannel });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _manager = null;
                _status = new AppUpdateStatus(
                    AppUpdatePhase.NotInstalled,
                    ResolveAssemblyVersion(),
                    AutoUpdatesEnabled: true,
                    Error: ex.Message);
                return;
            }
        }

        var isInstalled = _manager?.IsInstalled == true;
        var currentVersion = ResolveCurrentVersion(_manager);
        _status = new AppUpdateStatus(
            isInstalled ? AppUpdatePhase.Idle : AppUpdatePhase.NotInstalled,
            currentVersion,
            AutoUpdatesEnabled: true);
    }

    public AppUpdateStatus CurrentStatus => Volatile.Read(ref _status);

    private void SetStatus(AppUpdateStatus status) => Volatile.Write(ref _status, status);

    public string? IpcBaseUrl { get; private set; }

    public string? IpcToken => _ipcToken;

    public static string ResolveRidChannel()
    {
        if (OperatingSystem.IsWindows())
        {
            return RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "win-arm64" : "win-x64";
        }

        if (OperatingSystem.IsMacOS())
        {
            return RuntimeInformation.OSArchitecture == Architecture.X64 ? "osx-x64" : "osx-arm64";
        }

        return RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "linux-arm64" : "linux-x64";
    }

    public static IUpdateSource ResolveUpdateSource(string? feedUrlOverride, string releaseChannel = "stable")
    {
        if (!string.IsNullOrWhiteSpace(feedUrlOverride))
        {
            return new SimpleWebSource(feedUrlOverride.Trim());
        }

        var prerelease = !string.Equals(releaseChannel.Trim(), "stable", StringComparison.OrdinalIgnoreCase);
        return new GithubSource(DefaultGitHubRepoUrl, accessToken: null, prerelease: prerelease);
    }

    public static string ResolveCurrentVersion(UpdateManager? manager = null)
    {
        if (manager is { IsInstalled: true, CurrentVersion: { } v })
        {
            return v.ToString();
        }

        return ResolveAssemblyVersion();
    }

    public static string ResolveAssemblyVersion()
    {
        var info = typeof(VelopackAppUpdater).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plus = info.IndexOf('+', StringComparison.Ordinal);
            return plus > 0 ? info[..plus] : info;
        }

        return typeof(VelopackAppUpdater).Assembly.GetName().Version?.ToString(3) ?? "0.0.0-dev";
    }

    public void StartBackgroundLoop()
    {
        if (_loopCts is not null)
        {
            return;
        }

        _loopCts = new CancellationTokenSource();
        var ct = _loopCts.Token;
        _loopTask = Task.Run(() => RunBackgroundLoopAsync(ct), CancellationToken.None);
    }

    public (string Url, string Token) StartLoopbackIpcServer(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        if (_ipcListener is not null && IpcBaseUrl is not null && _ipcToken is not null)
        {
            return (IpcBaseUrl, _ipcToken);
        }

        _ipcToken = token;
        HttpListener? listener = null;
        string? boundPrefix = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var port = FindFreeLoopbackPort();
            var candidate = $"http://127.0.0.1:{port}/";
            var trial = new HttpListener();
            trial.Prefixes.Add(candidate);
            try
            {
                trial.Start();
                listener = trial;
                boundPrefix = candidate;
                break;
            }
            catch (HttpListenerException) when (attempt < 2)
            {
                trial.Close();
            }
        }

        if (listener is null || boundPrefix is null)
        {
            throw new InvalidOperationException("Failed to bind loopback IPC listener for VelopackAppUpdater.");
        }

        _ipcListener = listener;
        IpcBaseUrl = boundPrefix.TrimEnd('/');
        _ipcTask = Task.Run(() => RunIpcLoopAsync(listener), CancellationToken.None);
        return (IpcBaseUrl, _ipcToken);
    }

    public async Task<AppUpdateStatus> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_manager is not { IsInstalled: true })
            {
                _status = _status with { Phase = AppUpdatePhase.NotInstalled, LastCheckedUtc = _clock.GetUtcNow() };
                return _status;
            }

            if (_status.Phase == AppUpdatePhase.ReadyToApply && _pendingUpdate is not null)
            {
                return _status;
            }

            _status = _status with { Phase = AppUpdatePhase.Checking, Error = null, LastCheckedUtc = _clock.GetUtcNow() };
            var update = await _manager.CheckForUpdatesAsync().ConfigureAwait(false);
            if (update is null)
            {
                _pendingUpdate = null;
                _status = _status with
                {
                    Phase = AppUpdatePhase.UpToDate,
                    AvailableVersion = null,
                    DownloadProgress = 0,
                    ApplyOnExitArmed = false,
                    LastCheckedUtc = _clock.GetUtcNow(),
                    Error = null,
                };
                return _status;
            }

            var targetVersion = update.TargetFullRelease.Version.ToString();
            _status = _status with
            {
                Phase = AppUpdatePhase.Downloading,
                AvailableVersion = targetVersion,
                DownloadProgress = 0,
                Error = null,
            };

            await _manager.DownloadUpdatesAsync(
                update,
                progress => _status = _status with { DownloadProgress = Math.Clamp(progress, 0, 100) },
                ct).ConfigureAwait(false);

            _pendingUpdate = update;
            _status = _status with
            {
                Phase = AppUpdatePhase.ReadyToApply,
                AvailableVersion = targetVersion,
                DownloadProgress = 100,
                ApplyOnExitArmed = true,
                LastCheckedUtc = _clock.GetUtcNow(),
                Error = null,
            };
            return _status;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _status = _status with
            {
                Phase = AppUpdatePhase.Error,
                Error = ex.Message,
                LastCheckedUtc = _clock.GetUtcNow(),
            };
            return _status;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<AppUpdateStatus> ApplyUpdateAsync(bool restart = true, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_manager is not { IsInstalled: true } || _pendingUpdate is not { } pending)
            {
                return _status;
            }

            if (_applyInvoked)
            {
                return _status;
            }

            _applyInvoked = true;
            SetStatus(CurrentStatus with { Phase = AppUpdatePhase.Applying, Error = null });

            try
            {
                if (_hostCallbacks is not null)
                {
                    await _hostCallbacks.DrainChildrenAsync().ConfigureAwait(false);
                }

                _manager.WaitExitThenApplyUpdates(pending.TargetFullRelease, silent: true, restart: restart);
                if (restart)
                {
                    _hostCallbacks?.RequestHostExit();
                }

                return CurrentStatus;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _applyInvoked = false;
                var failed = CurrentStatus with
                {
                    Phase = AppUpdatePhase.Error,
                    Error = ex.Message,
                    LastCheckedUtc = _clock.GetUtcNow(),
                };
                SetStatus(failed);
                Console.Error.WriteLine($"[VelopackAppUpdater] ApplyUpdateAsync failed: {ex.Message}");
                return failed;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public AppUpdateStatus SetAutoUpdates(bool enabled)
    {
        var updated = CurrentStatus with { AutoUpdatesEnabled = enabled };
        SetStatus(updated);
        return updated;
    }

    public void ArmApplyOnExitIfReady()
    {
        if (_applyInvoked || !_status.ApplyOnExitArmed || _manager is not { IsInstalled: true } || _pendingUpdate is not { } pending)
        {
            return;
        }

        _applyInvoked = true;
        _manager.WaitExitThenApplyUpdates(pending.TargetFullRelease, silent: true, restart: false);
    }

    private async Task RunBackgroundLoopAsync(CancellationToken ct)
    {
        var initialDelayMs = ParsePositiveInt(Environment.GetEnvironmentVariable(CheckDelayMsEnvironmentVariable), 15_000);
        var intervalMs = ParsePositiveInt(Environment.GetEnvironmentVariable(CheckIntervalMsEnvironmentVariable), 4 * 60 * 60 * 1000);

        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(initialDelayMs), _clock, ct).ConfigureAwait(false);
            while (!ct.IsCancellationRequested)
            {
                if (_status.AutoUpdatesEnabled && _manager is { IsInstalled: true })
                {
                    _ = await CheckForUpdatesAsync(ct).ConfigureAwait(false);
                }

                await Task.Delay(TimeSpan.FromMilliseconds(intervalMs), _clock, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RunIpcLoopAsync(HttpListener listener)
    {
        while (listener.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                break;
            }

            _ = Task.Run(() => HandleIpcRequestAsync(ctx), CancellationToken.None);
        }
    }

    private async Task HandleIpcRequestAsync(HttpListenerContext ctx)
    {
        var entered = false;
        try
        {
            await _ipcConcurrency.WaitAsync().ConfigureAwait(false);
            entered = true;

            var token = ctx.Request.Headers[UpdaterTokenHeaderName];
            if (!IsValidIpcToken(token, _ipcToken))
            {
                ctx.Response.StatusCode = 401;
                ctx.Response.Close();
                return;
            }

            var path = ctx.Request.Url?.AbsolutePath ?? string.Empty;
            var method = ctx.Request.HttpMethod;

            AppUpdateStatus result;
            if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase) && path == "/status")
            {
                result = CurrentStatus;
            }
            else if (string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase) && path == "/check")
            {
                result = await CheckForUpdatesAsync().ConfigureAwait(false);
            }
            else if (string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase) && path == "/apply")
            {
                var req = await ReadJsonAsync(ctx.Request.InputStream, AppUpdateJsonContext.Default.ApplyUpdateRequest).ConfigureAwait(false);
                var restart = req?.Restart ?? true;
                result = CurrentStatus with { Phase = AppUpdatePhase.Applying };
                await WriteJsonAsync(ctx.Response, result).ConfigureAwait(false);
                _ = Task.Run(() => ApplyUpdateAsync(restart), CancellationToken.None);
                return;
            }
            else if (string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase) && path == "/auto-updates")
            {
                var req = await ReadJsonAsync(ctx.Request.InputStream, AppUpdateJsonContext.Default.SetAutoUpdatesRequest).ConfigureAwait(false);
                result = SetAutoUpdates(req?.Enabled ?? true);
            }
            else
            {
                ctx.Response.StatusCode = 404;
                ctx.Response.Close();
                return;
            }

            await WriteJsonAsync(ctx.Response, result).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.Error.WriteLine($"[VelopackAppUpdater] IPC request failed: {ex.Message}");
            try
            {
                ctx.Response.StatusCode = 500;
                ctx.Response.Close();
            }
            catch (ObjectDisposedException)
            {
            }
        }
        finally
        {
            if (entered)
            {
                _ipcConcurrency.Release();
            }
        }
    }

    internal static bool IsValidIpcToken(string? provided, string? expected)
    {
        if (string.IsNullOrEmpty(provided) || string.IsNullOrEmpty(expected))
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(provided),
            Encoding.UTF8.GetBytes(expected));
    }

    private static async Task<T?> ReadJsonAsync<T>(Stream stream, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        var body = await reader.ReadToEndAsync().ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(body))
        {
            return default;
        }

        return JsonSerializer.Deserialize(body, typeInfo);
    }

    private static async Task WriteJsonAsync(HttpListenerResponse response, AppUpdateStatus status)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(status, AppUpdateJsonContext.Default.AppUpdateStatus);
        response.StatusCode = 200;
        response.ContentType = "application/json; charset=utf-8";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        response.Close();
    }

    private static int ParsePositiveInt(string? raw, int fallback)
        => int.TryParse(raw, out var value) && value > 0 ? value : fallback;

    private static int FindFreeLoopbackPort()
    {
        using var socket = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        var port = ((IPEndPoint)socket.LocalEndpoint).Port;
        socket.Stop();
        return port;
    }

    public async ValueTask DisposeAsync()
    {
        if (_loopCts is not null)
        {
            await _loopCts.CancelAsync().ConfigureAwait(false);
            if (_loopTask is not null)
            {
                try { await _loopTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
            }
            _loopCts.Dispose();
            _loopCts = null;
        }

        if (_ipcListener is not null)
        {
            try { _ipcListener.Stop(); _ipcListener.Close(); } catch (ObjectDisposedException) { }
            if (_ipcTask is not null)
            {
                try { await _ipcTask.ConfigureAwait(false); } catch (Exception) { }
            }
            _ipcListener = null;
        }

        _ipcConcurrency.Dispose();
        _gate.Dispose();
    }
}
