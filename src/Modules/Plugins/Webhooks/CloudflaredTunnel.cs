using System.Text.RegularExpressions;
using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Host.Webhooks;

public sealed partial class CloudflaredTunnel(
    IOptions<WebhookOptions> options,
    HooksListener listener,
    CloudflaredBinary binary,
    PublicIngress ingress,
    TunnelSwitch tunnelSwitch,
    ILogger<CloudflaredTunnel> logger,
    TimeProvider? clock = null) : BackgroundService
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private static readonly TimeSpan FirstPause = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LongestPause = TimeSpan.FromMinutes(5);

    public static TimeSpan PauseAfter(int failures)
        => TimeSpan.FromTicks(Math.Min(LongestPause.Ticks, FirstPause.Ticks << Math.Min(failures, 16)));

    public static TunnelMode ModeOf(WebhookOptions options, bool local)
        => Setting(options) switch
        {
            "off" => TunnelMode.Off,
            "quick" => TunnelMode.Quick,
            "named" => TunnelMode.Named,
            _ when !local => TunnelMode.Off,
            _ => string.IsNullOrWhiteSpace(options.TunnelToken) ? TunnelMode.Quick : TunnelMode.Named,
        };

    public static bool? ManagedSwitch(WebhookOptions options)
        => Setting(options) switch
        {
            "off" => false,
            "on" or "named" or "quick" => true,
            _ => null,
        };

    public static string? UnknownSetting(WebhookOptions options)
        => options.Tunnel is { } raw && !string.IsNullOrWhiteSpace(raw) && Setting(options) is null ? raw.Trim() : null;

    public static IReadOnlyList<string> ArgumentsFor(TunnelMode mode, int port)
        => mode == TunnelMode.Named
            ? ["tunnel", "--no-autoupdate", "run"]
            : ["tunnel", "--no-autoupdate", "--url", $"http://127.0.0.1:{port}"];

    public static Uri? QuickUrlIn(string line) => QuickUrl().Match(line) is { Success: true } match ? new Uri(match.Value) : null;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        var mode = ModeOf(settings, local: true);
        if (await WaitStartPortAsync(stoppingToken).ConfigureAwait(false) is not { } port) { return; }
        if (mode == TunnelMode.Named && (settings.ListenPort <= 0 || PublicIngress.Parse(settings.PublicBaseUrl) is null))
        {
            LogMissingNamedConfig(logger, WebhookOptions.Section);
            return;
        }
        var pidFile = CloudflaredPidFile.In(binary.Folder);
        if (CloudflaredPidFile.KillStale(pidFile, logger)) { LogKilledStale(logger); }
        await RunLoopAsync(settings, mode, port, pidFile, stoppingToken).ConfigureAwait(false);
        if (mode == TunnelMode.Quick) { ingress.Publish(null); }
    }

    private async Task<int?> WaitStartPortAsync(CancellationToken stoppingToken)
    {
        try
        {
            await ingress.Demanded.WaitAsync(stoppingToken).ConfigureAwait(false);
            await tunnelSwitch.WhenOnAsync(stoppingToken).ConfigureAwait(false);
            return await listener.EnsureStartedAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    private async Task RunLoopAsync(WebhookOptions settings, TunnelMode mode, int port, string pidFile, CancellationToken stoppingToken)
    {
        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await tunnelSwitch.WhenOnAsync(stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            failures = await RunOnceAsync(settings, mode, port, pidFile, failures, stoppingToken).ConfigureAwait(false);
            if (mode == TunnelMode.Quick) { ingress.Publish(null); }
            if (!tunnelSwitch.IsOn) { continue; }
            try { await Task.Delay(PauseAfter(failures), _clock, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task<int> RunOnceAsync(
        WebhookOptions settings,
        TunnelMode mode,
        int port,
        string pidFile,
        int failures,
        CancellationToken stoppingToken)
    {
        using var run = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        void Turned(bool on) { if (!on) { run.Cancel(); } }
        tunnelSwitch.Changed += Turned;
        try
        {
            var executable = await binary.AcquireAsync(run.Token).ConfigureAwait(false);
            var started = _clock.GetUtcNow();
            LogStartingTunnel(logger, mode, port);
            var result = await HostProcess.RunAsync(BuildProcessRequest(executable, settings, mode, port, pidFile), run.Token).ConfigureAwait(false);
            LogTunnelExited(logger, result.ExitCode);
            return _clock.GetUtcNow() - started > LongestPause ? 0 : failures + 1;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return failures; }
        catch (OperationCanceledException) { LogTunnelSwitchedOff(logger); return 0; }
        catch (Exception error) when (error is not OperationCanceledException) { LogTunnelError(logger, error); return failures + 1; }
        finally { tunnelSwitch.Changed -= Turned; CloudflaredPidFile.Clear(pidFile, logger); }
    }

    private HostProcessRequest BuildProcessRequest(string executable, WebhookOptions settings, TunnelMode mode, int port, string pidFile)
        => new(executable, ArgumentsFor(mode, port))
        {
            KeepOutput = false,
            KillWithParent = true,
            OnStarted = (id, startedAt) => CloudflaredPidFile.Record(pidFile, id, startedAt),
            Environment = mode == TunnelMode.Named
                ? new Dictionary<string, string>(StringComparer.Ordinal) { ["TUNNEL_TOKEN"] = settings.TunnelToken! }
                : null,
            OnErrorLine = line => Observe(mode, line),
            OnOutputLine = line => Observe(mode, line),
        };

    private static string? Setting(WebhookOptions options)
    {
        var value = options.Tunnel?.Trim().ToLowerInvariant();
        return value is "on" or "named" or "quick" or "off" ? value : null;
    }

    private void Observe(TunnelMode mode, string line)
    {
        if (mode == TunnelMode.Quick && QuickUrlIn(line) is { } url)
        {
            LogQuickUrl(logger, url);
            ingress.Publish(url);
        }
    }

    [GeneratedRegex(@"https://[a-z0-9-]+\.trycloudflare\.com", RegexOptions.CultureInvariant)]
    private static partial Regex QuickUrl();

    [LoggerMessage(Level = LogLevel.Error, Message = "A named tunnel needs {Section}:ListenPort and {Section}:PublicBaseUrl; it is not started.")]
    private static partial void LogMissingNamedConfig(ILogger logger, string section);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Killed a cloudflared left running by an earlier kernel.")]
    private static partial void LogKilledStale(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Starting a {Mode} cloudflared tunnel to the hooks listener on 127.0.0.1:{Port}.")]
    private static partial void LogStartingTunnel(ILogger logger, TunnelMode mode, int port);

    [LoggerMessage(Level = LogLevel.Warning, Message = "cloudflared exited with {ExitCode}.")]
    private static partial void LogTunnelExited(ILogger logger, int exitCode);

    [LoggerMessage(Level = LogLevel.Information, Message = "The owner turned the webhooks tunnel off; it is closed.")]
    private static partial void LogTunnelSwitchedOff(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The cloudflared tunnel could not run.")]
    private static partial void LogTunnelError(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Information, Message = "The quick tunnel is at {Url}.")]
    private static partial void LogQuickUrl(ILogger logger, Uri url);
}
