using System.Text.RegularExpressions;
using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Host.Webhooks;

// A cloudflared tunnel in front of the hooks listener, and nothing else. A quick tunnel gets a new *.trycloudflare.com URL on
// every start, read from cloudflared's log and published through PublicIngress, so connections register their hooks again. A
// named tunnel (the recommended setting) has a fixed hostname, PublicBaseUrl; its token reaches cloudflared in the child's
// environment, never on its command line. The child restarts with a growing pause when it exits.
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

    // The tunnel this kernel would run when its switch is on. An explicit "quick" or "named" is honoured on any kernel (whoever
    // configured it asked for it); otherwise only a local kernel runs one, named when a token is set.
    public static TunnelMode ModeOf(WebhookOptions options, bool local)
        => Setting(options) switch
        {
            "off" => TunnelMode.Off,
            "quick" => TunnelMode.Quick,
            "named" => TunnelMode.Named,
            _ when !local => TunnelMode.Off,
            _ => string.IsNullOrWhiteSpace(options.TunnelToken) ? TunnelMode.Quick : TunnelMode.Named,
        };

    // What configuration fixes the switch to, or null when the person decides (unset, or a value this kernel does not know).
    public static bool? ManagedSwitch(WebhookOptions options)
        => Setting(options) switch
        {
            "off" => false,
            "on" or "named" or "quick" => true,
            _ => null,
        };

    // A value other than on, named, quick or off (such as the retired "auto") is reported and read as unset: the default applies.
    public static string? UnknownSetting(WebhookOptions options)
        => options.Tunnel is { } raw && !string.IsNullOrWhiteSpace(raw) && Setting(options) is null ? raw.Trim() : null;

    private static string? Setting(WebhookOptions options)
    {
        var value = options.Tunnel?.Trim().ToLowerInvariant();
        return value is "on" or "named" or "quick" or "off" ? value : null;
    }

    // The arguments for one run; the token is passed separately as TUNNEL_TOKEN.
    public static IReadOnlyList<string> ArgumentsFor(TunnelMode mode, int port)
        => mode == TunnelMode.Named
            ? ["tunnel", "--no-autoupdate", "run"]
            : ["tunnel", "--no-autoupdate", "--url", $"http://127.0.0.1:{port}"];

    // The quick tunnel's URL in one log line, or null.
    public static Uri? QuickUrlIn(string line) => QuickUrl().Match(line) is { Success: true } match ? new Uri(match.Value) : null;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        var mode = ModeOf(settings, local: true);
        int port;
        try
        {
            // Nothing is downloaded or opened until a connection wants hooks and the owner turned the tunnel on.
            await ingress.Demanded.WaitAsync(stoppingToken).ConfigureAwait(false);
            await tunnelSwitch.WhenOnAsync(stoppingToken).ConfigureAwait(false);
            port = await listener.EnsureStartedAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { return; }

        if (mode == TunnelMode.Named && (settings.ListenPort <= 0 || PublicIngress.Parse(settings.PublicBaseUrl) is null))
        {
            logger.LogError("A named tunnel needs {Section}:ListenPort (the port its public hostname points at) and {Section}:PublicBaseUrl; it is not started.",
                WebhookOptions.Section, WebhookOptions.Section);
            return;
        }

        // A cloudflared a hard-killed kernel left behind still tunnels to a port that is no longer the hooks listener's: it goes first.
        var pidFile = CloudflaredPidFile.In(binary.Folder);
        if (CloudflaredPidFile.KillStale(pidFile, logger)) { logger.LogWarning("Killed a cloudflared left running by an earlier kernel."); }

        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await tunnelSwitch.WhenOnAsync(stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }

            // Turning the switch off closes the running tunnel at once.
            using var run = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            void Turned(bool on) { if (!on) { run.Cancel(); } }
            tunnelSwitch.Changed += Turned;
            try
            {
                var executable = await binary.AcquireAsync(run.Token).ConfigureAwait(false);
                var started = _clock.GetUtcNow();
                var request = new HostProcessRequest(executable, ArgumentsFor(mode, port))
                {
                    KeepOutput = false,
                    // It dies with this kernel (a kill-on-close job on Windows); elsewhere the pid record clears a survivor next start.
                    KillWithParent = true,
                    OnStarted = (id, startedAt) => CloudflaredPidFile.Record(pidFile, id, startedAt),
                    Environment = mode == TunnelMode.Named
                        ? new Dictionary<string, string>(StringComparer.Ordinal) { ["TUNNEL_TOKEN"] = settings.TunnelToken! }
                        : null,
                    OnErrorLine = line => Observe(mode, line),
                    OnOutputLine = line => Observe(mode, line),
                };
                logger.LogInformation("Starting a {Mode} cloudflared tunnel to the hooks listener on 127.0.0.1:{Port}.", mode, port);
                var result = await HostProcess.RunAsync(request, run.Token).ConfigureAwait(false);
                logger.LogWarning("cloudflared exited with {ExitCode}.", result.ExitCode);
                failures = _clock.GetUtcNow() - started > LongestPause ? 0 : failures + 1;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (OperationCanceledException)
            {
                logger.LogInformation("The owner turned the webhooks tunnel off; it is closed.");
                failures = 0;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogWarning(error, "The cloudflared tunnel could not run.");
                failures++;
            }
            finally
            {
                tunnelSwitch.Changed -= Turned;
                CloudflaredPidFile.Clear(pidFile, logger);
            }

            if (mode == TunnelMode.Quick) { ingress.Publish(null); }
            if (!tunnelSwitch.IsOn) { continue; }
            try { await Task.Delay(PauseAfter(failures), _clock, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }

        if (mode == TunnelMode.Quick) { ingress.Publish(null); }
    }

    private void Observe(TunnelMode mode, string line)
    {
        if (mode == TunnelMode.Quick && QuickUrlIn(line) is { } url)
        {
            logger.LogInformation("The quick tunnel is at {Url}.", url);
            ingress.Publish(url);
        }
    }

    [GeneratedRegex(@"https://[a-z0-9-]+\.trycloudflare\.com", RegexOptions.CultureInvariant)]
    private static partial Regex QuickUrl();
}
