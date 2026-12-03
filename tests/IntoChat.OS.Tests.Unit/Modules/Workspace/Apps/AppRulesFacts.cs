using System.Reflection;
using DigitalBrain;
using DigitalBrain.Rules;
using DigitalBrain.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Apps;

public sealed class AppRulesFacts
{
    private static TestOS CreateTestOS()
    {
        var services = new ServiceCollection();
        services.AddOptions<AppsOptions>();
        services.AddSingleton(TimeProvider.System);
        var provider = services.BuildServiceProvider();
        return TestOS.Local(o => o.Services = provider).Register<AppNeuron>();
    }

    private static Rule CreateDefault(Type type)
    {
        var ctor = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance).Single();
        var args = ctor.GetParameters().Select(p => p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray();
        return (Rule)ctor.Invoke(args);
    }

    [Fact]
    public void EveryRuleNameIsPrefixedAndUnique()
    {
        var rules = typeof(AppNeuron).Assembly.GetTypes().Where(t => t.IsAssignableTo(typeof(Rule)) && !t.IsAbstract).ToArray();
        var names = rules.Select(t => CreateDefault(t).Name).ToArray();
        Assert.All(names, n => Assert.True(
            n.StartsWith("apps.", StringComparison.Ordinal) || n.StartsWith("devbox.", StringComparison.Ordinal),
            $"Unexpected rule prefix: {n}"));
        Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(23, rules.Length);
    }

    [Fact]
    public async Task DuplicateNameIsRejectedWithTheRuleName()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("owner", "owner", new BrainId("owner")));
        await using var os = CreateTestOS();
        var brain = new BrainId("owner");
        var id = new NeuronId(brain, IntoChat.OS.Host.Primitives.AppGrainType.Name, "apps/notes");
        var app = os.Get<IApp>(id);
        var manifest = new AppManifest("Notes", "Keep notes", [], [], []);
        var bundle = new AppBundle("notes", "0.1.0", manifest, "spec", new Dictionary<string, string>(StringComparer.Ordinal));
        await app.Import(bundle);

        var error = await Assert.ThrowsAsync<RuleViolationException>(() => app.Import(bundle));
        Assert.Equal(["apps.name-free"], error.Rejected.Rules);
    }

    [Fact]
    public async Task ConfigureRefusesReservedSettingKeys()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("owner", "owner", new BrainId("owner")));
        await using var os = CreateTestOS();
        var id = new NeuronId(new BrainId("owner"), IntoChat.OS.Host.Primitives.AppGrainType.Name, "apps/notes");
        var app = os.Get<IApp>(id);
        await app.Import(new AppBundle("notes", "0.1.0", new AppManifest("Notes", "Keep notes", [], [], []), "spec", new Dictionary<string, string>(StringComparer.Ordinal)));

        var error = await Assert.ThrowsAsync<RuleViolationException>(() => app.Configure(new() { [AppTrust.CompiledTypeSetting] = "Evil, Evil" }, []));
        Assert.Equal(["apps.settings-reserved"], error.Rejected.Rules);
    }

    [Fact]
    public async Task RefusedTurnLeavesTheJournalUnchanged()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("owner", "owner", new BrainId("owner")));
        await using var os = CreateTestOS();
        var brain = new BrainId("owner");
        var id = new NeuronId(brain, IntoChat.OS.Host.Primitives.AppGrainType.Name, "apps/notes");
        var app = os.Get<IApp>(id);
        var manifest = new AppManifest("Notes", "Keep notes", [], [], []);
        var created = await app.Import(new AppBundle("notes", "0.1.0", manifest, "initial spec", new Dictionary<string, string>(StringComparer.Ordinal)));

        var heard = new List<Rejected>();
        await using var listener = await os.ClusterListeners.Listen<Rejected>("test", (source, signal, _) =>
        {
            if (source == id) { heard.Add(signal); }
            return Task.CompletedTask;
        });

        var entriesBefore = os.Journal(brain).Signals(id).Count;

        var error = await Assert.ThrowsAsync<RuleViolationException>(() => app.Import(new AppBundle("notes", "0.1.0", manifest, "other spec", new Dictionary<string, string>(StringComparer.Ordinal))));
        Assert.Equal("Import", error.Rejected.Operation);
        Assert.Equal(["apps.name-free"], error.Rejected.Rules);

        await os.Idle();
        var rejected = Assert.Single(heard);
        Assert.Equal("Import", rejected.Operation);
        Assert.Equal(["apps.name-free"], rejected.Rules);

        Assert.Equal(entriesBefore, os.Journal(brain).Signals(id).Count);
        var current = await app.Read();
        Assert.Equal(created.Version, current.Version);
        Assert.Equal("initial spec", current.Spec);
    }

    [Fact]
    public async Task AnEmitForAnUndeclaredOperationIsRefused()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("owner", "owner", new BrainId("owner")));
        await using var os = CreateTestOS();
        var id = new NeuronId(new BrainId("owner"), IntoChat.OS.Host.Primitives.AppGrainType.Name, "apps/notes");
        var app = os.Get<IApp>(id);
        await app.Import(new AppBundle("notes", "0.1.0", new AppManifest("Notes", "Keep notes", [new("add", "Add a note.")], [], []), "spec", new Dictionary<string, string>(StringComparer.Ordinal)));

        var error = await Assert.ThrowsAsync<RuleViolationException>(() => app.Emit("wipe", "\"all\""));
        Assert.Equal(["apps.operation"], error.Rejected.Rules);
        Assert.DoesNotContain(os.Journal(id.Brain).Signals(id), entry => entry.Signal is Signals.AppRequested);
    }

    [Fact]
    public async Task AnEmitRunsTheSameRulesAsRequest()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("owner", "owner", new BrainId("owner")));
        await using var os = CreateTestOS();
        var id = new NeuronId(new BrainId("owner"), IntoChat.OS.Host.Primitives.AppGrainType.Name, "apps/notes");
        var app = os.Get<IApp>(id);
        await app.Import(new AppBundle("notes", "0.1.0", new AppManifest("Notes", "Keep notes", [new("add", "Add a note.")], [], []), "spec", new Dictionary<string, string>(StringComparer.Ordinal)));
        var oversized = new string('x', 1_000_000);

        var byRequest = await Assert.ThrowsAsync<RuleViolationException>(() => app.Request("add", oversized));
        var byEmit = await Assert.ThrowsAsync<RuleViolationException>(() => app.Emit("add", oversized));
        Assert.Equal(byRequest.Rejected.Rules, byEmit.Rejected.Rules);
        Assert.Equal(byRequest.Rejected.Operation, byEmit.Rejected.Operation);
        Assert.NotEmpty(byEmit.Rejected.Rules);
        await os.Idle();
        Assert.DoesNotContain(os.Journal(id.Brain).Signals(id), entry => entry.Signal is Signals.AppRequested);

        await app.Emit("add", "\"milk\"");
        await os.Idle();
        Assert.Contains(os.Journal(id.Brain).Signals(id), entry => entry.Signal is Signals.AppRequested { Operation: "add", Input: "\"milk\"" });
    }
}
