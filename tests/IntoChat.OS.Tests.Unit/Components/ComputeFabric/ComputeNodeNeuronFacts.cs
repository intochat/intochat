using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.ComputeFabric;
using IntoChat.ComputeFabric.Domain;
using IntoChat.ComputeFabric.Domain.Backends;
using IntoChat.Mesh;
using IntoChat.OS;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Flutter.Compute;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.OS.Tests.Unit.Components.ComputeFabric;

/// <summary>
/// Unit verification for <see cref="ComputeNodeNeuron"/>, <see cref="ThermalBatteryGate"/>,
/// <see cref="NvmlAndPowerTelemetryProbe"/>, <see cref="HardwareProbe"/>, <see cref="LocalPriorityScheduler"/>,
/// <see cref="VoiceCallPreemptionObserver"/>, <see cref="ComputeWaterfallRouter"/>, and <c>Settings -&gt; Devices</c> (#889–#892, #899–#901, #903, #904, #917).
/// </summary>
public sealed class ComputeNodeNeuronFacts
{
    private static readonly BrainId OwnerBrain = new("local");

    [Fact]
    public async Task ComputeNodeNeuronEnforcesOwnerAuthorityAndPersistsSharePolicyAndPairedNodesOnTestOS()
    {
        var probe = new NvmlAndPowerTelemetryProbe(
            gpuOverride: static () => new GpuLiveTelemetry("RTX 5090", 32L << 30, 4L << 30, 52, 95.0, IsSleepingD3Cold: false),
            powerOverride: static () => new PowerSupplyTelemetry(OnAcPower: true, BatteryPercent: null, IsDischarging: false));
        var gate = new ThermalBatteryGate(probe);
        var scheduler = new LocalPriorityScheduler(gate);
        var jail = new GpuNamespaceJailManager(new StubConfinedProcessRunner());
        var pairBackend = new NvidiaPairClusterBackend(
            jail,
            scheduler,
            gate,
            Egress.Standalone(EgressPolicy.LoopbackAllowed, EgressHost.OwnMachine));

        await using var services = new ServiceCollection()
            .AddSingleton(gate)
            .AddSingleton(scheduler)
            .AddSingleton(pairBackend)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<ComputeNodeNeuron>();

        var ownerCaller = TestCallers.Stand(os.Edge.Person("local", "local", OwnerBrain), Standing.Owner);
        IComputeNode node;
        using (os.Edge.Enter(ownerCaller))
        {
            node = os.Get<IComputeNode>(new NeuronId(OwnerBrain, IComputeNode.ModuleId, IComputeNode.DefaultKey));
        }

        // Unauthenticated mutation without ambient owner caller fails closed
        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
            await node.UpdateSharePolicy(new GpuSharePolicy(AllowPersonalPairCluster: true, AllowMeshFriendLending: true)));

        // Non-owner Member standing or foreign brain owner also fails RequireOwnerOrModule!
        var memberCaller = TestCallers.Stand(os.Edge.Person("bob", "bob", OwnerBrain), Standing.Member);
        using (os.Edge.Enter(memberCaller))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
                await node.UpdateSharePolicy(new GpuSharePolicy(AllowPersonalPairCluster: true, AllowMeshFriendLending: true)));
        }

        using (os.Edge.Enter(TestCallers.Stand(os.Edge.Person("stranger", "stranger", new BrainId("stranger-brain")), Standing.Owner)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
                await node.UpdateSharePolicy(new GpuSharePolicy(AllowPersonalPairCluster: true, AllowMeshFriendLending: true)));
        }

        using var ownerScope = os.Edge.Enter(ownerCaller);

        var initial = await node.Read();
        Assert.True(initial.SharePolicy.AllowPersonalPairCluster);
        Assert.False(initial.SharePolicy.AllowMeshFriendLending);

        var updated = await node.UpdateSharePolicy(new GpuSharePolicy(
            AllowPersonalPairCluster: true,
            AllowMeshFriendLending: true,
            MinBatteryPercentOnUnplugged: 45,
            MaxGpuTemperatureCelsius: 81,
            ReservedOwnerVramBytes: 4L * 1024 * 1024 * 1024,
            PauseDuringOwnerVoiceCall: true));

        Assert.True(updated.SharePolicy.AllowMeshFriendLending);
        Assert.Equal(45, updated.SharePolicy.MinBatteryPercentOnUnplugged);
        Assert.Equal(81, updated.SharePolicy.MaxGpuTemperatureCelsius);

        var ticket = await node.StartNvidiaPairPinPairing("Home RTX 5090 Rig");
        Assert.Equal(6, ticket.SixDigitPin.Length);

        var withPair = await node.CompleteNvidiaPairPinPairing(
            "http://[fd7a:6963:1020:3040:5060:7080:90a0:b0c0]:11434",
            ticket.SixDigitPin,
            ["qwen3.5:32b"]);
        var pairedNode = Assert.Single(withPair.PairNodes);
        Assert.Equal("Home RTX 5090 Rig", pairedNode.ClusterLabel);

        await node.RecordLendedTokens(512);
        var afterTokens = await node.Read();
        Assert.Equal(512, afterTokens.TotalLendedTokens);

        var afterRemove = await node.RemovePairedNode(pairedNode.NodeId);
        Assert.Empty(afterRemove.PairNodes);
    }

    [Fact]
    public void SettingsDevicesSectionRendersSovereignComputeFabricNvidiaPairPinAndMeshPeerControls()
    {
        var now = new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);
        var fabricSnapshot = new ComputeFabricSnapshot(
            SharePolicy: new GpuSharePolicy(AllowPersonalPairCluster: true, AllowMeshFriendLending: true),
            Telemetry: new ThermalBatterySnapshot(
                GpuName: "NVIDIA GeForce RTX 5080 Laptop GPU",
                TotalVramBytes: 16L * 1024 * 1024 * 1024,
                UsedVramBytes: 4L * 1024 * 1024 * 1024,
                TemperatureCelsius: 61,
                PowerDrawWatts: 74.5,
                IsSleepingD3Cold: false,
                OnAcPower: true,
                BatteryPercent: 95,
                IsDischarging: false),
            PairNodes:
            [
                new PairedPersonalGpuNode("pair-rtx5090", "Studio RTX 5090", "http://[fd7a:6963::1]:11434", now, ["qwen3.5:72b"]),
            ],
            OwnerVoiceCallActive: false,
            ExternalLendingAdmitted: true,
            LendingPauseReason: null,
            TotalLendedTokens: 12_400);

        var state = new SettingsAppState
        {
            Section = "devices",
            Devices = new DevicesSettingsState
            {
                ComputeFabric = fabricSnapshot,
                MeshStatus = new MeshStatusSnapshot(
                    RevocationEpoch: 3,
                    Peers:
                    [
                        new MeshPeerTarget("brain-friend-bob", "https://[fd7a:6963::2]:7443", "spki", [MeshScopes.ComputeLlm], 0, 60),
                    ],
                    LastReplicatedSequence: 7),
                ActivePairPinTicket = new NvidiaPairPinTicket("t-1", "Studio RTX 5090", "482910", now.AddMinutes(5)),
            },
        };

        var ctx = new SettingsContext(
            state,
            state.General,
            new SettingsChildren(
                (k, _) => new Text(k),
                (k, _) => new Text(k),
                (k, _) => new Text(k),
                (k, _) => new Text(k)));

        var node = new DevicesSection().Render("devices", ctx);
        var json = JsonSerializer.Serialize(node, RuntimeProtocol.OptionsFor(typeof(Node)));

        Assert.Contains("sovereign-compute-fabric", json, StringComparison.Ordinal);
        Assert.Contains("NVIDIA GeForce RTX 5080 Laptop GPU", json, StringComparison.Ordinal);
        Assert.Contains("482910", json, StringComparison.Ordinal);
        Assert.Contains("settings:compute:toggle-pair", json, StringComparison.Ordinal);
        Assert.Contains("settings:compute:toggle-mesh-friends", json, StringComparison.Ordinal);
        Assert.Contains("settings:compute:remove-pair:pair-rtx5090", json, StringComparison.Ordinal);
        Assert.Contains("settings:compute:revoke-mesh:brain-friend-bob", json, StringComparison.Ordinal);
    }

    [Fact]
    public void SysfsD3ColdProbeDetectsSuspendedNvidiaLaptopGpuWithoutTouchingNvmlAndReadsLinuxPowerSupply()
    {
        var root = Directory.CreateTempSubdirectory("intochat-d3cold-sysfs-").FullName;
        try
        {
            var pciRoot = Path.Combine(root, "pci");
            var procNvidia = Path.Combine(root, "proc_nvidia");
            var powerRoot = Path.Combine(root, "power_supply");

            var bdf = OperatingSystem.IsWindows() ? "0000_01_00.0" : "0000:01:00.0";
            Directory.CreateDirectory(Path.Combine(pciRoot, bdf, "power"));
            File.WriteAllText(Path.Combine(pciRoot, bdf, "vendor"), "0x10de\n");
            File.WriteAllText(Path.Combine(pciRoot, bdf, "class"), "0x030200\n");
            File.WriteAllText(Path.Combine(pciRoot, bdf, "power", "runtime_status"), "suspended\n");

            Directory.CreateDirectory(Path.Combine(procNvidia, bdf));
            File.WriteAllText(Path.Combine(procNvidia, bdf, "information"), "Model: \t\t NVIDIA GeForce RTX 4070 Laptop GPU\nIRQ: \t\t 178\n");

            Assert.True(NvmlAndPowerTelemetryProbe.TryDetectSleepingLinuxNvidiaD3Cold(pciRoot, procNvidia, out var sleeping));
            Assert.NotNull(sleeping);
            Assert.True(sleeping!.IsSleepingD3Cold);
            Assert.Equal("NVIDIA GeForce RTX 4070 Laptop GPU", sleeping.Name);
            Assert.Equal(0, sleeping.PowerDrawWatts);

            // Synthetic discharging laptop battery at 39%
            Directory.CreateDirectory(Path.Combine(powerRoot, "AC0"));
            File.WriteAllText(Path.Combine(powerRoot, "AC0", "type"), "Mains\n");
            File.WriteAllText(Path.Combine(powerRoot, "AC0", "online"), "0\n");

            Directory.CreateDirectory(Path.Combine(powerRoot, "BAT0"));
            File.WriteAllText(Path.Combine(powerRoot, "BAT0", "type"), "Battery\n");
            File.WriteAllText(Path.Combine(powerRoot, "BAT0", "capacity"), "39\n");
            File.WriteAllText(Path.Combine(powerRoot, "BAT0", "status"), "Discharging\n");

            var power = NvmlAndPowerTelemetryProbe.ReadLinuxSysfsPowerSupply(powerRoot);
            Assert.False(power.OnAcPower);
            Assert.True(power.IsDischarging);
            Assert.Equal(39, power.BatteryPercent);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LinuxHardwareProbeDetectsVulkanRenderNodeNpuAndArm64UnifiedMemory75PercentBudget()
    {
        var root = Directory.CreateTempSubdirectory("intochat-hwprobe-linux-").FullName;
        try
        {
            var drmRoot = Path.Combine(root, "drm");
            var accelRoot = Path.Combine(root, "accel");
            Directory.CreateDirectory(Path.Combine(drmRoot, "renderD128"));
            Directory.CreateDirectory(Path.Combine(drmRoot, "card0", "device"));
            Directory.CreateDirectory(accelRoot);
            File.WriteAllText(Path.Combine(accelRoot, "accel0"), string.Empty);

            var ram16GiB = 16L * 1024 * 1024 * 1024;
            var (vramBytes, accelerators) = HardwareProbe.ProbeLinuxAcceleratorsAndVram(
                ramBytes: ram16GiB,
                logger: NullLogger.Instance,
                drmRoot: drmRoot,
                pciRoot: Path.Combine(root, "no-pci"),
                procNvidiaRoot: Path.Combine(root, "no-nvidia"),
                devAccelRoot: accelRoot,
                devKfdPath: Path.Combine(root, "no-kfd"),
                hasVulkanLibraryOverride: true,
                architectureOverride: Architecture.Arm64);

            Assert.Contains(Accelerator.Vulkan, accelerators);
            Assert.Contains(Accelerator.Npu, accelerators);
            Assert.Equal(12L * 1024 * 1024 * 1024, vramBytes);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ThermalBatteryGateBlocksExternalComputeOnLowBatteryOverheatOrD3ColdWhileAlwaysAdmittingOwnerP0()
    {
        var policy = new GpuSharePolicy(
            AllowPersonalPairCluster: true,
            AllowMeshFriendLending: true,
            MinBatteryPercentOnUnplugged: 40,
            MaxGpuTemperatureCelsius: 83,
            ReservedOwnerVramBytes: 2L * 1024 * 1024 * 1024);

        // Case 1: Battery at 39% discharging -> rejects P2/P3, admits Owner P0!
        var lowBatteryGate = new ThermalBatteryGate(new NvmlAndPowerTelemetryProbe(
            gpuOverride: static () => new GpuLiveTelemetry("RTX 4080", 16L << 30, 4L << 30, 65, 60, IsSleepingD3Cold: false),
            powerOverride: static () => new PowerSupplyTelemetry(OnAcPower: false, BatteryPercent: 39, IsDischarging: true)));

        Assert.False(lowBatteryGate.CanAdmit(ComputePriority.PersonalPairCluster, policy, out _, out var battReason));
        Assert.Contains("39%", battReason, StringComparison.Ordinal);
        Assert.False(lowBatteryGate.CanAdmit(ComputePriority.ExternalMeshGrant, policy, out _, out _));
        Assert.True(lowBatteryGate.CanAdmit(ComputePriority.OwnerInteractiveVoice, policy, out _, out _));

        // Case 2: GPU at 84°C -> rejects P2/P3, admits Owner P0!
        var hotGate = new ThermalBatteryGate(new NvmlAndPowerTelemetryProbe(
            gpuOverride: static () => new GpuLiveTelemetry("RTX 4080", 16L << 30, 4L << 30, 84, 175, IsSleepingD3Cold: false),
            powerOverride: static () => new PowerSupplyTelemetry(OnAcPower: true, BatteryPercent: 100, IsDischarging: false)));

        Assert.False(hotGate.CanAdmit(ComputePriority.ExternalMeshGrant, policy, out _, out var hotReason));
        Assert.Contains("84°C", hotReason, StringComparison.Ordinal);
        Assert.True(hotGate.CanAdmit(ComputePriority.OwnerInteractiveVoice, policy, out _, out _));

        // Case 3: Sleeping D3cold on battery -> refuses external wakeup, admits Owner P0!
        var sleepingGate = new ThermalBatteryGate(new NvmlAndPowerTelemetryProbe(
            gpuOverride: static () => new GpuLiveTelemetry("RTX 4070 Laptop", 0, 0, 0, 0, IsSleepingD3Cold: true),
            powerOverride: static () => new PowerSupplyTelemetry(OnAcPower: false, BatteryPercent: 85, IsDischarging: true)));

        Assert.False(sleepingGate.CanAdmit(ComputePriority.PersonalPairCluster, policy, out _, out var d3Reason));
        Assert.Contains("D3cold", d3Reason, StringComparison.Ordinal);
        Assert.True(sleepingGate.CanAdmit(ComputePriority.OwnerInteractiveVoice, policy, out _, out _));
    }

    [Fact]
    public async Task LocalPrioritySchedulerPreemptsExternalComputeForOwnerVoiceAndAutoExpiresAbandonedVoiceLeaseAfter30s()
    {
        var ct = TestContext.Current.CancellationToken;
        var gate = new ThermalBatteryGate(new NvmlAndPowerTelemetryProbe(
            gpuOverride: static () => new GpuLiveTelemetry("RTX 5090", 32L << 30, 4L << 30, 55, 110, IsSleepingD3Cold: false),
            powerOverride: static () => new PowerSupplyTelemetry(OnAcPower: true, BatteryPercent: null, IsDischarging: false)));

        var scheduler = new LocalPriorityScheduler(gate, maxConcurrentGpuSlots: 1)
        {
            ActivePolicy = new GpuSharePolicy(AllowPersonalPairCluster: true, AllowMeshFriendLending: true, PauseDuringOwnerVoiceCall: true),
        };

        // 1. P3 Friend Mesh lease is currently running on the single GPU slot
        var p3Lease = await scheduler.AcquireAsync(ComputePriority.ExternalMeshGrant, ct: ct);
        Assert.False(p3Lease.ExecutionToken.IsCancellationRequested);

        // 2. Owner P0 Interactive Voice turn arrives -> immediately preempts P3 and acquires slot without waiting!
        using (var p0Lease = await scheduler.AcquireAsync(ComputePriority.OwnerInteractiveVoice, ct: ct))
        {
            Assert.True(p3Lease.WasPreemptedByOwner);
            Assert.True(p3Lease.ExecutionToken.IsCancellationRequested);
            p3Lease.Dispose();

            // New external P2/P3 attempts while P0 is active throw ComputePreemptedException
            await Assert.ThrowsAsync<ComputePreemptedException>(async () =>
                await scheduler.AcquireAsync(ComputePriority.PersonalPairCluster, ct: ct));
        }

        // 3. Priority queue ordering: saturate slot with OwnerBackground (P1), enqueue P3, P2, and P1 -> dequeues P1, then P2, then P3
        var blocker = await scheduler.AcquireAsync(ComputePriority.OwnerBackground, ct: ct);
        var waitP3 = scheduler.AcquireAsync(ComputePriority.ExternalMeshGrant, ct: ct).AsTask();
        var waitP2 = scheduler.AcquireAsync(ComputePriority.PersonalPairCluster, ct: ct).AsTask();
        var waitP1 = scheduler.AcquireAsync(ComputePriority.OwnerBackground, ct: ct).AsTask();

        blocker.Dispose();
        using (var next1 = await waitP1)
        {
            Assert.Equal(ComputePriority.OwnerBackground, next1.Priority);
            Assert.False(waitP2.IsCompleted);
        }

        using (var next2 = await waitP2)
        {
            Assert.Equal(ComputePriority.PersonalPairCluster, next2.Priority);
            Assert.False(waitP3.IsCompleted);
        }

        using (var next3 = await waitP3)
        {
            Assert.Equal(ComputePriority.ExternalMeshGrant, next3.Priority);
        }

        // 4. VoiceCallPreemptionObserver 30s TTL lease rule: abandoned WebSocket voice call auto-releases after 30s
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero));
        var observer = new VoiceCallPreemptionObserver(scheduler, clock, TimeSpan.FromSeconds(30));
        _ = observer.BeginOrRenewCallSession("abandoned-talk-ws-1");
        Assert.True(scheduler.IsOwnerVoiceCallActive);

        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.False(observer.EvaluateExpiredLeases());
        Assert.False(scheduler.IsOwnerVoiceCallActive);

        using var resumedExternal = await scheduler.AcquireAsync(ComputePriority.ExternalMeshGrant, ct: ct);
        Assert.False(resumedExternal.WasPreemptedByOwner);
    }

    [Fact]
    public async Task ComputeWaterfallRouterFailsOverAtStep0NeverMidSentenceAndCapsOnlyPaidTier2CloudWhenBudgetExceeded()
    {
        var ct = TestContext.Current.CancellationToken;
        var overBudgetState = new ComputeState(
            SpentMicros: 55_000_000,         // $55.00 -> BudgetExceeded == true!
            Since: DateTimeOffset.UtcNow,
            Rows: [],
            MonthlyBudgetMicros: 50_000_000); // $50.00
        Assert.True(overBudgetState.BudgetExceeded);

        // 1. Even when Paid Tier-2 Cloud budget is exceeded ($55 > $50), offline Tier 0 fails over at step-0 to Tier 1 ($0 PAIR/Mesh) and SUCCEEDS!
        var offlineTier0 = new StubComputeBackend(
            ComputeBackendKind.JailedLocalGpu,
            streamFactory: static () => ThrowBeforeFirstToken());
        var healthyTier1Pair = new StubComputeBackend(
            ComputeBackendKind.NvidiaPairCluster,
            streamFactory: static () => StreamTokens("Sovereign ", "RTX ", "PAIR ($0)"));
        var cloudRoute = new StubCloudDeviceRoute("Paid Cloud Enclave");

        var routerWithTier1 = new ComputeWaterfallRouter(
            tier0LocalGpu: offlineTier0,
            tier1PersonalPair: healthyTier1Pair,
            tier1SovereignMesh: null,
            tier2CloudRelayRoute: cloudRoute,
            budgetReader: (_, _) => ValueTask.FromResult<ComputeState?>(overBudgetState));

        using var client1 = routerWithTier1.CreateUnifiedWaterfallClient(OwnerBrain, "qwen3.5");
        var resp1 = await client1.GetResponseAsync([new ChatMessage(ChatRole.User, "Hello")], cancellationToken: ct);
        Assert.Equal("Sovereign RTX PAIR ($0)", resp1.Text);
        Assert.Equal(0, cloudRoute.InvocationCount);

        // 2. When BOTH Tier 0 and Tier 1 are offline AND Paid Tier-2 budget is exceeded, Tier 2 throws MonthlyComputeBudgetExceededException!
        var offlineTier1 = new StubComputeBackend(
            ComputeBackendKind.NvidiaPairCluster,
            streamFactory: static () => ThrowBeforeFirstToken());
        var routerAllFreeOffline = new ComputeWaterfallRouter(
            tier0LocalGpu: offlineTier0,
            tier1PersonalPair: offlineTier1,
            tier1SovereignMesh: null,
            tier2CloudRelayRoute: cloudRoute,
            budgetReader: (_, _) => ValueTask.FromResult<ComputeState?>(overBudgetState));

        using var clientOverBudget = routerAllFreeOffline.CreateUnifiedWaterfallClient(OwnerBrain, "qwen3.5");
        await Assert.ThrowsAsync<MonthlyComputeBudgetExceededException>(async () =>
            await clientOverBudget.GetResponseAsync([new ChatMessage(ChatRole.User, "Hello")], cancellationToken: ct));
        Assert.Equal(0, cloudRoute.InvocationCount);

        // 3. No mid-sentence failover: if Tier 0 emits token #1 and then drops, it surfaces the error rather than splicing Tier 1/2 mid-sentence!
        var midStreamDropTier0 = new StubComputeBackend(
            ComputeBackendKind.JailedLocalGpu,
            streamFactory: static () => EmitOneTokenThenFail("Partial sentence..."));
        var routerMidDrop = new ComputeWaterfallRouter(
            tier0LocalGpu: midStreamDropTier0,
            tier1PersonalPair: healthyTier1Pair,
            tier2CloudRelayRoute: cloudRoute);

        using var clientMidDrop = routerMidDrop.CreateUnifiedWaterfallClient(OwnerBrain, "qwen3.5");
        await Assert.ThrowsAsync<HttpRequestException>(async () =>
            await clientMidDrop.GetResponseAsync([new ChatMessage(ChatRole.User, "Hello")], cancellationToken: ct));

        // 4. Within budget ($10 / $50), offline free tiers cleanly fall back to Tier-2 Cloud!
        var underBudget = overBudgetState with { SpentMicros = 10_000_000 };
        var routerUnderBudget = new ComputeWaterfallRouter(
            tier0LocalGpu: offlineTier0,
            tier1PersonalPair: offlineTier1,
            tier2CloudRelayRoute: cloudRoute,
            budgetReader: (_, _) => ValueTask.FromResult<ComputeState?>(underBudget));

        using var clientCloudOk = routerUnderBudget.CreateUnifiedWaterfallClient(OwnerBrain, "claude-opus");
        var cloudResp = await clientCloudOk.GetResponseAsync([new ChatMessage(ChatRole.User, "Hello")], cancellationToken: ct);
        Assert.Equal("Paid Cloud Enclave", cloudResp.Text);
        Assert.Equal(1, cloudRoute.InvocationCount);
    }

    [Fact]
    public void DevicesOptionsDefaultsFoundryLocalToDisabledOnNonWindowsAndValidatesCleanly()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection([]).Build();
        var services = new ServiceCollection();
        DevicesModule.ConfigureServices(services, config);
        using var sp = services.BuildServiceProvider();
        var opts = sp.GetRequiredService<IOptions<DevicesOptions>>().Value;

        if (!OperatingSystem.IsWindows())
        {
            Assert.False(opts.FoundryLocal.Enabled);
        }
    }

    private static async IAsyncEnumerable<string> ThrowBeforeFirstToken([EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        ct.ThrowIfCancellationRequested();
        throw new DeviceUnavailableException("Local GPU offline.");
#pragma warning disable CS0162
        yield break;
#pragma warning restore CS0162
    }

    private static async IAsyncEnumerable<string> StreamTokens(params string[] chunks)
    {
        await Task.CompletedTask;
        foreach (var c in chunks)
        {
            yield return c;
        }
    }

    private static async IAsyncEnumerable<string> EmitOneTokenThenFail()
    {
        await Task.CompletedTask;
        yield return "FirstToken";
        throw new HttpRequestException("Mid-stream GPU worker crash.");
    }

    private static IAsyncEnumerable<string> EmitOneTokenThenFail(string _) => EmitOneTokenThenFail();

    private sealed class StubComputeBackend(
        ComputeBackendKind kind,
        Func<IAsyncEnumerable<string>> streamFactory) : IComputeBackend
    {
        public ComputeBackendKind Kind => kind;

        public ValueTask<ComputeBackendHealth> ProbeAsync(CancellationToken ct = default)
            => ValueTask.FromResult(new ComputeBackendHealth(kind, Reachable: true, "http://10.254.0.2:11434", ["qwen3.5"]));

        public Task<ComputeExecutionResult> ExecuteAsync(ComputeWorkItem item, CancellationToken ct = default)
            => Task.FromResult(new ComputeExecutionResult(item.RequestId, kind, "ok", null, 4, 4));

        public IAsyncEnumerable<string> StreamTextAsync(ComputeWorkItem item, CancellationToken ct = default)
            => streamFactory();
    }

    private sealed class StubCloudDeviceRoute(string replyText) : IDeviceChatRoute
    {
        public int InvocationCount { get; private set; }

        public Task<ModelCard[]> Models(BrainId owner, CancellationToken ct = default)
            => Task.FromResult<ModelCard[]>([]);

        public Task<IChatClient?> Chat(BrainId owner, DeviceModelRef model, CancellationToken ct = default)
        {
            InvocationCount++;
            return Task.FromResult<IChatClient?>(new FixedTextChatClient(replyText));
        }
    }

    private sealed class FixedTextChatClient(string replyText) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, replyText)));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            cancellationToken.ThrowIfCancellationRequested();
            yield return new ChatResponseUpdate(ChatRole.Assistant, replyText);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private sealed class StubConfinedProcessRunner : IConfinedProcessRunner
    {
        public Task<ConfinedProcessResult> RunAsync(ConfinementSpec spec, CancellationToken cancellationToken = default)
            => Task.FromResult(new ConfinedProcessResult(0, string.Empty, string.Empty, TimedOut: false, TimeSpan.Zero, ConfinementMode.JobObject));

        public ConfinedProcessSession StartSession(ConfinementSpec spec)
            => throw new NotSupportedException();
    }
}
