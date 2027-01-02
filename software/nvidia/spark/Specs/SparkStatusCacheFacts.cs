using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Nvidia.Software.Spark.Internal;
using Xunit;

namespace Nvidia.Software.Spark.Specs;

/// <summary>What the gateway says about the cluster, and that it says so without asking an engine first.</summary>
public sealed class SparkStatusCacheFacts
{
    private const string MuseModel = "/data/models/gguf/muse-glimmer-1.5-uncensored/Muse-Glimmer-1.5-30B-Uncensored-Q4_K_M.gguf";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AMuseThatIsDownWithItsModelFileThereIsOnDemandAndNotLoaded()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        host.Engines.Up.TryRemove(NvidiaSparkTestHost.LlamaHost, out _);
        host.Machine.Files[Path.Combine("/fake/compose", "docker-compose.pgx1.yml")] = true;

        await host.ReadStatusAsync(Ct);
        Assert.Equal("DeepSeek loaded, Muse not configured, voice loaded, images on demand", (await HealthAsync(host)).Summary);

        host.Machine.Files[MuseModel] = true;
        await host.ReadStatusAsync(Ct);

        var health = await HealthAsync(host);
        Assert.Equal("DeepSeek loaded, Muse on demand, voice loaded, images on demand", health.Summary);
        Assert.Equal(SparkBackendState.OnDemand, health.States?.MuseGlimmerUncensored);
        Assert.True(health.Backends.MuseGlimmerUncensored);
        Assert.Contains("\"muse-glimmer-1.5-uncensored\":{\"state\":\"on_demand\"}", await TextAsync(host, "/cluster/status"), StringComparison.Ordinal);
        Assert.Contains("muse-glimmer-1.5-uncensored", await TextAsync(host, "/v1/models"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AClusterWithOnlyItsVoiceUpIsNotOk()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        host.Engines.Up.TryRemove(NvidiaSparkTestHost.VllmHost, out _);
        host.Engines.Up.TryRemove(NvidiaSparkTestHost.LlamaHost, out _);
        host.Machine.OnRun = static (_, _) => new SparkProcessResult(1, string.Empty, string.Empty);
        await host.ReadStatusAsync(Ct);

        var health = await HealthAsync(host);

        Assert.Equal(("degraded", "DeepSeek down, Muse not configured, voice loaded, images not configured"), (health.Status, health.Summary));
        Assert.Equal(new SparkBackendsStatusWire(false, false, true, false), health.Backends);
        Assert.Equal("degraded", (await StatusAsync(host)).Status);
    }

    [Theory]
    [InlineData("running 2025-12-31T23:55:00.123456789Z", "starting")]
    [InlineData("running 2025-12-31T23:20:00.123456789Z", "down")]
    [InlineData("exited 2025-12-31T23:55:00.123456789Z", "down")]
    [InlineData("", "down")]
    public async Task ASilentChatEngineIsStartingOnlyWhileItsContainerIsNew(string container, string expected)
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        host.Engines.Up.TryRemove(NvidiaSparkTestHost.VllmHost, out _);
        host.Machine.OnRun = (file, _) => new SparkProcessResult(0, file == "docker" ? container : string.Empty, string.Empty);

        await host.ReadStatusAsync(Ct);

        var health = await HealthAsync(host);
        Assert.Equal("degraded", health.Status);
        Assert.StartsWith($"DeepSeek {expected}, ", health.Summary, StringComparison.Ordinal);
        Assert.False(health.Backends.DeepSeekV4Flash);
    }

    [Fact]
    public async Task AChatEngineThatAnsweredAndThenFallsSilentIsDownUntilItsContainerStartsAgain()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        var started = host.Clock.GetUtcNow().AddMinutes(-5);
        host.Machine.OnRun = (file, _) => new SparkProcessResult(0, file == "docker" ? $"running {started:O}\n" : string.Empty, string.Empty);
        await host.ReadStatusAsync(Ct);
        Assert.Equal(SparkBackendState.Loaded, (await HealthAsync(host)).States?.DeepSeekV4Flash);

        host.Engines.Up.TryRemove(NvidiaSparkTestHost.VllmHost, out _);
        host.Clock.Advance(TimeSpan.FromSeconds(3));
        await host.ReadStatusAsync(Ct);
        Assert.Equal(SparkBackendState.Down, (await HealthAsync(host)).States?.DeepSeekV4Flash);

        started = host.Clock.GetUtcNow();
        host.Clock.Advance(TimeSpan.FromSeconds(3));
        await host.ReadStatusAsync(Ct);
        Assert.Equal(SparkBackendState.Starting, (await HealthAsync(host)).States?.DeepSeekV4Flash);
    }

    [Fact]
    public async Task AMuseThatLoadsItsModelIsStarting()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        host.Engines.LlamaIsLoading = true;

        await host.ReadStatusAsync(Ct);

        Assert.Equal(SparkBackendState.Starting, (await HealthAsync(host)).States?.MuseGlimmerUncensored);
    }

    [Theory]
    [InlineData(0, "on demand", true)]
    [InlineData(1, "not configured", false)]
    [InlineData(255, "down", false)]
    public async Task ImagesAreOnDemandOnlyWhenTheWorkerHasTheToolAndItsModel(int exitCode, string expected, bool canDraw)
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        host.Machine.OnRun = (_, _) => new SparkProcessResult(exitCode, string.Empty, string.Empty);

        await host.ReadStatusAsync(Ct);

        var health = await HealthAsync(host);
        Assert.EndsWith($", images {expected}", health.Summary, StringComparison.Ordinal);
        Assert.Equal(canDraw, health.Backends.FluxSchnell);
        Assert.Equal(canDraw, (await TextAsync(host, "/v1/models")).Contains("flux-schnell", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ImagesThatRunOnThisMachineNeedEveryModelFileHere()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct, settings: new(StringComparer.Ordinal) { ["WorkerSshHost"] = "127.0.0.1" });
        foreach (var file in new[] { "/fake/sd-cli", "/fake/flux/flux1-schnell-Q4_0.gguf", "/fake/flux/ae.safetensors", "/fake/flux/clip_l.safetensors" })
        {
            host.Machine.Files[file] = true;
        }

        await host.ReadStatusAsync(Ct);
        Assert.Equal(SparkBackendState.NotConfigured, (await HealthAsync(host)).States?.FluxSchnell);

        host.Machine.Files["/fake/flux/t5xxl_fp8_e4m3fn.safetensors"] = true;
        await host.ReadStatusAsync(Ct);
        Assert.Equal(SparkBackendState.OnDemand, (await HealthAsync(host)).States?.FluxSchnell);
    }

    [Fact]
    public async Task EveryAnswerComesAtOnceAndReadsNothingWhileAProbeTakesThreeSeconds()
    {
        var port = new LoopbackPort();
        await using var host = await NvidiaSparkTestHost.StartAsync(
            Ct,
            background: true,
            settings: Discovery,
            port: port,
            before: static (machine, engines) => machine.Delay = engines.Delay = TimeSpan.FromSeconds(3));
        using var desktop = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        await UntilAsync(() => port.Opened.Count == 1 && host.Engines.Requests.Count == 5);

        // The quickest of five: the first one waits for code that runs for the first time, and any of them for a busy machine.
        // One that started a probe would take three seconds each time.
        foreach (var path in new[] { "/v1/models", "/cluster/health", "/cluster/status" })
        {
            Assert.InRange(await QuickestAsync(() => TextAsync(host, path)), 0, 50);
        }

        Assert.InRange(await QuickestAsync(() => AskAsync(desktop, port.Opened.First().Address)), 0, 50);

        // Still the first read of everything, which has not ended.
        Assert.Equal(5, host.Engines.Requests.Count);
        Assert.Equal((3, 1), (host.Machine.Runs.Count, host.Machine.WorkerReads));
        Assert.Null((await HealthAsync(host)).AgeSec);

        static async Task<double> QuickestAsync(Func<Task> ask)
        {
            var quickest = double.MaxValue;
            for (var i = 0; i < 5; i++)
            {
                var started = Stopwatch.GetTimestamp();
                await ask();
                quickest = Math.Min(quickest, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }

            return quickest;
        }
    }

    [Fact]
    public async Task UntilItsFirstReadTheGatewaySaysThatEverythingStarts()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);

        var health = await HealthAsync(host);

        Assert.Equal(("degraded", "DeepSeek starting, Muse starting, voice starting, images starting"), (health.Status, health.Summary));
        Assert.Equal(new SparkBackendsStatusWire(false, false, false, false), health.Backends);
        Assert.Contains("\"data\":[]", await TextAsync(host, "/v1/models"), StringComparison.Ordinal);
        Assert.Null((await StatusAsync(host)).HeadMemory);
        Assert.Empty(host.Engines.Requests);
        Assert.Empty(host.Machine.Runs);
        Assert.Equal(0, host.Machine.WorkerReads);
    }

    [Fact]
    public async Task TheStatusIsReadInTheBackgroundEachPartAtItsOwnPace()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct, background: true);
        await UntilAsync(() => host.Machine.WorkerReads == 1 && host.Machine.Runs.Count == 3 && host.Engines.Requests.Count == 6);
        var start = host.Clock.GetUtcNow();

        host.Engines.Up.TryRemove(NvidiaSparkTestHost.VoiceHost, out _);
        var voice = await PassAsync(async () => !(await HealthAsync(host)).Backends.PersonaPlex7b);
        Assert.InRange(voice.TotalSeconds, 3, 14);
        Assert.Equal((1, 3), (host.Machine.WorkerReads, host.Machine.Runs.Count));

        host.Machine.Worker = new SparkNodeMemoryWire(120, 90, 30, 0);
        var worker = await PassAsync(async () => (await HealthAsync(host)).Pgx2?.UsedGib == 90);
        Assert.InRange(worker.TotalSeconds, 15, 30);
        Assert.Equal(3, host.Machine.Runs.Count);

        var digests = await PassAsync(() => Task.FromResult(host.Machine.Runs.Count == 6));
        Assert.InRange(digests.TotalSeconds, 60, 90);

        async Task<TimeSpan> PassAsync(Func<Task<bool>> condition)
        {
            await UntilAsync(async () =>
            {
                if (await condition()) { return true; }
                host.Clock.Advance(TimeSpan.FromSeconds(1));
                return false;
            });
            return host.Clock.GetUtcNow() - start;
        }
    }

    [Theory]
    [InlineData("it takes longer than its limit")]
    [InlineData("there is no ssh")]
    [InlineData("its answer is not read")]
    [InlineData("it gives no figures")]
    public async Task AWorkerThatDoesNotAnswerKeepsItsLastMemoryWithItsAgeAndTheHealthAnswer(string failure)
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        await host.ReadStatusAsync(Ct);

        host.Machine.Worker = null;
        host.Machine.WorkerError = failure switch
        {
            "it takes longer than its limit" => new OperationCanceledException(failure),
            "there is no ssh" => new System.ComponentModel.Win32Exception(failure),
            "its answer is not read" => new InvalidOperationException(failure),
            _ => null,
        };
        host.Clock.Advance(TimeSpan.FromHours(1));
        await host.ReadStatusAsync(Ct);

        var health = await HealthAsync(host);
        Assert.Equal((40, 3600), (health.Pgx2?.UsedGib, health.Pgx2?.AgeSec));
        Assert.Equal(("ok", 0), (health.Status, health.AgeSec));
        Assert.Equal((40, 3600), ((await StatusAsync(host)).WorkerMemory?.UsedGib, (await StatusAsync(host)).WorkerMemory?.AgeSec));
    }

    [Fact]
    public async Task AFailedReadOfTheImageDigestsLeavesThemOut()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        host.Machine.OnRun = static (_, _) => throw new InvalidOperationException("docker is not there");

        await host.ReadStatusAsync(Ct);

        Assert.Equal(new SparkEngineWire(Version: "0.0.0"), (await HealthAsync(host)).Engine);
    }

    [Fact]
    public async Task TheStatusRouteCarriesVersionsContextLengthsMemoryAndTheClustersName()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct, settings: new(StringComparer.Ordinal) { ["ClusterName"] = "Lab" });
        var digest = $"sha256:{new string('a', 64)}";
        host.Machine.OnRun = (_, _) => new SparkProcessResult(0, $"example/engine@{digest}", string.Empty);
        await host.ReadStatusAsync(Ct);
        host.Clock.Advance(TimeSpan.FromSeconds(2));

        var status = await StatusAsync(host);

        Assert.Equal(
            new SparkClusterStatusWire(
                "Lab",
                status.ClusterId,
                status.GatewayVersion,
                "http://gateway.invalid:8000/v1",
                "ws://gateway.invalid:8000/v1/voice/ws",
                "ok",
                "DeepSeek loaded, Muse loaded, voice loaded, images on demand",
                new SparkBackendsWire(
                    new SparkBackendWire(SparkBackendState.Loaded, 32_768),
                    new SparkBackendWire(SparkBackendState.Loaded, 8_192),
                    new SparkBackendWire(SparkBackendState.Loaded),
                    new SparkBackendWire(SparkBackendState.OnDemand)),
                new SparkNodeMemoryWire(128, 100, 28, 1.5),
                new SparkNodeMemoryWire(120, 40, 80, 0.25, AgeSec: 2),
                new SparkEngineWire(Version: "0.0.0", ImageDigest: digest, WorkerImageDigest: digest),
                2),
            status);
        Assert.Matches(@"^\d+\.\d+\.\d+[^+]*$", status.GatewayVersion);
        Assert.True(Guid.TryParseExact(status.ClusterId, "N", out _));
    }

    [Fact]
    public async Task AForeignHostHeaderChangesNoAddressAndWithoutAPublicHostThereIsNone()
    {
        var port = new LoopbackPort();
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct, settings: Discovery, port: port);
        await host.ReadStatusAsync(Ct);
        string[] paths = ["/cluster/health", "/cluster/status", "/v1/models"];
        foreach (var path in paths)
        {
            var own = await TextAsync(host, path);
            Assert.Equal(own, await TextAsync(host, path, "evil.example:81"));
            Assert.Contains("ws://gateway.invalid:8000/v1/voice/ws", own, StringComparison.Ordinal);
        }

        var nowhere = new Dictionary<string, string?>(Discovery, StringComparer.Ordinal) { ["PublicHost"] = "" };
        var silentPort = new LoopbackPort();
        await using var silent = await NvidiaSparkTestHost.StartAsync(Ct, settings: nowhere, port: silentPort);
        await silent.ReadStatusAsync(Ct);
        foreach (var path in paths)
        {
            var text = await TextAsync(silent, path, "evil.example:81");
            Assert.DoesNotContain("://", text, StringComparison.Ordinal);
            Assert.DoesNotContain("_url", text, StringComparison.Ordinal);
        }

        // The voice model is still in the list: a desktop builds its address from the one it came in by.
        Assert.Contains("nvidia/personaplex-7b-v1", await TextAsync(silent, "/v1/models"), StringComparison.Ordinal);

        using var desktop = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        await UntilAsync(() => port.Opened.Count == 1 && silentPort.Opened.Count == 1);
        Assert.Equal("http://gateway.invalid:8000/v1", (await AskAsync(desktop, port.Opened.First().Address)).GatewayUrl);
        var beacon = await AskAsync(desktop, silentPort.Opened.First().Address);
        Assert.Equal((null, null), (beacon.GatewayUrl, beacon.VoiceWsUrl));
    }

    [Fact]
    public async Task AnAnswerThatFailsAndASocketThatFailsDoNotEndDiscovery()
    {
        var port = new LoopbackPort();
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct, settings: Discovery, port: port);
        await host.ReadStatusAsync(Ct);
        using var desktop = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        await UntilAsync(() => port.Opened.Count == 1);
        var first = port.Opened.First();

        // One answer is lost, and the next request on the same socket gets one. Other datagrams get none.
        first.FailNextSend();
        await desktop.SendAsync("INTOCHAT_SPARK_DISCOVER"u8.ToArray(), first.Address, Ct);
        await desktop.SendAsync("something else"u8.ToArray(), first.Address, Ct);
        var beacon = await AskAsync(desktop, first.Address);
        Assert.Equal(("intochat-pgx-spark", "ok", "IntoChat Spark"), (beacon.Service, beacon.Status, beacon.ClusterName));
        Assert.Equal((await StatusAsync(host)).ClusterId, beacon.ClusterId);
        Assert.Single(port.Opened);
        Assert.Equal(0, desktop.Available);

        first.Break();
        await UntilAsync(() =>
        {
            host.Clock.Advance(TimeSpan.FromMilliseconds(100));
            return port.Opened.Count == 2;
        });
        Assert.Equal("ok", (await AskAsync(desktop, port.Opened.Last().Address)).Status);
    }

    [Fact]
    public async Task APortThatCannotBeOpenedIsTriedAgainAfterLongerAndLongerWaits()
    {
        var port = new BlockedPort();
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct, settings: Discovery, port: port);

        List<DateTimeOffset> tries = [];
        await UntilAsync(() =>
        {
            while (tries.Count < port.Tries) { tries.Add(host.Clock.GetUtcNow()); }
            if (tries.Count == 9) { return true; }
            host.Clock.Advance(TimeSpan.FromMilliseconds(250));
            return false;
        });

        // The spec moves the clock on while the gateway works, so a wait can look longer than it is, never shorter.
        double[] atLeast = [1, 2, 4, 8, 16, 30, 30, 30];
        Assert.All(atLeast, (wait, i) => Assert.InRange((tries[i + 1] - tries[i]).TotalSeconds, wait - 0.25, wait + 15));
    }

    [Fact]
    public async Task TheClusterKeepsItsIdAcrossStartsAndOnlyADamagedOneIsReplaced()
    {
        await using var owner = await NvidiaSparkTestHost.StartAsync(Ct);
        var home = Path.Combine(owner.Home, "another");

        var first = await IdAsync();
        Assert.Equal(first, await IdAsync());
        Assert.Equal(first, File.ReadAllText(Path.Combine(home, SparkClusterIdentity.FileName)));
        Assert.NotEqual(first, (await StatusAsync(owner)).ClusterId);

        owner.Write(Path.Combine("another", SparkClusterIdentity.FileName), "damaged");
        var second = await IdAsync();
        Assert.NotEqual(first, second);
        Assert.Equal(second, await IdAsync());

        async Task<string> IdAsync()
        {
            await using var host = await NvidiaSparkTestHost.StartAsync(Ct, home: home);
            return (await StatusAsync(host)).ClusterId!;
        }
    }

    private static Dictionary<string, string?> Discovery { get; } = new(StringComparer.Ordinal) { ["EnableLanDiscovery"] = "true" };

    private static async Task<SparkDiscoveryBeaconWire> AskAsync(UdpClient desktop, IPEndPoint gateway)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(Patience);
        await desktop.SendAsync("INTOCHAT_SPARK_DISCOVER"u8.ToArray(), gateway, limit.Token);
        var answer = await desktop.ReceiveAsync(limit.Token);
        return JsonSerializer.Deserialize(answer.Buffer, NvidiaSparkJsonContext.Default.SparkDiscoveryBeaconWire)!;
    }

    private static Task<SparkClusterHealthWire> HealthAsync(NvidiaSparkTestHost host) => GetAsync(host, "/cluster/health", NvidiaSparkJsonContext.Default.SparkClusterHealthWire);

    private static Task<SparkClusterStatusWire> StatusAsync(NvidiaSparkTestHost host) => GetAsync(host, "/cluster/status", NvidiaSparkJsonContext.Default.SparkClusterStatusWire);

    private static async Task<T> GetAsync<T>(NvidiaSparkTestHost host, string path, JsonTypeInfo<T> type)
        => (await host.Client.GetFromJsonAsync(path, type, Ct))!;

    private static async Task<string> TextAsync(NvidiaSparkTestHost host, string path, string? hostHeader = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Host = hostHeader;
        using var response = await host.Client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    private static Task UntilAsync(Func<bool> condition) => UntilAsync(() => Task.FromResult(condition()));

    private static async Task UntilAsync(Func<Task<bool>> condition)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(Patience);
        while (!await condition()) { await Task.Delay(5, limit.Token); }
    }

    private sealed class BlockedPort : ISparkDatagramPort
    {
        private int _tries;

        public int Tries => Volatile.Read(ref _tries);

        public ISparkDatagramSocket Open(int port)
        {
            Interlocked.Increment(ref _tries);
            throw new SocketException((int)SocketError.AddressAlreadyInUse);
        }
    }
}
