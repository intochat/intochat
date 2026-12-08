using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using IntoChat.OS.Host.Webhooks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Host;

// The isolated hooks listener is what a tunnel points at: it serves POST /hooks/{connector}/{hook} and nothing else, so a public
// URL can never reach the brain's edge. These facts run a real listener on loopback.
public sealed class HooksListenerFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task HooksListenerLoopbackRoutingAndTunnelSwitchPolicies()
    {
        await TheListenerServesOnlyTheHooksRouteOnLoopback();
        await ARepeatedProofHeaderIsRefusedAndAnOversizedBodyNeverReachesTheReceiver();
        await EachOutcomeAnswersItsStatus();
        TunnelModeAndManagedSwitchFollowOptionsAndTopology();
        AnUnknownTunnelSettingIsReportedAndTheDefaultApplies();
        AChoiceThatCannotBeWrittenLeavesTheSwitchAsItWas();
        TheTunnelSwitchIsOnByDefaultAndRemembersAPersonsChoice();
        ALocalKernelWithATunnelTokenRunsANamedTunnelThatNeverTakesTheTokenOnItsCommandLine();
        TheQuickTunnelUrlIsReadFromCloudflaredsLog();
        RestartsPauseLongerAfterEachFailureUpToFiveMinutes();
        APublicBaseUrlIsAnHttpsOrigin();
        ThePublicIngressAnnouncesOnlyRealChangesAndRemembersADemand();
    }

    private static async Task TheListenerServesOnlyTheHooksRouteOnLoopback()
    {
        var receiver = new RecordingReceiver("github", WebhookOutcome.Accepted);
        await using var services = new ServiceCollection().AddSingleton<IWebhookReceiver>(receiver).BuildServiceProvider();
        await using var listener = new HooksListener(services, Options.Create(new WebhookOptions()), NullLogger<HooksListener>.Instance);
        var port = await listener.EnsureStartedAsync(Ct);
        Assert.Equal(port, await listener.EnsureStartedAsync(Ct));
        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };

        Assert.Equal(HttpStatusCode.Accepted, (await PostAsync(client, "/hooks/github/0123456789abcdef", "application/json")).StatusCode);
        var delivery = Assert.Single(receiver.Deliveries);
        Assert.Equal(("github", "0123456789abcdef", "/hooks/github/0123456789abcdef"), (delivery.Connector, delivery.Hook, delivery.PathAndQuery));
        Assert.Equal("""{"a":1}""", Encoding.UTF8.GetString(delivery.Body));
        Assert.Equal("d-1", delivery.Header("X-GitHub-Delivery"));

        foreach (var path in new[] { "/", "/brains/local/neurons/call", "/hooks", "/hooks/github", "/hooks/linear/abc", "/hooks/github/a/b", "/hooks/github/..%2Fx" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(client, path, "application/json")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.GetAsync(new Uri("/hooks/github/abc", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await PostAsync(client, "/hooks/github/abc", "text/plain")).StatusCode);
        Assert.Single(receiver.Deliveries);
    }

    private static async Task ARepeatedProofHeaderIsRefusedAndAnOversizedBodyNeverReachesTheReceiver()
    {
        var receiver = new RecordingReceiver("github", WebhookOutcome.Accepted);
        await using var services = new ServiceCollection().AddSingleton<IWebhookReceiver>(receiver).BuildServiceProvider();
        await using var listener = new HooksListener(services, Options.Create(new WebhookOptions()), NullLogger<HooksListener>.Instance);
        var port = await listener.EnsureStartedAsync(Ct);
        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };

        // Two Authorization lines (HttpClient would join them into one, so the request is built directly).
        var twice = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        twice.Request.Method = "POST";
        twice.Request.Path = "/hooks/github/abc";
        twice.Request.ContentType = "application/json";
        twice.Request.Body = new MemoryStream("{}"u8.ToArray());
        twice.Request.Headers.Authorization = new Microsoft.Extensions.Primitives.StringValues(["Service a", "Service b"]);
        await WebhookEndpoint.HandleAsync(twice, [receiver], NullLogger.Instance);
        Assert.Equal(400, twice.Response.StatusCode);

        using var huge = new HttpRequestMessage(HttpMethod.Post, "/hooks/github/abc")
        {
            Content = new StringContent(new string('x', WebhookEndpoint.MaxBodyBytes + 1), Encoding.UTF8, "application/json"),
        };
        // The listener refuses as soon as the limit is passed and may close the connection before the upload finishes, so the
        // client sees either the 413 or a broken connection; either way nothing reaches the receiver.
        HttpStatusCode? status = null;
        try
        {
            using var response = await client.SendAsync(huge, Ct);
            status = response.StatusCode;
        }
        catch (HttpRequestException)
        {
            // The connection was closed mid-upload: the refusal arrived as a reset rather than a response.
        }

        Assert.True(status is null or HttpStatusCode.RequestEntityTooLarge, $"An oversized body was answered {status}.");
        Assert.Empty(receiver.Deliveries);
    }

    private static async Task EachOutcomeAnswersItsStatus()
    {
        (WebhookOutcome Outcome, HttpStatusCode Status)[] outcomes =
        [
            (WebhookOutcome.Duplicate, HttpStatusCode.OK), (WebhookOutcome.Ignored, HttpStatusCode.NoContent),
            (WebhookOutcome.Refused, HttpStatusCode.Unauthorized), (WebhookOutcome.Unknown, HttpStatusCode.NotFound),
            (WebhookOutcome.BadRequest, HttpStatusCode.BadRequest), (WebhookOutcome.Unavailable, HttpStatusCode.ServiceUnavailable),
        ];
        foreach (var (outcome, status) in outcomes)
        {
            await using var services = new ServiceCollection().AddSingleton<IWebhookReceiver>(new RecordingReceiver("linear", outcome)).BuildServiceProvider();
            await using var listener = new HooksListener(services, Options.Create(new WebhookOptions()), NullLogger<HooksListener>.Instance);
            using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{await listener.EnsureStartedAsync(Ct)}") };
            Assert.Equal(status, (await PostAsync(client, "/hooks/linear/abc", "application/json")).StatusCode);
        }
    }

    private static void TunnelModeAndManagedSwitchFollowOptionsAndTopology()
    {
        (string? Tunnel, bool Local, TunnelMode Mode)[] modes =
        [
            ("off", true, TunnelMode.Off), ("quick", true, TunnelMode.Quick), ("named", true, TunnelMode.Named),
            (null, true, TunnelMode.Quick), ("on", false, TunnelMode.Off), (null, false, TunnelMode.Off),
            ("quick", false, TunnelMode.Quick), ("named", false, TunnelMode.Named), ("auto", true, TunnelMode.Quick),
        ];
        foreach (var (tunnel, local, mode) in modes)
        {
            Assert.Equal(mode, CloudflaredTunnel.ModeOf(new WebhookOptions { Tunnel = tunnel }, local));
        }

        (string? Tunnel, bool? Managed)[] switches =
        [
            (null, null), ("", null), ("off", false), ("on", true), ("named", true), ("quick", true),
        ];
        foreach (var (tunnel, managed) in switches)
        {
            Assert.Equal(managed, CloudflaredTunnel.ManagedSwitch(new WebhookOptions { Tunnel = tunnel }));
        }
    }

    // An unknown value (such as the retired "auto") never stops the kernel: it is reported and the default applies.
    private static void AnUnknownTunnelSettingIsReportedAndTheDefaultApplies()
    {
        var legacy = new WebhookOptions { Tunnel = "auto" };

        Assert.Null(CloudflaredTunnel.ManagedSwitch(legacy));
        Assert.Equal("auto", CloudflaredTunnel.UnknownSetting(legacy));
        Assert.Null(CloudflaredTunnel.UnknownSetting(new WebhookOptions { Tunnel = "Named" }));
        Assert.Null(CloudflaredTunnel.UnknownSetting(new WebhookOptions()));
    }

    // The choice is written before the switch flips: a failed write leaves it as it was.
    private static void AChoiceThatCannotBeWrittenLeavesTheSwitchAsItWas()
    {
        var folder = Directory.CreateTempSubdirectory("tunnel-unwritable-");
        try
        {
            // The switch's file path is a folder, so writing it fails.
            var blocked = new TunnelSwitch(managed: null, folder.FullName);
            var seen = new List<bool>();
            blocked.Changed += seen.Add;

            Assert.ThrowsAny<Exception>(() => blocked.Set(false));

            Assert.True(blocked.IsOn);
            Assert.Empty(seen);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // The owner's decision: the tunnel is on by default; a person's choice to switch it off is remembered across restarts, and
    // configuration fixes it when it says so.
    private static void TheTunnelSwitchIsOnByDefaultAndRemembersAPersonsChoice()
    {
        var folder = Directory.CreateTempSubdirectory("tunnel-switch-");
        try
        {
            var file = Path.Combine(folder.FullName, "tunnel.json");
            var owners = new TunnelSwitch(managed: null, file);
            var seen = new List<bool>();
            owners.Changed += seen.Add;
            Assert.True(TunnelSwitch.DefaultOn);
            Assert.True(owners.IsOn);
            Assert.False(owners.IsManaged);

            owners.Set(false);
            owners.Set(false);
            Assert.False(owners.IsOn);
            Assert.Equal([false], seen);
            Assert.False(new TunnelSwitch(managed: null, file).IsOn);

            owners.Set(true);
            Assert.True(new TunnelSwitch(managed: null, file).IsOn);

            var fixedOff = new TunnelSwitch(managed: false, file);
            Assert.True(fixedOff.IsManaged);
            Assert.Throws<InvalidOperationException>(() => fixedOff.Set(true));
            Assert.True(new TunnelSwitch(managed: true, file).IsOn);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // Connecting GitHub or Linear demands hooks. With the switch switched off nothing is downloaded and no tunnel opens; turning it
    // back on is what fetches cloudflared, and only then.
    [Fact]
    public async Task CloudflaredBinaryPinningDemandRedirectsAndStaleProcessCleanup()
    {
        await ADemandWithTheSwitchOffDownloadsNothingAndOpensNoTunnel();
        EveryPlatformAssetIsPinnedToAPublishedSha256();
        await ACachedBinaryThatDoesNotMatchItsPinIsNotTrusted();
        await AStaleTunnelRecordedByAnEarlierKernelIsKilledAndAReusedIdIsNot();
        if (OperatingSystem.IsWindows())
        {
            await AChildStartedToDieWithItsParentJoinsTheKillOnCloseJob();
        }
        await TheDownloadFollowsOnlyAFewHttpsRedirectsAmongGitHubsHosts();
    }

    private static async Task ADemandWithTheSwitchOffDownloadsNothingAndOpensNoTunnel()
    {
        var folder = Directory.CreateTempSubdirectory("tunnel-demand-");
        var downloads = new DownloadRecorder();
        try
        {
            var options = Options.Create(new WebhookOptions());
            await using var services = new ServiceCollection().BuildServiceProvider();
            await using var listener = new HooksListener(services, options, NullLogger<HooksListener>.Instance);
            var ingress = new PublicIngress();
            var tunnelSwitch = new TunnelSwitch(managed: null, Path.Combine(folder.FullName, "tunnel.json"));
            tunnelSwitch.Set(false);
            using var tunnel = new CloudflaredTunnel(options, listener, new CloudflaredBinary(downloads, folder.FullName), ingress, tunnelSwitch,
                NullLogger<CloudflaredTunnel>.Instance);
            await tunnel.StartAsync(Ct);

            ingress.Demand();
            await Task.Delay(TimeSpan.FromMilliseconds(300), Ct);
            Assert.Equal(0, downloads.Requests);
            Assert.Null(ingress.BaseUrl);

            tunnelSwitch.Set(true);
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (downloads.Requests == 0 && DateTime.UtcNow < deadline) { await Task.Delay(50, Ct); }
            Assert.True(downloads.Requests > 0);
            Assert.All(downloads.Uris, uri => Assert.StartsWith($"https://github.com/cloudflare/cloudflared/releases/download/{CloudflaredBinary.Version}/", uri.AbsoluteUri, StringComparison.Ordinal));

            tunnelSwitch.Set(false);
            await tunnel.StopAsync(Ct);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static void ALocalKernelWithATunnelTokenRunsANamedTunnelThatNeverTakesTheTokenOnItsCommandLine()
    {
        var options = new WebhookOptions { TunnelToken = "named-tunnel-token-for-tests" };

        Assert.Equal(TunnelMode.Named, CloudflaredTunnel.ModeOf(options, local: true));
        Assert.DoesNotContain(options.TunnelToken, CloudflaredTunnel.ArgumentsFor(TunnelMode.Named, 9000));
        Assert.Equal(["tunnel", "--no-autoupdate", "--url", "http://127.0.0.1:9000"], CloudflaredTunnel.ArgumentsFor(TunnelMode.Quick, 9000));
    }

    private static void TheQuickTunnelUrlIsReadFromCloudflaredsLog()
    {
        Assert.Equal(new Uri("https://blue-sky-42.trycloudflare.com"),
            CloudflaredTunnel.QuickUrlIn("2026-11-30T10:00:00Z INF |  https://blue-sky-42.trycloudflare.com                    |"));
        Assert.Null(CloudflaredTunnel.QuickUrlIn("2026-11-30T10:00:00Z INF Registered tunnel connection connIndex=0"));
        Assert.Null(CloudflaredTunnel.QuickUrlIn("https://evil.example.test/?x=trycloudflare.com"));
    }

    private static void RestartsPauseLongerAfterEachFailureUpToFiveMinutes()
    {
        Assert.Equal(TimeSpan.FromSeconds(2), CloudflaredTunnel.PauseAfter(0));
        Assert.Equal(TimeSpan.FromSeconds(8), CloudflaredTunnel.PauseAfter(2));
        Assert.Equal(TimeSpan.FromMinutes(5), CloudflaredTunnel.PauseAfter(30));
    }

    private static void EveryPlatformAssetIsPinnedToAPublishedSha256()
    {
        foreach (var (platform, architecture) in new[]
        {
            (OSPlatform.Windows, Architecture.X64), (OSPlatform.Windows, Architecture.Arm64), (OSPlatform.Windows, Architecture.X86),
            (OSPlatform.Linux, Architecture.X64), (OSPlatform.Linux, Architecture.Arm64),
            (OSPlatform.OSX, Architecture.X64), (OSPlatform.OSX, Architecture.Arm64),
        })
        {
            var asset = CloudflaredBinary.AssetFor(platform, architecture);
            Assert.NotNull(asset);
            Assert.Matches("^[0-9a-f]{64}$", CloudflaredBinary.Pins[asset!]);
        }

        Assert.Null(CloudflaredBinary.AssetFor(OSPlatform.Linux, Architecture.Arm));
    }

    private static async Task ACachedBinaryThatDoesNotMatchItsPinIsNotTrusted()
    {
        var folder = Directory.CreateTempSubdirectory("cloudflared-pin-");
        try
        {
            var file = Path.Combine(folder.FullName, "cloudflared");
            await File.WriteAllTextAsync(file, "not the pinned binary", Ct);
            Assert.False(await CloudflaredBinary.HoldsAsync(file, CloudflaredBinary.Pins["cloudflared-linux-amd64"], Ct));
            Assert.False(await CloudflaredBinary.HoldsAsync(Path.Combine(folder.FullName, "missing"), CloudflaredBinary.Pins["cloudflared-linux-amd64"], Ct));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static void APublicBaseUrlIsAnHttpsOrigin()
    {
        (string Text, bool Valid)[] origins =
        [
            ("https://hooks.example.test", true), ("https://hooks.example.test/", true), ("http://127.0.0.1:9000", true),
            ("http://hooks.example.test", false), ("https://hooks.example.test/base", false),
            ("https://user@hooks.example.test", false), ("https://hooks.example.test/?a=1", false), ("not a url", false),
        ];
        foreach (var (text, valid) in origins)
        {
            Assert.Equal(valid, PublicIngress.Parse(text) is not null);
        }
    }

    private static void ThePublicIngressAnnouncesOnlyRealChangesAndRemembersADemand()
    {
        var ingress = new PublicIngress();
        var seen = new List<Uri?>();
        ingress.Changed += seen.Add;

        Assert.False(ingress.Demanded.IsCompleted);
        ingress.Demand();
        Assert.True(ingress.Demanded.IsCompleted);
        ingress.Publish(new Uri("https://a.trycloudflare.com"));
        ingress.Publish(new Uri("https://a.trycloudflare.com"));
        ingress.Publish(null);

        Assert.Equal([new Uri("https://a.trycloudflare.com"), null], seen);
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string mediaType)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent("""{"a":1}""", Encoding.UTF8, mediaType) };
        request.Headers.Add("X-GitHub-Delivery", "d-1");
        return await client.SendAsync(request, Ct);
    }

    // A cloudflared a hard-killed kernel left behind is killed on the next start: the pid record names it by id and start time,
    // so a process that merely reuses the id is left alone.
    private static async Task AStaleTunnelRecordedByAnEarlierKernelIsKilledAndAReusedIdIsNot()
    {
        var folder = Directory.CreateTempSubdirectory("tunnel-stale-");
        using var survivor = System.Diagnostics.Process.Start(LongRunning());
        Assert.NotNull(survivor);
        try
        {
            var file = CloudflaredPidFile.In(folder.FullName);
            CloudflaredPidFile.Record(file, survivor!.Id, survivor.StartTime.AddMinutes(-5));
            Assert.False(CloudflaredPidFile.KillStale(file));
            Assert.False(survivor.HasExited);
            Assert.False(File.Exists(file));

            CloudflaredPidFile.Record(file, survivor.Id, survivor.StartTime);
            Assert.True(CloudflaredPidFile.KillStale(file));
            await survivor.WaitForExitAsync(Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct);
            Assert.True(survivor.HasExited);
            Assert.False(CloudflaredPidFile.KillStale(file));
        }
        finally
        {
            if (!survivor!.HasExited) { survivor.Kill(entireProcessTree: true); }
            folder.Delete(recursive: true);
        }
    }

    // On Windows a long-lived child started with KillWithParent joins this process's kill-on-close job, so it cannot outlive it.
    private static async Task AChildStartedToDieWithItsParentJoinsTheKillOnCloseJob()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("The kill-on-close job is Windows; elsewhere the pid record covers a survivor.");
            return;
        }

        var started = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var info = LongRunning();
        var run = IntoChat.OS.Host.Execution.HostProcess.RunAsync(new IntoChat.OS.Host.Execution.HostProcessRequest(info.FileName, [.. info.ArgumentList])
        {
            KeepOutput = false,
            KillWithParent = true,
            OnStarted = (id, _) => started.TrySetResult(id),
        }, stop.Token);

        var pid = await started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        using (var child = System.Diagnostics.Process.GetProcessById(pid))
        {
            Assert.True(IntoChat.OS.Host.Execution.KillWithParentJob.Holds(child));
        }

        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    private static System.Diagnostics.ProcessStartInfo LongRunning()
    {
        var info = OperatingSystem.IsWindows()
            ? new System.Diagnostics.ProcessStartInfo("ping") { ArgumentList = { "-n", "60", "127.0.0.1" } }
            : new System.Diagnostics.ProcessStartInfo("sleep") { ArgumentList = { "60" } };
        info.UseShellExecute = false;
        info.RedirectStandardOutput = true;
        info.CreateNoWindow = true;
        return info;
    }

    // GitHub redirects a release asset to its asset storage: the download follows at most three https redirects, and only among
    // GitHub's hosts; whatever arrives is still checked against the pin before it is kept.
    private static async Task TheDownloadFollowsOnlyAFewHttpsRedirectsAmongGitHubsHosts()
    {
        foreach (var (target, hops, refusal) in new[]
        {
            ("https://release-assets.githubusercontent.com/asset", 1, "pinned SHA-256"),
            ("https://objects.githubusercontent.com/asset", 3, "pinned SHA-256"),
            ("https://release-assets.githubusercontent.com/asset", 4, "redirected somewhere"),
            ("https://evil.example.test/asset", 1, "redirected somewhere"),
            ("http://release-assets.githubusercontent.com/asset", 1, "redirected somewhere"),
        })
        {
            var folder = Directory.CreateTempSubdirectory("cloudflared-redirect-");
            try
            {
                var github = new RedirectingGitHub(new Uri(target), hops);
                var error = await Assert.ThrowsAsync<InvalidDataException>(() => new CloudflaredBinary(github, folder.FullName).AcquireAsync(Ct));
                Assert.Contains(refusal, error.Message, StringComparison.Ordinal);
                Assert.Equal(new Uri($"https://github.com/cloudflare/cloudflared/releases/download/{CloudflaredBinary.Version}/{CloudflaredBinary.AssetFor()}"), github.Requested[0]);
                Assert.True(github.Requested.Count <= 4);
                Assert.Empty(Directory.GetFiles(Path.Combine(folder.FullName, CloudflaredBinary.Version)));
            }
            finally
            {
                folder.Delete(recursive: true);
            }
        }
    }

    // github.com answering with a chain of redirects to the target, then bytes that are not the pinned binary.
    private sealed class RedirectingGitHub(Uri target, int hops) : DigitalBrain.Capabilities.Http.IEgress
    {
        public List<Uri> Requested { get; } = [];

        public Uri Target => target;

        public int Hops => hops;

        public HttpClient Client(string name) => new(new Answer(this));

        private sealed class Answer(RedirectingGitHub owner) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                owner.Requested.Add(request.RequestUri!);
                if (owner.Requested.Count <= owner.Hops)
                {
                    var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                    redirect.Headers.Location = owner.Target;
                    return Task.FromResult(redirect);
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent("not the pinned binary"u8.ToArray()) });
            }
        }
    }

    // Stands in for github.com: records each download and answers 404, so no binary ever arrives.
    private sealed class DownloadRecorder : DigitalBrain.Capabilities.Http.IEgress
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Uri> _uris = new();

        public int Requests => _uris.Count;

        public Uri[] Uris => [.. _uris];

        public HttpClient Client(string name) => new(new Answer(this));

        private sealed class Answer(DownloadRecorder owner) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                owner._uris.Enqueue(request.RequestUri!);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }
        }
    }

    private sealed class RecordingReceiver(string connector, WebhookOutcome outcome) : IWebhookReceiver
    {
        public List<WebhookDelivery> Deliveries { get; } = [];

        public string Connector => connector;

        public Task<WebhookOutcome> ReceiveAsync(WebhookDelivery delivery, CancellationToken cancellationToken)
        {
            Deliveries.Add(delivery);
            return Task.FromResult(outcome);
        }
    }
}
