using System.Collections.Concurrent;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Tasks;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace.Scripts;

public sealed class ScriptHostFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("write-poems.manifest.json", "poems", "write-poems.cs", "tasks.changed")]
    [InlineData("review-pull-requests.manifest.json", "pr-review", "review-pull-requests.cs", "github.pull-request-changed")]
    [InlineData("scrum-master.manifest.json", "scrum-master", "scrum-master.cs", "linear.issue-changed")]
    public async Task ExampleSkillManifests_DeserializeCleanly_AndReferenceExistingScripts(
        string manifestFile,
        string expectedName,
        string expectedEntryScript,
        string expectedSignal)
    {
        var scriptsDir = FindExamplesScriptsDir();
        var manifestPath = Path.Combine(scriptsDir, manifestFile);
        Assert.True(File.Exists(manifestPath), $"Missing manifest: {manifestPath}");

        var json = await File.ReadAllTextAsync(manifestPath, Ct);
        var manifest = JsonSerializer.Deserialize(json, ScriptHostJsonContext.Default.SkillManifest);
        Assert.NotNull(manifest);
        Assert.Equal(expectedName, manifest.Name);
        Assert.Equal(expectedEntryScript, manifest.EntryScript);
        Assert.False(string.IsNullOrWhiteSpace(manifest.Title));
        Assert.False(string.IsNullOrWhiteSpace(manifest.Summary));
        Assert.Contains("script.cursor", manifest.AllowedContracts);
        Assert.Contains(expectedSignal, manifest.SubscribedSignals);
        Assert.True(File.Exists(Path.Combine(scriptsDir, manifest.EntryScript)), $"Entry script missing: {manifest.EntryScript}");

        // Round-trip via source-generated AOT-safe context.
        var roundTripped = JsonSerializer.Deserialize(
            JsonSerializer.Serialize(manifest, ScriptHostJsonContext.Default.SkillManifest),
            ScriptHostJsonContext.Default.SkillManifest);
        Assert.NotNull(roundTripped);
        Assert.Equal(manifest.Name, roundTripped.Name);
        Assert.Equal(manifest.Version, roundTripped.Version);
        Assert.Equal(manifest.AllowedContracts, roundTripped.AllowedContracts);
        Assert.Equal(manifest.SubscribedSignals, roundTripped.SubscribedSignals);
    }

    [Fact]
    public async Task ScriptHostNeuron_DeployStartStopList_ManagesLifecycleAndHeldSynapse()
    {
        var brain = new BrainId("local");
        var held = new InMemoryHeldSynapses();
        var compiler = new HostedScriptCompiler();
        var proxies = new FakeNeuronProxies();
        await using var runtime = new HostedScriptRuntime(held, proxies);

        await using var sp = new ServiceCollection()
            .AddSingleton(compiler)
            .AddSingleton(runtime)
            .AddSingleton<IHeldSynapses>(held)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o => o.Services = sp).Register<ScriptHostNeuron>();
        using var _ = os.Edge.Enter(os.Edge.Person("local", "local", brain));
        var host = os.Get<IScriptHost>(new NeuronId(brain, "workspace.scripts", IScriptHost.DefaultKey));

        var manifest = new SkillManifest(
            Name: "echo-skill",
            Title: "Echo Skill",
            Summary: "Waits for cancellation cleanly.",
            EntryScript: "echo.cs",
            AllowedContracts: ["tasks"],
            SubscribedSignals: ["tasks.changed"]);

        const string source = """
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            """;

        // Deploy with autoStart: false -> Deployed, not yet held.
        var deployed = await host.DeployAsync(manifest, source, autoStart: false, Ct);
        Assert.Equal(HostedScriptStatus.Deployed, deployed.Status);
        Assert.Null(deployed.LastError);
        Assert.Empty(await held.List(brain, Ct));

        // Start -> Running, held synapse registered as script/echo-skill.
        var running = await host.StartAsync("echo-skill", Ct);
        Assert.Equal(HostedScriptStatus.Running, running.Status);
        Assert.NotNull(running.StartedAt);
        var heldWhileRunning = await held.List(brain, Ct);
        Assert.Contains(heldWhileRunning, h => h.Subscriber == IScriptCursor.Subscriber(brain.Value, "echo-skill"));

        var listed = await host.ListAsync(Ct);
        var item = Assert.Single(listed);
        Assert.Equal("echo-skill", item.Name);
        Assert.Equal(HostedScriptStatus.Running, item.Status);

        // Stop -> Stopped, held synapse released.
        var stopped = await host.StopAsync("echo-skill", Ct);
        Assert.Equal(HostedScriptStatus.Stopped, stopped.Status);
        Assert.Null(stopped.StartedAt);
        Assert.Empty(await held.List(brain, Ct));
    }

    [Fact]
    public async Task ScriptHostNeuron_CompilationError_SetsFaultedWithLastError()
    {
        var brain = new BrainId("local");
        var held = new InMemoryHeldSynapses();
        var compiler = new HostedScriptCompiler();
        var proxies = new FakeNeuronProxies();
        await using var runtime = new HostedScriptRuntime(held, proxies);

        await using var sp = new ServiceCollection()
            .AddSingleton(compiler)
            .AddSingleton(runtime)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o => o.Services = sp).Register<ScriptHostNeuron>();
        using var _ = os.Edge.Enter(os.Edge.Person("local", "local", brain));
        var host = os.Get<IScriptHost>(new NeuronId(brain, "workspace.scripts", IScriptHost.DefaultKey));

        var manifest = new SkillManifest(
            Name: "broken-skill",
            Title: "Broken Skill",
            Summary: "Has a syntax error.",
            EntryScript: "broken.cs",
            AllowedContracts: ["tasks"],
            SubscribedSignals: ["tasks.changed"]);

        var view = await host.DeployAsync(manifest, "this is not valid C# ;;;;", autoStart: true, Ct);
        Assert.Equal(HostedScriptStatus.Faulted, view.Status);
        Assert.False(string.IsNullOrWhiteSpace(view.LastError));
        Assert.Empty(await held.List(brain, Ct));
    }

    [Fact]
    public async Task ScriptHostNeuron_EnforcesLeastPrivilegeAllowedContracts()
    {
        var brain = new BrainId("local");
        var held = new InMemoryHeldSynapses();
        var compiler = new HostedScriptCompiler();
        var proxies = new FakeNeuronProxies();
        await using var runtime = new HostedScriptRuntime(held, proxies);

        await using var sp = new ServiceCollection()
            .AddSingleton(compiler)
            .AddSingleton(runtime)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o => o.Services = sp).Register<ScriptHostNeuron>();
        using var _ = os.Edge.Enter(os.Edge.Person("local", "local", brain));
        var host = os.Get<IScriptHost>(new NeuronId(brain, "workspace.scripts", IScriptHost.DefaultKey));

        // 1. Authority contracts are rejected at deploy time.
        var authorityManifest = new SkillManifest(
            Name: "bad-authority",
            Title: "Bad Authority",
            Summary: "Tries to request identity.",
            EntryScript: "bad.cs",
            AllowedContracts: ["identity"],
            SubscribedSignals: []);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            host.DeployAsync(authorityManifest, "await Task.CompletedTask;", autoStart: false, Ct));

        // 2. Runtime brain.Get<ITasks>() is blocked when AllowedContracts does not grant "tasks".
        var narrowManifest = new SkillManifest(
            Name: "narrow-skill",
            Title: "Narrow Skill",
            Summary: "Attempts unauthorized contract access.",
            EntryScript: "narrow.cs",
            AllowedContracts: ["ai.ask"],
            SubscribedSignals: []);

        const string unauthorizedSource = """
            using IntoChat.OS.Modules.Apps.Tasks;
            var tasks = brain.Get<ITasks>();
            await tasks.List();
            """;

        await host.DeployAsync(narrowManifest, unauthorizedSource, autoStart: true, Ct);

        // Wait briefly for the background script to fault with UnauthorizedAccessException.
        HostedScriptView? faulted = null;
        for (var i = 0; i < 40; i++)
        {
            var listed = await host.ListAsync(Ct);
            faulted = listed.FirstOrDefault(s => s.Name == "narrow-skill");
            if (faulted?.Status == HostedScriptStatus.Faulted) { break; }
            await Task.Delay(50, Ct);
        }

        Assert.NotNull(faulted);
        Assert.Equal(HostedScriptStatus.Faulted, faulted.Status);
        Assert.Contains("not granted contract 'tasks'", faulted.LastError ?? string.Empty, StringComparison.Ordinal);
    }

    private static string FindExamplesScriptsDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "examples", "scripts", "write-poems.cs")))
        {
            dir = dir.Parent;
        }

        return dir is not null
            ? Path.Combine(dir.FullName, "examples", "scripts")
            : throw new DirectoryNotFoundException("Could not locate examples/scripts.");
    }

    private sealed class InMemoryHeldSynapses : IHeldSynapses
    {
        private readonly ConcurrentDictionary<NeuronId, HeldSynapseSummary> _held = new();

        public Task Hold(NeuronId subscriber, IReadOnlyCollection<string> aliases, long from, NeuronId? source, CancellationToken ct = default)
        {
            _held[subscriber] = new HeldSynapseSummary(subscriber, source, [.. aliases], from, from, DateTimeOffset.UtcNow, "active");
            return Task.CompletedTask;
        }

        public Task<HeldPage> Read(NeuronId subscriber, long after, int limit, NeuronId? source, IReadOnlyCollection<string>? aliases, CancellationToken ct = default)
            => Task.FromResult(new HeldPage(after, after, 0, after, false, []));

        public Task Advance(NeuronId subscriber, long position, NeuronId? source, CancellationToken ct = default)
            => Task.CompletedTask;

        public async Task Arrival(NeuronId subscriber, long after, TimeSpan wait, CancellationToken ct = default)
            => await Task.Delay(wait, ct);

        public Task<IReadOnlyList<HeldSynapseSummary>> List(BrainId brain, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<HeldSynapseSummary>>([.. _held.Values.Where(h => h.Subscriber.Brain == brain)]);

        public Task Release(NeuronId subscriber, CancellationToken ct = default)
        {
            _held.TryRemove(subscriber, out _);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeNeuronProxies : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class
            => throw new InvalidOperationException($"Unexpected proxy resolution for {typeof(T).Name} ({id}).");
    }
}
