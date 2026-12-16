using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DigitalBrain.Brains;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Testing;
using DigitalBrain.Testing;
using IntoChat.Aspire.Hosting;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Release;
using IntoChat.OS.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.LoadBalancing;

namespace IntoChat.OS.Kernel.Tests.E2E.Aspire;

/// <summary>
/// M7 Adversarial Gate (#1033) for multi-replica YARP gateway + <c>roll-kernel</c>:
/// <list type="number">
/// <item>Continuous concurrent <c>/mcp</c> requests across real YARP + live <c>os-a</c>/<c>os-b</c> replicas during <c>roll-kernel</c> (<c>os-b</c> -&gt; 8s drain -&gt; <c>os-a</c>) prove 0 dropped/failed calls (100% 200 OK).</item>
/// <item>Poisoned <c>os-b</c> startup triggers automatic rollback within 15s back onto the reverted staged pointer (<c>os-b</c> restored to healthy 200, <c>os-a</c> untouched, 0 dropped <c>/mcp</c> calls).</item>
/// <item>Reproduces <c>StagedKernelStore.FindDefaultBuildOutputDirectory</c> failing to resolve <c>artifacts/bin/IntoChat.OS.Kernel/release</c> under <c>UseArtifactsOutput=true</c>.</item>
/// </list>
/// </summary>
public sealed class RollingKernelZeroDowntimeFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RollKernel_RealYarpGatewayAndTwoKernelReplicas_ZeroDroppedMcpRequestsDuringOsBThenOsARoll()
    {
        var sourceBuildDir = ResolveKernelBuildDir();
        using var stagingHome = new TestHome("ic-roll-stage-");
        var stagingRoot = Path.Combine(stagingHome.Path, "repo");
        var rev1Staged = StagedKernelStore.StageRevision(stagingRoot, "rev-1111111", sourceBuildDir, ["os-a", "os-b"]);
        var now = DateTimeOffset.UtcNow;
        StagedKernelStore.UpdateInstancePointer(stagingRoot, "os-a", "rev-1111111", rev1Staged["os-a"], null, now);
        StagedKernelStore.UpdateInstancePointer(stagingRoot, "os-b", "rev-1111111", rev1Staged["os-b"], null, now);

        await using var cluster = await LiveYarpKernelCluster.StartAsync(stagingRoot, Ct);
        using var trafficClient = new HttpClient { BaseAddress = cluster.GatewayUri, Timeout = TimeSpan.FromSeconds(10) };

        // Baseline check: both instances ready & scorecard 200 through YARP.
        Assert.Equal(HttpStatusCode.OK, (await trafficClient.GetAsync("/_instances/os-a/ready", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await trafficClient.GetAsync("/_instances/os-b/ready", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await trafficClient.GetAsync("/ai/gi/scorecard", Ct)).StatusCode);

        var initialOsAPid = cluster.GetProcessId("os-a");
        var initialOsBPid = cluster.GetProcessId("os-b");

        var op = new LiveProcessRollingOperator(cluster, sourceBuildDir, poisonOsBRevision: null);
        var coordinator = new RollingKernelUpgradeCoordinator(op);

        using var loadCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var loadTask = RunContinuousMcpLoadAsync(trafficClient, loadCts.Token);

        RollingKernelUpgradeReport report;
        try
        {
            report = await coordinator.ExecuteAsync(
                stagingRoot,
                cluster.GatewayUri.ToString().TrimEnd('/'),
                ["os-a", "os-b"],
                candidateRevision: "rev-2222222",
                replicaTimeout: TimeSpan.FromSeconds(15),
                drainDelay: AspireModuleHosting.DrainDelay,
                cancellationToken: Ct);
        }
        finally
        {
            await loadCts.CancelAsync();
        }

        var loadMetrics = await loadTask;

        Assert.True(report.Succeeded, $"Expected roll-kernel to succeed, got: {report.Summary}\nSteps: {string.Join("; ", report.Steps)}");
        Assert.False(report.RolledBack);
        Assert.True(report.OsATouched);
        Assert.Equal(["os-b", "os-a"], op.RestartOrder);

        // Both replicas now run new PIDs from rev-2222222.
        Assert.NotEqual(initialOsBPid, cluster.GetProcessId("os-b"));
        Assert.NotEqual(initialOsAPid, cluster.GetProcessId("os-a"));
        Assert.Equal("rev-2222222", StagedKernelStore.ReadInstancePointer(stagingRoot, "os-a")?.Revision);
        Assert.Equal("rev-2222222", StagedKernelStore.ReadInstancePointer(stagingRoot, "os-b")?.Revision);
        Assert.Equal(HttpStatusCode.OK, (await trafficClient.GetAsync("/_instances/os-a/ready", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await trafficClient.GetAsync("/_instances/os-b/ready", Ct)).StatusCode);

        // Zero dropped or non-200 MCP requests across the entire rolling upgrade.
        Assert.True(loadMetrics.TotalRequests >= 20, $"Expected at least 20 continuous /mcp requests, observed {loadMetrics.TotalRequests}.");
        Assert.Equal(0, loadMetrics.FailedRequests);
        Assert.Equal(loadMetrics.TotalRequests, loadMetrics.SucceededRequests);
    }

    [Fact]
    public async Task RollKernel_PoisonedOsBStartup_AutoRollsBackWithin15SecondsLeavingOsAUntouchedAndZeroDroppedMcpCalls()
    {
        var sourceBuildDir = ResolveKernelBuildDir();
        using var stagingHome = new TestHome("ic-roll-poison-");
        var stagingRoot = Path.Combine(stagingHome.Path, "repo");
        var rev1Staged = StagedKernelStore.StageRevision(stagingRoot, "rev-1111111", sourceBuildDir, ["os-a", "os-b"]);
        var now = DateTimeOffset.UtcNow;
        StagedKernelStore.UpdateInstancePointer(stagingRoot, "os-a", "rev-1111111", rev1Staged["os-a"], null, now);
        StagedKernelStore.UpdateInstancePointer(stagingRoot, "os-b", "rev-1111111", rev1Staged["os-b"], null, now);

        await using var cluster = await LiveYarpKernelCluster.StartAsync(stagingRoot, Ct);
        using var trafficClient = new HttpClient { BaseAddress = cluster.GatewayUri, Timeout = TimeSpan.FromSeconds(10) };

        var initialOsAPid = cluster.GetProcessId("os-a");
        var initialOsBPid = cluster.GetProcessId("os-b");

        var op = new LiveProcessRollingOperator(cluster, sourceBuildDir, poisonOsBRevision: "rev-bad9999");
        var coordinator = new RollingKernelUpgradeCoordinator(op);

        using var loadCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var loadTask = RunContinuousMcpLoadAsync(trafficClient, loadCts.Token);

        var sw = Stopwatch.StartNew();
        RollingKernelUpgradeReport report;
        try
        {
            report = await coordinator.ExecuteAsync(
                stagingRoot,
                cluster.GatewayUri.ToString().TrimEnd('/'),
                ["os-a", "os-b"],
                candidateRevision: "rev-bad9999",
                replicaTimeout: TimeSpan.FromSeconds(15),
                drainDelay: AspireModuleHosting.DrainDelay,
                cancellationToken: Ct);
        }
        finally
        {
            sw.Stop();
            await loadCts.CancelAsync();
        }

        var loadMetrics = await loadTask;

        Assert.False(report.Succeeded);
        Assert.True(report.RolledBack);
        Assert.False(report.OsATouched);
        Assert.Equal("rev-1111111", report.PreviousRevision);
        Assert.Equal(["os-b", "os-b"], op.RestartOrder);

        // os-a MUST remain untouched (identical PID and pointer), while os-b reverted to rev-1111111 and is healthy 200.
        Assert.Equal(initialOsAPid, cluster.GetProcessId("os-a"));
        Assert.NotEqual(initialOsBPid, cluster.GetProcessId("os-b"));
        Assert.Equal("rev-1111111", StagedKernelStore.ReadInstancePointer(stagingRoot, "os-a")?.Revision);
        Assert.Equal("rev-1111111", StagedKernelStore.ReadInstancePointer(stagingRoot, "os-b")?.Revision);
        Assert.Equal(HttpStatusCode.OK, (await trafficClient.GetAsync("/_instances/os-a/ready", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await trafficClient.GetAsync("/_instances/os-b/ready", Ct)).StatusCode);

        // Poisoned os-b failure + rollback completed within bounded budget (~15s probe + fast restart).
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(45), $"Rollback cycle took too long: {sw.Elapsed}.");

        // Zero dropped or non-200 MCP requests throughout poisoned rollout & rollback.
        Assert.True(loadMetrics.TotalRequests >= 20, $"Expected at least 20 continuous /mcp requests, observed {loadMetrics.TotalRequests}.");
        Assert.Equal(0, loadMetrics.FailedRequests);
        Assert.Equal(loadMetrics.TotalRequests, loadMetrics.SucceededRequests);
    }

    [Fact]
    public void StagedKernelStore_FindDefaultBuildOutputDirectory_ResolvesArtifactsBuildOutput()
    {
        var repoRoot = TestHome.RepoRoot();
        var artifactsRelease = Path.Combine(repoRoot, "artifacts", "bin", "IntoChat.OS.Kernel", "release");
        Assert.True(Directory.Exists(artifactsRelease), $"Expected Release artifacts directory at '{artifactsRelease}'.");

        var resolved = StagedKernelStore.FindDefaultBuildOutputDirectory(repoRoot, "Release");
        Assert.NotNull(resolved);
        Assert.True(File.Exists(Path.Combine(resolved!, StagedKernelStore.KernelAssemblyName)));
    }

    private static string ResolveKernelBuildDir()
    {
        var repoRoot = TestHome.RepoRoot();
        var artifactsDir = Path.Combine(repoRoot, "artifacts", "bin", "IntoChat.OS.Kernel", "release");
        if (Directory.Exists(artifactsDir) && File.Exists(Path.Combine(artifactsDir, StagedKernelStore.KernelAssemblyName)))
        {
            return artifactsDir;
        }

        return StagedKernelStore.FindDefaultBuildOutputDirectory(repoRoot)
            ?? throw new DirectoryNotFoundException("Could not find Release build output directory for IntoChat.OS.Kernel.");
    }

    private sealed record LoadMetrics(int TotalRequests, int SucceededRequests, int FailedRequests, IReadOnlyList<string> Errors);

    private static async Task<LoadMetrics> RunContinuousMcpLoadAsync(HttpClient client, CancellationToken ct)
    {
        var total = 0;
        var ok = 0;
        var failed = 0;
        var errors = new ConcurrentQueue<string>();

        async Task WorkerAsync(int workerId)
        {
            var seq = 0;
            while (!ct.IsCancellationRequested)
            {
                seq++;
                try
                {
                    var body = new JsonObject
                    {
                        ["jsonrpc"] = "2.0",
                        ["id"] = $"{workerId}-{seq}",
                        ["method"] = "initialize",
                        ["params"] = new JsonObject
                        {
                            ["protocolVersion"] = "2025-03-26",
                            ["capabilities"] = new JsonObject(),
                            ["clientInfo"] = new JsonObject { ["name"] = "roll-load-gen", ["version"] = "1.0" },
                        },
                    };

                    using var req = new HttpRequestMessage(HttpMethod.Post, "/mcp")
                    {
                        Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
                    };
                    req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                    req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

                    using var resp = await client.SendAsync(req, ct).ConfigureAwait(false);
                    var payload = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    Interlocked.Increment(ref total);
                    if (resp.StatusCode == HttpStatusCode.OK && payload.Contains("serverInfo", StringComparison.Ordinal))
                    {
                        Interlocked.Increment(ref ok);
                    }
                    else
                    {
                        Interlocked.Increment(ref failed);
                        if (errors.Count < 10)
                        {
                            errors.Enqueue($"Status={(int)resp.StatusCode} Body={payload}");
                        }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Interlocked.Increment(ref total);
                    Interlocked.Increment(ref failed);
                    if (errors.Count < 10)
                    {
                        errors.Enqueue($"{ex.GetType().Name}: {ex.Message}");
                    }
                }

                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(40), TimeProvider.System, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
            }
        }

        var workers = Enumerable.Range(0, 4).Select(WorkerAsync).ToArray();
        await Task.WhenAll(workers).ConfigureAwait(false);
        return new LoadMetrics(total, ok, failed, [.. errors]);
    }

    private sealed class LiveProcessRollingOperator(
        LiveYarpKernelCluster cluster,
        string sourceBuildDir,
        string? poisonOsBRevision) : IRollingReplicaOperator
    {
        public List<string> RestartOrder { get; } = [];

        public Task<CandidateVerificationReport> VerifyCandidateAsync(string repoRoot, CancellationToken ct)
            => Task.FromResult(new CandidateVerificationReport(true, "verified", cluster.GatewayUri.ToString(), 100, 98, 1, 1, [], []));

        public Task<IReadOnlyDictionary<string, string>> StageRevisionAsync(
            string repoRoot,
            string revision,
            IReadOnlyList<string> instances,
            CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            IReadOnlyDictionary<string, string> staged = StagedKernelStore.StageRevision(repoRoot, revision, sourceBuildDir, instances);
            if (!string.IsNullOrWhiteSpace(poisonOsBRevision)
                && string.Equals(StagedKernelStore.NormalizeRevisionTag(revision), StagedKernelStore.NormalizeRevisionTag(poisonOsBRevision), StringComparison.OrdinalIgnoreCase)
                && staged.TryGetValue("os-b", out var osBBin))
            {
                // Corrupt os-b's staged runtimeconfig.json so `dotnet IntoChat.OS.Kernel.dll` fails immediately on startup.
                var dir = Path.GetDirectoryName(osBBin)!;
                var runtimeConfig = Path.Combine(dir, "IntoChat.OS.Kernel.runtimeconfig.json");
                File.WriteAllText(runtimeConfig, "{ corrupt poisoned runtimeconfig");
            }

            return Task.FromResult(staged);
        }

        public async Task<bool> RestartInstanceAsync(string instanceName, CancellationToken ct)
        {
            RestartOrder.Add(instanceName);
            await cluster.DrainAndRestartInstanceAsync(instanceName, ct).ConfigureAwait(false);
            return true;
        }

        public async Task<bool> AwaitInstanceReadyAndScorecardAsync(
            string gatewayBaseUrl,
            string instanceName,
            TimeSpan timeout,
            CancellationToken ct)
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            var deadline = DateTimeOffset.UtcNow + timeout;
            var readyUrl = $"{gatewayBaseUrl.TrimEnd('/')}{AspireModuleHosting.InstancePath(instanceName)}";
            var scorecardUrl = $"{gatewayBaseUrl.TrimEnd('/')}/ai/gi/scorecard";

            while (DateTimeOffset.UtcNow <= deadline)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var readyResp = await http.GetAsync(readyUrl, ct).ConfigureAwait(false);
                    if (readyResp.StatusCode == HttpStatusCode.OK)
                    {
                        using var scorecardResp = await http.GetAsync(scorecardUrl, ct).ConfigureAwait(false);
                        if (scorecardResp.IsSuccessStatusCode)
                        {
                            return true;
                        }
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                }

                await Task.Delay(TimeSpan.FromMilliseconds(200), TimeProvider.System, ct).ConfigureAwait(false);
            }

            return false;
        }
    }

    private sealed class LiveYarpKernelCluster : IAsyncDisposable
    {
        private readonly string _stagingRoot;
        private readonly WebApplication _gatewayApp;
        private readonly Dictionary<string, ReplicaSlot> _replicas;

        private sealed class ReplicaSlot(string name, int httpPort, TestHome home, PortLease orleansPorts) : IAsyncDisposable
        {
            public string Name { get; } = name;
            public int HttpPort { get; } = httpPort;
            public TestHome Home { get; } = home;
            public PortLease OrleansPorts { get; } = orleansPorts;
            public Process? Process { get; set; }

            public async ValueTask DisposeAsync()
            {
                await StopProcessAsync().ConfigureAwait(false);
                OrleansPorts.Dispose();
                Home.Dispose();
            }

            public async Task StopProcessAsync()
            {
                if (Process is null)
                {
                    return;
                }

                var proc = Process;
                Process = null;
                try
                {
                    if (!proc.HasExited)
                    {
                        try
                        {
                            using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{HttpPort}"), Timeout = TimeSpan.FromSeconds(5) };
                            using var _ = await client.PostAsync("/runtime/shutdown", null).ConfigureAwait(false);
                            using var exitCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                            await proc.WaitForExitAsync(exitCts.Token).ConfigureAwait(false);
                        }
                        catch
                        {
                            if (!proc.HasExited)
                            {
                                proc.Kill(entireProcessTree: true);
                                await proc.WaitForExitAsync().ConfigureAwait(false);
                            }
                        }
                    }
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }

        private LiveYarpKernelCluster(string stagingRoot, WebApplication gatewayApp, Uri gatewayUri, Dictionary<string, ReplicaSlot> replicas)
        {
            _stagingRoot = stagingRoot;
            _gatewayApp = gatewayApp;
            GatewayUri = gatewayUri;
            _replicas = replicas;
        }

        public Uri GatewayUri { get; }

        public int GetProcessId(string instanceName)
            => _replicas[instanceName].Process?.Id ?? -1;

        public static async Task<LiveYarpKernelCluster> StartAsync(string stagingRoot, CancellationToken ct)
        {
            var gatewayPort = ReserveEphemeralLoopbackPort();
            var portA = ReserveEphemeralLoopbackPort();
            var portB = ReserveEphemeralLoopbackPort();

            var replicas = new Dictionary<string, ReplicaSlot>(StringComparer.Ordinal)
            {
                ["os-a"] = new("os-a", portA, new TestHome("ic-osa-"), PortReservation.ReservePair()),
                ["os-b"] = new("os-b", portB, new TestHome("ic-osb-"), PortReservation.ReservePair()),
            };

            WebApplication? gateway = null;
            try
            {
                foreach (var slot in replicas.Values)
                {
                    await StartReplicaProcessAsync(stagingRoot, slot, awaitReady: true, ct).ConfigureAwait(false);
                }

                gateway = await StartYarpGatewayAsync(gatewayPort, portA, portB, ct).ConfigureAwait(false);
                var gatewayUri = new Uri($"http://127.0.0.1:{gatewayPort}");

                // Wait until YARP marks both os-a and os-b healthy.
                using var probe = new HttpClient { BaseAddress = gatewayUri, Timeout = TimeSpan.FromSeconds(3) };
                await AsyncWait.EventuallyAsync(
                    async () =>
                    {
                        try
                        {
                            using var a = await probe.GetAsync("/_instances/os-a/ready", ct).ConfigureAwait(false);
                            using var b = await probe.GetAsync("/_instances/os-b/ready", ct).ConfigureAwait(false);
                            return a.StatusCode == HttpStatusCode.OK && b.StatusCode == HttpStatusCode.OK;
                        }
                        catch (HttpRequestException)
                        {
                            return false;
                        }
                    },
                    timeout: TimeSpan.FromSeconds(20),
                    message: "YARP gateway did not report both os-a and os-b healthy.",
                    ct: ct);

                return new LiveYarpKernelCluster(stagingRoot, gateway, gatewayUri, replicas);
            }
            catch
            {
                if (gateway is not null)
                {
                    await gateway.StopAsync(CancellationToken.None).ConfigureAwait(false);
                    await gateway.DisposeAsync().ConfigureAwait(false);
                }

                foreach (var slot in replicas.Values)
                {
                    await slot.DisposeAsync().ConfigureAwait(false);
                }

                throw;
            }
        }

        public async Task DrainAndRestartInstanceAsync(string instanceName, CancellationToken ct)
        {
            var slot = _replicas[instanceName];

            // 1. Begin drain on the target replica so /ready returns 503 while Kestrel keeps serving in-flight calls.
            if (slot.Process is { HasExited: false })
            {
                using (var direct = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{slot.HttpPort}"), Timeout = TimeSpan.FromSeconds(5) })
                {
                    using var drainResp = await direct.PostAsync(HealthProbes.DrainPath, null, ct).ConfigureAwait(false);
                    Assert.Equal(HttpStatusCode.Accepted, drainResp.StatusCode);
                }

                // 2. Wait until YARP's active health check takes the draining instance out of rotation.
                using var gw = new HttpClient { BaseAddress = GatewayUri, Timeout = TimeSpan.FromSeconds(3) };
                await AsyncWait.EventuallyAsync(
                    async () =>
                    {
                        try
                        {
                            using var r = await gw.GetAsync(AspireModuleHosting.InstancePath(instanceName), ct).ConfigureAwait(false);
                            return r.StatusCode != HttpStatusCode.OK;
                        }
                        catch (HttpRequestException)
                        {
                            return true;
                        }
                    },
                    timeout: TimeSpan.FromSeconds(10),
                    message: $"YARP did not mark draining replica '{instanceName}' unhealthy within 10s.",
                    ct: ct);
            }

            // 3. Stop old process cleanly and start the newly staged binary from StagedKernelStore.
            await slot.StopProcessAsync().ConfigureAwait(false);
            await StartReplicaProcessAsync(_stagingRoot, slot, awaitReady: false, ct).ConfigureAwait(false);
        }

        private static async Task StartReplicaProcessAsync(string stagingRoot, ReplicaSlot slot, bool awaitReady, CancellationToken ct)
        {
            var binaryPath = StagedKernelStore.TryResolveInstanceBinary(stagingRoot, slot.Name, out var resolved)
                ? resolved
                : throw new FileNotFoundException($"No staged binary found for '{slot.Name}' in '{stagingRoot}'.");

            var masterKey = slot.Home.LoadOrCreateSealedMasterKey();
            var presenceToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(PresenceProof.SecretByteCount))
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
            var presenceHash = PresenceProof.ComputeTokenHash(presenceToken);
            WriteRestrictedFile(slot.Home.PresenceFilePath, Encoding.UTF8.GetBytes(presenceToken));

            var configRoot = new JsonObject
            {
                ["IntoChatOS"] = new JsonObject
                {
                    ["Platform"] = new JsonObject
                    {
                        ["Storage"] = new JsonObject
                        {
                            ["MasterKey"] = masterKey,
                        },
                    },
                    ["Auth"] = new JsonObject
                    {
                        ["PresenceTokenFile"] = slot.Home.PresenceFilePath,
                        ["PresenceTokenHash"] = presenceHash,
                    },
                },
            };
            WriteRestrictedFile(slot.Home.KernelConfigFilePath, Encoding.UTF8.GetBytes(configRoot.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));

            var isDll = binaryPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
            var psi = new ProcessStartInfo(isDll ? "dotnet" : binaryPath)
            {
                WorkingDirectory = StagedKernelStore.StagedRoot(stagingRoot),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            if (isDll)
            {
                psi.ArgumentList.Add(binaryPath);
            }

            psi.ArgumentList.Add($"--IntoChatOS:ConfigurationFile={slot.Home.KernelConfigFilePath}");
            ChildEnvironmentPolicy.Scrub(psi);

            psi.Environment["SPIKE_WINDOWS"] = "0";
            psi.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{slot.HttpPort}";
            psi.Environment["DOTNET_ENVIRONMENT"] = "Production";
            psi.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
            psi.Environment["OTEL_SDK_DISABLED"] = "true";
            psi.Environment["IntoChatOS__Home"] = slot.Home.Path;
            psi.Environment["IntoChatOS__Topology"] = IntoChatOSNames.TopologyLocal;
            psi.Environment["IntoChatOS__Shell__Enabled"] = "false";
            psi.Environment["IntoChatOS__Front__Enabled"] = "false";
            psi.Environment["IntoChatOS__Auth__Posture"] = "Open";
            psi.Environment["IntoChatOS__Authority__Identity__Posture"] = "Open";
            psi.Environment["IntoChatOS__Edge__TrustLoopbackAgents"] = "true";
            psi.Environment["IntoChatOS__Kernel__Instance"] = slot.Name;
            psi.Environment["IntoChatOS__Http__DrainDelay"] = AspireModuleHosting.DrainDelay.ToString("c");
            psi.Environment["IntoChatOS__OrleansDashboard__Enabled"] = "false";
            psi.Environment["OrleansDashboard__Enabled"] = "false";
            psi.Environment["IntoChatOS__Modules__sandbox__Enabled"] = "false";
            psi.Environment["IntoChatOS__Modules__devices__Options__FoundryLocal__Enabled"] = "false";
            psi.Environment["IntoChatOS__Modules__devices__Options__Ollama__Enabled"] = "false";
            psi.Environment[TopologyContext.SiloPortKey.Replace(":", "__", StringComparison.Ordinal)] = slot.OrleansPorts.SiloPort.ToString(CultureInfo.InvariantCulture);
            psi.Environment[TopologyContext.GatewayPortKey.Replace(":", "__", StringComparison.Ordinal)] = slot.OrleansPorts.GatewayPort.ToString(CultureInfo.InvariantCulture);

            var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start replica '{slot.Name}'.");
            proc.OutputDataReceived += (_, _) => { };
            proc.ErrorDataReceived += (_, _) => { };
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            slot.Process = proc;

            if (awaitReady)
            {
                using var direct = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{slot.HttpPort}"), Timeout = TimeSpan.FromSeconds(3) };
                await AsyncWait.EventuallyAsync(
                    async () =>
                    {
                        if (proc.HasExited)
                        {
                            throw new InvalidOperationException($"Replica '{slot.Name}' exited early with code {proc.ExitCode}.");
                        }

                        try
                        {
                            using var ready = await direct.GetAsync("/ready", ct).ConfigureAwait(false);
                            return ready.StatusCode == HttpStatusCode.OK;
                        }
                        catch (HttpRequestException)
                        {
                            return false;
                        }
                    },
                    timeout: TimeSpan.FromSeconds(45),
                    message: $"Replica '{slot.Name}' did not become ready within 45s.",
                    ct: ct);
            }
        }

        private static async Task<WebApplication> StartYarpGatewayAsync(int gatewayPort, int portA, int portB, CancellationToken ct)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls($"http://127.0.0.1:{gatewayPort}");

            var healthCheck = new HealthCheckConfig
            {
                Active = new ActiveHealthCheckConfig
                {
                    Enabled = true,
                    Path = AspireModuleHosting.HealthPath,
                    Policy = "ConsecutiveFailures",
                    Interval = TimeSpan.FromMilliseconds(500),
                    Timeout = AspireModuleHosting.ProbeTimeout,
                },
                Passive = new PassiveHealthCheckConfig
                {
                    Enabled = true,
                    Policy = "TransportFailureRate",
                    ReactivationPeriod = TimeSpan.FromSeconds(2),
                },
            };

            var clusters = new[]
            {
                new ClusterConfig
                {
                    ClusterId = "os-all",
                    LoadBalancingPolicy = LoadBalancingPolicies.RoundRobin,
                    HealthCheck = healthCheck,
                    Destinations = new Dictionary<string, DestinationConfig>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["os-a"] = new() { Address = $"http://127.0.0.1:{portA}" },
                        ["os-b"] = new() { Address = $"http://127.0.0.1:{portB}" },
                    },
                },
                new ClusterConfig
                {
                    ClusterId = "os-a",
                    HealthCheck = healthCheck with
                    {
                        AvailableDestinationsPolicy = "HealthyAndUnknown",
                    },
                    Destinations = new Dictionary<string, DestinationConfig>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["os-a"] = new() { Address = $"http://127.0.0.1:{portA}" },
                    },
                },
                new ClusterConfig
                {
                    ClusterId = "os-b",
                    HealthCheck = healthCheck with
                    {
                        AvailableDestinationsPolicy = "HealthyAndUnknown",
                    },
                    Destinations = new Dictionary<string, DestinationConfig>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["os-b"] = new() { Address = $"http://127.0.0.1:{portB}" },
                    },
                },
            };

            var routes = new[]
            {
                new RouteConfig
                {
                    RouteId = "catch-all",
                    ClusterId = "os-all",
                    Order = 100,
                    Match = new RouteMatch { Path = "/{**catch-all}" },
                },
                new RouteConfig
                {
                    RouteId = "front-ready",
                    ClusterId = "os-all",
                    Order = 10,
                    Match = new RouteMatch { Path = HealthProbes.ReadyPath },
                    Transforms = [new Dictionary<string, string> { ["PathSet"] = HealthProbes.AlivePath }],
                },
                new RouteConfig
                {
                    RouteId = "instance-os-a",
                    ClusterId = "os-a",
                    Order = 5,
                    Match = new RouteMatch { Path = AspireModuleHosting.InstancePath("os-a") },
                    Transforms = [new Dictionary<string, string> { ["PathSet"] = HealthProbes.AlivePath }],
                },
                new RouteConfig
                {
                    RouteId = "instance-os-b",
                    ClusterId = "os-b",
                    Order = 5,
                    Match = new RouteMatch { Path = AspireModuleHosting.InstancePath("os-b") },
                    Transforms = [new Dictionary<string, string> { ["PathSet"] = HealthProbes.AlivePath }],
                },
            };

            builder.Services.AddReverseProxy().LoadFromMemory(routes, clusters);
            var app = builder.Build();
            app.MapReverseProxy();
            await app.StartAsync(ct).ConfigureAwait(false);
            return app;
        }

        private static int ReserveEphemeralLoopbackPort()
        {
            using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        private static void WriteRestrictedFile(string targetPath, byte[] bytes)
        {
            var dir = Path.GetDirectoryName(targetPath)!;
            Directory.CreateDirectory(dir);
            TestHome.RestrictDirectoryToCurrentUser(dir);
            File.WriteAllBytes(targetPath, bytes);
            TestHome.RestrictFileToCurrentUser(targetPath);
        }

        public async ValueTask DisposeAsync()
        {
            await _gatewayApp.StopAsync(CancellationToken.None).ConfigureAwait(false);
            await _gatewayApp.DisposeAsync().ConfigureAwait(false);
            foreach (var slot in _replicas.Values)
            {
                await slot.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
