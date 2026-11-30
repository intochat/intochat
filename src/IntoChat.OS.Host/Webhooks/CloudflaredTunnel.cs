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
    ILogger<CloudflaredTunnel> logger) : BackgroundService
{
    private static readonly TimeSpan FirstPause = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LongestPause = TimeSpan.FromMinutes(5);

    public static TimeSpan PauseAfter(int failures)
        => TimeSpan.FromTicks(Math.Min(LongestPause.Ticks, FirstPause.Ticks << Math.Min(failures, 16)));

    // The tunnel this kernel runs, from the options and whether it is a local kernel.
    public static TunnelMode ModeOf(WebhookOptions options, bool local)
        => options.Tunnel?.Trim().ToLowerInvariant() switch
        {
            "off" => TunnelMode.Off,
            "quick" => TunnelMode.Quick,
            "named" => TunnelMode.Named,
            _ when !local => TunnelMode.Off,
            _ => string.IsNullOrWhiteSpace(options.TunnelToken) ? TunnelMode.Quick : TunnelMode.Named,
        };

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
            await ingress.Demanded.WaitAsync(stoppingToken).ConfigureAwait(false);
            port = await listener.EnsureStartedAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { return; }

        if (mode == TunnelMode.Named && (settings.ListenPort <= 0 || PublicIngress.Parse(settings.PublicBaseUrl) is null))
        {
            logger.LogError("A named tunnel needs {Section}:ListenPort (the port its public hostname points at) and {Section}:PublicBaseUrl; it is not started.",
                WebhookOptions.Section, WebhookOptions.Section);
            return;
        }

        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var executable = await binary.AcquireAsync(stoppingToken).ConfigureAwait(false);
                var started = DateTimeOffset.UtcNow;
                var request = new HostProcessRequest(executable, ArgumentsFor(mode, port))
                {
                    KeepOutput = false,
                    Environment = mode == TunnelMode.Named
                        ? new Dictionary<string, string>(StringComparer.Ordinal) { ["TUNNEL_TOKEN"] = settings.TunnelToken! }
                        : null,
                    OnErrorLine = line => Observe(mode, line),
                    OnOutputLine = line => Observe(mode, line),
                };
                logger.LogInformation("Starting a {Mode} cloudflared tunnel to the hooks listener on 127.0.0.1:{Port}.", mode, port);
                var result = await HostProcess.RunAsync(request, stoppingToken).ConfigureAwait(false);
                logger.LogWarning("cloudflared exited with {ExitCode}.", result.ExitCode);
                failures = DateTimeOffset.UtcNow - started > LongestPause ? 0 : failures + 1;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogWarning(error, "The cloudflared tunnel could not run.");
                failures++;
            }

            if (mode == TunnelMode.Quick) { ingress.Publish(null); }
            try { await Task.Delay(PauseAfter(failures), stoppingToken).ConfigureAwait(false); }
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
