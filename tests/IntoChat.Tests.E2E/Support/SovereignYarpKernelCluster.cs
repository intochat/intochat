using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using IntoChat.Testing.Orleans;
using IntoChat.Testing;
using IntoChat.Aspire.Hosting;
using IntoChat.Release.Hosting;
using IntoChat.Boot.Contracts;
using IntoChat.Sdk.Cloud.Boot;
using IntoChat.Host.Configuration;
using IntoChat.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.LoadBalancing;

namespace IntoChat.Tests.E2E.Support;

internal sealed record McpLoadMetrics(
    int TotalRequests,
    int SucceededRequests,
    int FailedRequests,
    IReadOnlyList<string> Errors);

internal sealed record SovereignRollExecutionResult(
    bool Succeeded,
    string Summary,
    IReadOnlyList<string> RestartOrder,
    int TotalMcpRequests,
    int FailedMcpRequests);

internal sealed class SovereignRollingOperator(
    SovereignYarpKernelCluster cluster,
    string sourceBuildDir,
    string? poisonOsBRevision = null) : IRollingReplicaOperator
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
            var dir = Path.GetDirectoryName(osBBin)!;
            var runtimeConfig = Path.Combine(dir, "IntoChat.Kernel.runtimeconfig.json");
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
        var readyUrl = $"{gatewayBaseUrl.TrimEnd('/')}{KernelGatewayHosting.InstancePath(instanceName)}";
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

internal sealed class SovereignYarpKernelCluster : IAsyncDisposable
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
        public string? PresenceToken { get; set; }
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
                    catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or TimeoutException or InvalidOperationException)
                    {
                        _ = ex;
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

    private sealed class OutputTail
    {
        private const int MaxLines = 60;
        private readonly Queue<string> _lines = new();

        public void Add(string? line)
        {
            if (line is null) { return; }
            lock (_lines)
            {
                _lines.Enqueue(line);
                if (_lines.Count > MaxLines) { _ = _lines.Dequeue(); }
            }
        }

        public override string ToString()
        {
            lock (_lines) { return string.Join('\n', _lines); }
        }
    }

    private SovereignYarpKernelCluster(string stagingRoot, WebApplication gatewayApp, Uri gatewayUri, Dictionary<string, ReplicaSlot> replicas)
    {
        _stagingRoot = stagingRoot;
        _gatewayApp = gatewayApp;
        GatewayUri = gatewayUri;
        _replicas = replicas;
    }

    public Uri GatewayUri { get; }

    public int GetProcessId(string instanceName)
        => _replicas[instanceName].Process?.Id ?? -1;

    public static string ResolveKernelBuildDirectory(string repoRoot)
    {
        var artifactsDir = Path.Combine(repoRoot, "artifacts", "bin", "IntoChat.Kernel", "release");
        if (Directory.Exists(artifactsDir) && File.Exists(Path.Combine(artifactsDir, StagedKernelStore.KernelAssemblyName)))
        {
            return artifactsDir;
        }

        return StagedKernelStore.FindDefaultBuildOutputDirectory(repoRoot)
            ?? throw new DirectoryNotFoundException("Could not resolve IntoChat.Kernel build output directory.");
    }

    public static async Task<McpLoadMetrics> RunContinuousMcpLoadAsync(HttpClient client, int workerCount, CancellationToken ct)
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
                catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException or InvalidOperationException or TaskCanceledException)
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

        var workers = Enumerable.Range(0, workerCount).Select(WorkerAsync).ToArray();
        await Task.WhenAll(workers).ConfigureAwait(false);
        return new McpLoadMetrics(total, ok, failed, [.. errors]);
    }

    public static async Task<SovereignRollExecutionResult> ExecuteZeroDowntimeRollAsync(
        string repoRoot,
        TimeSpan replicaTimeout,
        CancellationToken ct)
    {
        var sourceBuildDir = ResolveKernelBuildDirectory(repoRoot);
        using var stagingHome = new TestHome("ic-m10-roll-");
        var stagingRoot = Path.Combine(stagingHome.Path, "repo");
        var rev1Staged = StagedKernelStore.StageRevision(stagingRoot, "rev-1111111", sourceBuildDir, ["os-a", "os-b"]);
        var now = DateTimeOffset.UtcNow;
        StagedKernelStore.UpdateInstancePointer(stagingRoot, "os-a", "rev-1111111", rev1Staged["os-a"], null, now);
        StagedKernelStore.UpdateInstancePointer(stagingRoot, "os-b", "rev-1111111", rev1Staged["os-b"], null, now);

        await using var cluster = await StartAsync(stagingRoot, ct).ConfigureAwait(false);
        var op = new SovereignRollingOperator(cluster, sourceBuildDir);
        var coordinator = new RollingKernelUpgradeCoordinator(op);

        using var trafficClient = new HttpClient { BaseAddress = cluster.GatewayUri, Timeout = TimeSpan.FromSeconds(10) };
        using var loadCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var loadTask = RunContinuousMcpLoadAsync(trafficClient, workerCount: 1, loadCts.Token);

        RollingKernelUpgradeReport report;
        try
        {
            report = await coordinator.ExecuteAsync(
                stagingRoot,
                cluster.GatewayUri.ToString().TrimEnd('/'),
                ["os-a", "os-b"],
                candidateRevision: "rev-2222222",
                replicaTimeout: replicaTimeout,
                drainDelay: KernelGatewayHosting.DrainDelay,
                cancellationToken: ct).ConfigureAwait(false);
        }
        finally
        {
            await loadCts.CancelAsync().ConfigureAwait(false);
        }

        var metrics = await loadTask.ConfigureAwait(false);
        return new SovereignRollExecutionResult(report.Succeeded, report.Summary, op.RestartOrder, metrics.TotalRequests, metrics.FailedRequests);
    }

    public static async Task<SovereignYarpKernelCluster> StartAsync(string stagingRoot, CancellationToken ct)
    {
        var portsA = PortReservation.ReservePair();
        var portsB = PortReservation.ReservePair();
        var portA = portsA.HttpPort;
        var portB = portsB.HttpPort;

        var replicas = new Dictionary<string, ReplicaSlot>(StringComparer.Ordinal)
        {
            ["os-a"] = new("os-a", portA, new TestHome("ic-osa-"), portsA),
            ["os-b"] = new("os-b", portB, new TestHome("ic-osb-"), portsB),
        };

        WebApplication? gateway = null;
        try
        {
            foreach (var slot in replicas.Values)
            {
                await StartReplicaProcessAsync(stagingRoot, slot, awaitReady: true, ct).ConfigureAwait(false);
            }

            gateway = await StartYarpGatewayAsync(portA, portB, ct).ConfigureAwait(false);
            var gatewayAddress = gateway.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!
                .Addresses
                .First();
            var gatewayUri = new Uri(gatewayAddress, UriKind.Absolute);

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
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                    {
                        return false;
                    }
                },
                timeout: TimeSpan.FromSeconds(20),
                message: "YARP gateway did not report both os-a and os-b healthy.",
                ct: ct).ConfigureAwait(false);

            return new SovereignYarpKernelCluster(stagingRoot, gateway, gatewayUri, replicas);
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
        if (slot.Process is { HasExited: false })
        {
            using (var direct = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{slot.HttpPort}"), Timeout = TimeSpan.FromSeconds(5) })
            {
                if (!string.IsNullOrEmpty(slot.PresenceToken))
                {
                    direct.DefaultRequestHeaders.Add(PresenceProof.HeaderName, slot.PresenceToken);
                }
                using var drainResp = await direct.PostAsync("/drain", null, ct).ConfigureAwait(false);
                Assert.Equal(HttpStatusCode.Accepted, drainResp.StatusCode);
            }

            using var gw = new HttpClient { BaseAddress = GatewayUri, Timeout = TimeSpan.FromSeconds(3) };
            await AsyncWait.EventuallyAsync(
                async () =>
                {
                    try
                    {
                        using var r = await gw.GetAsync(KernelGatewayHosting.InstancePath(instanceName), ct).ConfigureAwait(false);
                        return r.StatusCode != HttpStatusCode.OK;
                    }
                    catch (HttpRequestException)
                    {
                        return true;
                    }
                    catch (TaskCanceledException)
                    {
                        return false;
                    }
                },
                timeout: TimeSpan.FromSeconds(10),
                message: $"YARP did not mark draining replica '{instanceName}' unhealthy within 10s.",
                ct: ct).ConfigureAwait(false);
        }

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
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var presenceHash = PresenceProof.ComputeTokenHash(presenceToken);
        slot.PresenceToken = presenceToken;
        WriteRestrictedFile(slot.Home.PresenceFilePath, Encoding.UTF8.GetBytes(presenceToken));

        var configRoot = new JsonObject
        {
            ["IntoChatOS"] = new JsonObject
            {
                ["Platform"] = new JsonObject { ["Storage"] = new JsonObject { ["MasterKey"] = masterKey } },
                ["Auth"] = new JsonObject { ["PresenceTokenFile"] = slot.Home.PresenceFilePath, ["PresenceTokenHash"] = presenceHash },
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
        psi.Environment["IntoChatOS__Http__DrainDelay"] = KernelGatewayHosting.DrainDelay.ToString("c");
        psi.Environment["IntoChatOS__OrleansDashboard__Enabled"] = "false";
        psi.Environment["OrleansDashboard__Enabled"] = "false";
        psi.Environment["IntoChatOS__Modules__sandbox__Enabled"] = "false";
        psi.Environment["IntoChatOS__Modules__devices__Options__FoundryLocal__Enabled"] = "false";
        psi.Environment["IntoChatOS__Modules__devices__Options__Ollama__Enabled"] = "false";
        psi.Environment[TopologyContext.SiloPortKey.Replace(":", "__", StringComparison.Ordinal)] = slot.OrleansPorts.SiloPort.ToString(CultureInfo.InvariantCulture);
        psi.Environment[TopologyContext.GatewayPortKey.Replace(":", "__", StringComparison.Ordinal)] = slot.OrleansPorts.GatewayPort.ToString(CultureInfo.InvariantCulture);

        slot.OrleansPorts.ReleaseForBind();
        var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start replica '{slot.Name}'.");
        var output = new OutputTail();
        proc.OutputDataReceived += (_, e) => output.Add(e.Data);
        proc.ErrorDataReceived += (_, e) => output.Add(e.Data);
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
                        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
                        throw new InvalidOperationException($"Replica '{slot.Name}' exited early with code {proc.ExitCode}. Its last output:\n{output}");
                    }

                    try
                    {
                        using var ready = await direct.GetAsync("/ready", ct).ConfigureAwait(false);
                        return ready.StatusCode == HttpStatusCode.OK;
                    }
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                    {
                        return false;
                    }
                },
                timeout: TimeSpan.FromSeconds(45),
                message: $"Replica '{slot.Name}' did not become ready within 45s.",
                ct: ct).ConfigureAwait(false);
        }
    }

    private static async Task<WebApplication> StartYarpGatewayAsync(int portA, int portB, CancellationToken ct)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var healthCheck = new HealthCheckConfig
        {
            Active = new ActiveHealthCheckConfig
            {
                Enabled = true,
                Path = KernelGatewayHosting.HealthPath,
                Policy = "ConsecutiveFailures",
                Interval = TimeSpan.FromMilliseconds(500),
                Timeout = KernelGatewayHosting.ProbeTimeout,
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
                HealthCheck = healthCheck with { AvailableDestinationsPolicy = "HealthyAndUnknown" },
                Destinations = new Dictionary<string, DestinationConfig>(StringComparer.OrdinalIgnoreCase) { ["os-a"] = new() { Address = $"http://127.0.0.1:{portA}" } },
            },
            new ClusterConfig
            {
                ClusterId = "os-b",
                HealthCheck = healthCheck with { AvailableDestinationsPolicy = "HealthyAndUnknown" },
                Destinations = new Dictionary<string, DestinationConfig>(StringComparer.OrdinalIgnoreCase) { ["os-b"] = new() { Address = $"http://127.0.0.1:{portB}" } },
            },
        };

        var routes = new[]
        {
            new RouteConfig { RouteId = "catch-all", ClusterId = "os-all", Order = 100, Match = new RouteMatch { Path = "/{**catch-all}" } },
            new RouteConfig { RouteId = "front-ready", ClusterId = "os-all", Order = 10, Match = new RouteMatch { Path = HostProbePaths.Ready }, Transforms = [new Dictionary<string, string> { ["PathSet"] = HostProbePaths.Alive }] },
            new RouteConfig { RouteId = "instance-os-a", ClusterId = "os-a", Order = 5, Match = new RouteMatch { Path = KernelGatewayHosting.InstancePath("os-a") }, Transforms = [new Dictionary<string, string> { ["PathSet"] = HostProbePaths.Alive }] },
            new RouteConfig { RouteId = "instance-os-b", ClusterId = "os-b", Order = 5, Match = new RouteMatch { Path = KernelGatewayHosting.InstancePath("os-b") }, Transforms = [new Dictionary<string, string> { ["PathSet"] = HostProbePaths.Alive }] },
        };

        builder.Services.AddReverseProxy().LoadFromMemory(routes, clusters);
        var app = builder.Build();
        app.MapReverseProxy();
        await app.StartAsync(ct).ConfigureAwait(false);
        return app;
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
