using DigitalBrain;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Kernel.Sandbox;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Link;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.OS.Modules.Workspace.Tests.Unit;

// The router's order is what keeps a host's own adapter ahead of a built-in one (EngineerBuildVerifier above all), and
// the Paired PC adapter is the first location a script is offered to.
public sealed class WorkspaceSandboxRouterFacts
{
    private static readonly BrainId Owner = new("owner");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Adapters_are_asked_paired_pc_then_local_slot_then_aca_job_whatever_the_registration_order()
    {
        var router = new WorkspaceSandboxRouter(
        [
            new Fake(WorkspaceSandboxKind.AcaJob, "aca"),
            new Fake(WorkspaceSandboxKind.LocalSlot, "local"),
            new Fake(WorkspaceSandboxKind.PairedPc, "pc"),
        ]);

        Assert.Equal(["pc", "local", "aca"], router.Adapters.Select(static a => ((Fake)a).Name));
    }

    [Fact]
    public async Task Within_one_location_the_last_registered_answers_first()
    {
        var router = new WorkspaceSandboxRouter(
        [
            new Fake(WorkspaceSandboxKind.LocalSlot, "first", runs: true, builds: true),
            new Fake(WorkspaceSandboxKind.LocalSlot, "second", runs: true, builds: true),
        ]);

        Assert.Equal("second", (await router.Run(Script(), Ct)).ExecutionTarget);
        Assert.Equal("second", router.Adapters[0] is Fake { Name: var name } ? name : null);
    }

    [Fact]
    public async Task A_location_that_answers_null_hands_the_script_to_the_next_location()
    {
        var router = new WorkspaceSandboxRouter(
        [
            new Fake(WorkspaceSandboxKind.AcaJob, "aca", runs: true),
            new Fake(WorkspaceSandboxKind.LocalSlot, "local", runs: true),
            new Fake(WorkspaceSandboxKind.PairedPc, "pc"),
        ]);

        Assert.Equal("local", (await router.Run(Script(), Ct)).ExecutionTarget);
    }

    [Fact]
    public async Task Without_a_location_that_runs_scripts_or_boots_candidates_the_router_refuses()
    {
        var router = new WorkspaceSandboxRouter([new Fake(WorkspaceSandboxKind.LocalSlot, "builds-only", builds: true)]);

        Assert.Null(router.CandidateHost);
        var run = await Assert.ThrowsAsync<InvalidOperationException>(() => router.Run(Script(), Ct));
        Assert.Contains("runs scripts", run.Message, StringComparison.Ordinal);
        var verify = await Assert.ThrowsAsync<InvalidOperationException>(
            () => router.Verify(new CandidateLiveVerificationRequest("/tmp/w", "goal", [], NoProbe), Ct));
        Assert.Contains("boots candidates", verify.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_first_location_that_boots_candidates_verifies_them()
    {
        var router = new WorkspaceSandboxRouter(
        [
            new Fake(WorkspaceSandboxKind.AcaJob, "aca", candidates: true),
            new Fake(WorkspaceSandboxKind.LocalSlot, "local"),
            new Fake(WorkspaceSandboxKind.LocalSlot, "slots", candidates: true),
        ]);

        Assert.Equal("slots", router.CandidateHost);
        Assert.Equal("slots", (await router.Verify(new CandidateLiveVerificationRequest("/tmp/w", "goal", [], NoProbe), Ct)).Summary);
    }

    [Fact]
    public void A_built_in_adapter_never_shadows_a_host_adapter_of_its_location_registered_before_or_after_it()
    {
        var hostFirst = new ServiceCollection().AddSingleton<IWorkspaceSandbox>(new Fake(WorkspaceSandboxKind.LocalSlot, "host", builds: true));
        hostFirst.AddBuiltIn<IWorkspaceSandbox, BuiltInBuild>();
        var builtInFirst = new ServiceCollection().AddBuiltIn<IWorkspaceSandbox, BuiltInBuild>();
        builtInFirst.AddSingleton<IWorkspaceSandbox>(new Fake(WorkspaceSandboxKind.LocalSlot, "host", builds: true));

        foreach (var services in new[] { hostFirst, builtInFirst })
        {
            using var provider = services.AddSingleton<WorkspaceSandboxRouter>().BuildServiceProvider();
            var router = provider.GetRequiredService<WorkspaceSandboxRouter>();
            Assert.Equal("host", Assert.IsType<Fake>(router.Adapters[0]).Name);
            Assert.IsType<BuiltInBuild>(router.Adapters[^1]);
        }
    }

    [Fact]
    public void The_engineering_stack_keeps_a_host_build_ahead_of_the_built_in_engineer_build_verifier()
    {
        var hostFirst = new ServiceCollection().AddSingleton<IWorkspaceSandbox>(new Fake(WorkspaceSandboxKind.LocalSlot, "host", builds: true));
        hostFirst.AddEngineering();
        var engineeringFirst = new ServiceCollection().AddEngineering();
        engineeringFirst.AddSingleton<IWorkspaceSandbox>(new Fake(WorkspaceSandboxKind.LocalSlot, "host", builds: true));

        foreach (var services in new[] { hostFirst, engineeringFirst })
        {
            using var provider = services.BuildServiceProvider();
            var builders = provider.GetRequiredService<WorkspaceSandboxRouter>().Adapters.Where(static a => a is Fake or EngineerBuildVerifier).ToArray();
            Assert.Equal("host", Assert.IsType<Fake>(builders[0]).Name);
            Assert.IsType<EngineerBuildVerifier>(builders[1]);
        }
    }

    [Fact]
    public void A_built_in_adapter_is_added_once_by_type_and_once_by_factory_return_type()
    {
        var byType = new ServiceCollection();
        byType.AddBuiltIn<IWorkspaceSandbox, BuiltInBuild>();
        byType.AddBuiltIn<IWorkspaceSandbox, BuiltInBuild>();
        byType.AddBuiltIn<IWorkspaceSandbox, BuiltInBuild>(static _ => new BuiltInBuild());

        var byFactory = new ServiceCollection();
        byFactory.AddBuiltIn<IWorkspaceSandbox, BuiltInBuild>(static _ => new BuiltInBuild());
        byFactory.AddBuiltIn<IWorkspaceSandbox, BuiltInBuild>(static _ => new BuiltInBuild());
        byFactory.AddBuiltIn<IWorkspaceSandbox, Fake>(static _ => new Fake(WorkspaceSandboxKind.PairedPc, "other"));

        Assert.Single(byType, static d => d.ServiceType == typeof(IWorkspaceSandbox));
        Assert.Equal(2, byFactory.Count(static d => d.ServiceType == typeof(IWorkspaceSandbox)));
    }

    [Fact]
    public async Task The_paired_pc_adapter_answers_null_without_a_router_and_without_an_online_client()
    {
        await using var bridge = Bridge(out var provider);
        await using var _ = provider;
        var transport = new RecordingTransport();

        Assert.Null(await new PairedPcWorkspaceAdapter(bridge).Run(Script(), Ct));
        Assert.Null(await new PairedPcWorkspaceAdapter(bridge, new ConnectedComputeRouter(transport: transport)).Run(Script(), Ct));
        Assert.Null(transport.Request);
    }

    [Fact]
    public async Task The_paired_pc_adapter_sends_a_scoped_request_and_maps_the_client_answer()
    {
        await using var bridge = Bridge(out var provider);
        await using var _ = provider;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero));
        var transport = new RecordingTransport();
        var router = new ConnectedComputeRouter(clock: clock, transport: transport);
        await router.RecordHeartbeatAsync(
            Owner,
            new ComputeCapabilityAdvertisement(
                MachineId: "owner-pc",
                DeviceName: "Owner PC",
                ConsentMode: ComputeConsentMode.ExplicitToggle,
                SandboxReady: true,
                SandboxRuntime: "unit-host",
                OsDescription: "Windows 11",
                MaxConcurrency: 1,
                HeartbeatAt: clock.GetUtcNow(),
                AllowClientCodeSandbox: true,
                AdvertisedCapabilities: [IWorkspaceSandbox.CapabilityId]),
            Ct);

        var result = await new PairedPcWorkspaceAdapter(bridge, router).Run(Script(), Ct);

        Assert.NotNull(result);
        Assert.True(result.Handled);
        Assert.Equal("""{"ok":true}""", result.ResultJson);
        Assert.Equal("state", result.UpdatedStateJson);
        Assert.Null(result.UpdatedView);
        Assert.Equal("partial", result.Error);
        Assert.Equal("connected-client", result.ExecutionTarget);
        Assert.Equal("owner-pc", result.ExecutedByMachineId);

        var sent = Assert.IsType<ConnectedSandboxRequest>(transport.Request);
        Assert.Equal(Owner.Value, sent.BrainId);
        Assert.Equal("orch-pc", sent.AppKey);
        Assert.Equal("orchestrate", sent.Command);
        Assert.Equal(Convert.ToBase64String([1, 2, 3]), sent.AssemblyBase64);
        Assert.Equal(["notifications"], sent.AllowedContracts);
        Assert.False(string.IsNullOrWhiteSpace(sent.AppToken));
    }

    private static Task<EngineerLiveReport> NoProbe(LiveTarget target, CancellationToken ct) => throw new InvalidOperationException("Fakes answer without probing.");

    private static SandboxScript Script() => new(
        Owner,
        new AppPackage(
            Key: "orch-pc",
            Version: "1.0.0",
            Title: "Router fact",
            Summary: "Router fact",
            Icon: "code",
            Category: "orchestration",
            Author: "test",
            SourceFiles: [new AppSourceFile("Program.cs", "// test")],
            Needs: AppPackageNeeds.Empty,
            DefaultSettingsJson: "{}",
            Digest: "sha256:test"),
        AssemblyBytes: [1, 2, 3],
        Command: "orchestrate",
        PayloadJson: "{}",
        AllowedContracts: ["notifications"]);

    private static HttpSandboxRuntimeBridge Bridge(out ServiceProvider provider)
    {
        var options = Options.Create(new SandboxOptions { TokenSigningMaterial = "router-facts-signing-material", TokenTtlMinutes = 15 });
        var services = new ServiceCollection();
        services.AddHttpClient();
        services.AddSingleton(options);
        services.AddSingleton<AppTokenService>();
        provider = services.BuildServiceProvider();
        return new HttpSandboxRuntimeBridge(
            provider.GetRequiredService<IHttpClientFactory>(),
            options,
            provider.GetRequiredService<AppTokenService>(),
            provider,
            NullLogger<HttpSandboxRuntimeBridge>.Instance);
    }

    private sealed class Fake(
        WorkspaceSandboxKind kind,
        string name,
        bool runs = false,
        bool builds = false,
        bool candidates = false) : IWorkspaceSandbox
    {
        public string Name { get; } = name;

        public WorkspaceSandboxKind Kind { get; } = kind;

        public string? CandidateHost => candidates ? Name : null;

        public Task<SandboxDispatchResult?> Run(SandboxScript script, CancellationToken ct)
            => Task.FromResult(runs ? new SandboxDispatchResult(true, null, null, null, null, ExecutionTarget: Name) : null);

        public Task<EngineerBuildReport?> Build(string worktreePath, IReadOnlyList<string> changedFiles, CancellationToken ct)
            => Task.FromResult(builds ? new EngineerBuildReport(true, true, true, true, 1, 0, 0, 0, [], 1, Name) : null);

        public Task<EngineerLiveReport?> Verify(CandidateLiveVerificationRequest request, CancellationToken ct)
            => Task.FromResult(candidates ? new EngineerLiveReport(true, true, true, true, 0, 0, 0, 0, [], [], Name) : null);
    }

    private sealed class BuiltInBuild : IWorkspaceSandbox
    {
        public WorkspaceSandboxKind Kind => WorkspaceSandboxKind.LocalSlot;

        public Task<EngineerBuildReport?> Build(string worktreePath, IReadOnlyList<string> changedFiles, CancellationToken ct)
            => Task.FromResult<EngineerBuildReport?>(new EngineerBuildReport(true, true, true, true, 1, 0, 0, 0, [], 1, "built-in"));
    }

    private sealed class RecordingTransport : IConnectedComputeTransport
    {
        public object? Request { get; private set; }

        public Task<bool> ProbeAsync(BrainId brainId, ConnectedComputeNode node, CancellationToken ct = default) => Task.FromResult(true);

        public Task<TResponse?> ExecuteAsync<TRequest, TResponse>(
            ComputeLane<TRequest, TResponse> lane,
            BrainId brainId,
            ConnectedComputeNode node,
            TRequest request,
            CancellationToken ct = default)
            where TRequest : class
            where TResponse : class
        {
            Request = request;
            return Task.FromResult(new ConnectedSandboxResponse(
                Handled: true,
                ResultJson: """{"ok":true}""",
                UpdatedStateJson: "state",
                Error: "partial",
                ExecutedByMachineId: node.MachineId) as TResponse);
        }
    }
}
