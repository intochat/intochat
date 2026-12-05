using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Rules;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Tests;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Tests.Integration;

public sealed class PostureOwnerFixture : BothRuntimesFixture
{
    protected override IReadOnlyList<Type> Modules { get; } = [typeof(AIModule)];

    protected override void ConfigureTestOS(IServiceCollection services) => services.OwnedBy(PostureOwnerFacts.Owner);

    protected override void ConfigureSilo(IServiceCollection services)
    {
        services.AddJournalPayloads(typeof(IntoChat.OS.Modules.AI.Agents.IAgentAsk).Assembly);
        services.OwnedBy(PostureOwnerFacts.Owner);
    }
}

// Who may stop Ino: the security posture's interrupt is raised, overwritten and cleared by the brain's owner or the platform.
// Every other caller is refused on Set and on Remove, and the owner's stop holds.
public sealed class PostureOwnerFacts(PostureOwnerFixture fixture) : IClassFixture<PostureOwnerFixture>
{
    public const string Owner = "owner";

    public static TheoryData<NeuronRuntimeKind> Kinds => NeuronRuntimeKinds.Both;

    public enum Refused { NonOwner, OtherBrain, Agent, App, Guest, NoCaller, ForeignVia }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IAgentContext Posture(INeuronRuntime runtime)
        => runtime.Get<IAgentContext>(runtime.Id("agent-context", "context/security.posture"));

    private static ContextEntry Stop(string name = "stop", string text = "Stopped from Settings.")
        => new(name, text, [], [ContextTags.Interrupt]);

    private static Caller CallerOf(INeuronRuntime runtime, Refused who)
    {
        var edge = runtime.Edge;
        var owner = new Actor.Person(Owner, Owner);
        return who switch
        {
            Refused.NonOwner => edge.Person("member", "member", runtime.Brain),
            // The owner's own account, from another brain: the posture belongs to this brain.
            Refused.OtherBrain => edge.Person(Owner, Owner, new BrainId("elsewhere")),
            Refused.Agent => edge.Agent(owner, runtime.Brain),
            Refused.App => edge.App($"{runtime.Brain.Value}/apps/test-app", owner, runtime.Brain),
            Refused.Guest => edge.Guest(Owner, Owner, runtime.Brain),
            Refused.ForeignVia => edge.RelayedPerson(Owner, Owner, runtime.Brain, new NeuronId(runtime.Brain, "unit.notes", "default")),
            _ => throw new ArgumentOutOfRangeException(nameof(who)),
        };
    }

    private static Task As(INeuronRuntime runtime, Caller? caller, Func<Task> act) => Task.Run(async () =>
    {
        if (caller is null) { await act(); return; }
        using var _ = runtime.Edge.Enter(caller);
        await act();
    }, Ct);

    private static Task AsOwner(INeuronRuntime runtime, Func<Task> act)
        => As(runtime, runtime.Edge.Person(Owner, Owner, runtime.Brain), act);

    private static async Task<ContextEntry[]> Entries(INeuronRuntime runtime)
    {
        ContextSnapshot snapshot = null!;
        await As(runtime, runtime.Edge.Kernel(runtime.Brain), async () => snapshot = await Posture(runtime).Read());
        return snapshot.Entries;
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task TheOwnerStopsAndResumes(NeuronRuntimeKind kind)
    {
        await using var runtime = await fixture.Start(kind, Ct);

        await AsOwner(runtime, () => Posture(runtime).Set(Stop()));
        var held = Assert.Single(await Entries(runtime));
        Assert.Equal(ContextTrust.User, held.Provenance?.Trust);

        // Through the Settings screen that carries the Danger zone, too.
        var settings = runtime.Edge.RelayedPerson(Owner, Owner, runtime.Brain, new NeuronId(runtime.Brain, "settings.general", "default"));
        await As(runtime, settings, () => Posture(runtime).Set(Stop(text: "Stopped again.")));
        Assert.Equal("Stopped again.", Assert.Single(await Entries(runtime)).Text);

        await AsOwner(runtime, () => Posture(runtime).Remove("stop"));
        Assert.Empty(await Entries(runtime));
    }

    // Every screen SecurityPosture.OwnerSurfaces lists carries the owner's stop and resume; a screen of another brain does not.
    [Theory]
    [InlineData("app.settings")]
    [InlineData("settings.general")]
    [InlineData("chat.workspace")]
    public async Task TheOwnerActsThroughEachOwnerSurface(string surface)
    {
        await using var runtime = await fixture.Start(NeuronRuntimeKind.TestOS, Ct);
        Assert.Contains(surface, SecurityPosture.OwnerSurfaces);
        var through = runtime.Edge.RelayedPerson(Owner, Owner, runtime.Brain, new NeuronId(runtime.Brain, surface, "default"));

        await As(runtime, through, () => Posture(runtime).Set(Stop()));
        Assert.Single(await Entries(runtime));
        await As(runtime, through, () => Posture(runtime).Remove("stop"));
        Assert.Empty(await Entries(runtime));

        var foreign = runtime.Edge.RelayedPerson(Owner, Owner, runtime.Brain, new NeuronId(new BrainId("elsewhere"), surface, "default"));
        await AssertRefused(Refused.ForeignVia, () => As(runtime, foreign, () => Posture(runtime).Set(Stop())));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ThePlatformStopsAndResumes(NeuronRuntimeKind kind)
    {
        await using var runtime = await fixture.Start(kind, Ct);
        var kernel = runtime.Edge.Kernel(runtime.Brain);

        await As(runtime, kernel, () => Posture(runtime).Set(Stop()));
        Assert.Equal(ContextTrust.Platform, Assert.Single(await Entries(runtime)).Provenance?.Trust);
        await As(runtime, runtime.Edge.Scheduler(runtime.Brain), () => Posture(runtime).Remove("stop"));
        Assert.Empty(await Entries(runtime));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task NoOtherCallerStopsOrResumes(NeuronRuntimeKind kind)
    {
        await using var runtime = await fixture.Start(kind, Ct);
        await AsOwner(runtime, () => Posture(runtime).Set(Stop()));

        foreach (var who in Enum.GetValues<Refused>())
        {
            var caller = who is Refused.NoCaller ? null : CallerOf(runtime, who);
            // Raising a new interrupt, overwriting the owner's, and clearing it.
            await AssertRefused(who, () => As(runtime, caller, () => Posture(runtime).Set(Stop($"by-{who}", "Stop."))));
            await AssertRefused(who, () => As(runtime, caller, () => Posture(runtime).Set(new ContextEntry("stop", "all clear", [], []))));
            await AssertRefused(who, () => As(runtime, caller, () => Posture(runtime).Remove("stop")));
        }

        var entry = Assert.Single(await Entries(runtime));
        Assert.Equal("Stopped from Settings.", entry.Text);
        Assert.Contains(ContextTags.Interrupt, entry.EffectiveTags);
    }

    // Fails closed: with no owner to compare against, no person may stop Ino; the platform still may.
    [Fact]
    public async Task WithNoOwnerRecordNoPersonStops()
    {
        await using var bare = await new BareFixture().Start(NeuronRuntimeKind.TestOS, Ct);
        await AssertRefused(Refused.NonOwner, () => As(bare, bare.Edge.Person(Owner, Owner, bare.Brain), () => Posture(bare).Set(Stop())));
        await As(bare, bare.Edge.Kernel(bare.Brain), () => Posture(bare).Set(Stop()));
        await AssertRefused(Refused.NonOwner, () => As(bare, bare.Edge.Person(Owner, Owner, bare.Brain), () => Posture(bare).Remove("stop")));
    }

    // #809: every context Ino lists stops its turn on a person's interrupt, so in each of them only the owner raises, overwrites or
    // clears one. A shared-room member, the owner's account from another brain, and the owner through another brain's screen
    // are refused on Set and on Remove; the owner's interrupt holds.
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task OnlyTheOwnerRaisesAPersonsInterruptInAnyContext(NeuronRuntimeKind kind)
    {
        await using var runtime = await fixture.Start(kind, Ct);
        foreach (var name in new[] { "working.memory", "user.profile", "ui.focus", "notes" })
        {
            var context = runtime.Get<IAgentContext>(runtime.Id("agent-context", "context/" + name));
            foreach (var who in new[] { Refused.NonOwner, Refused.OtherBrain, Refused.ForeignVia })
            {
                await AssertRefused(who, () => As(runtime, CallerOf(runtime, who), () => context.Set(Stop($"by-{who}", "Stop."))));
            }

            await AsOwner(runtime, () => context.Set(Stop()));
            foreach (var who in new[] { Refused.NonOwner, Refused.OtherBrain, Refused.ForeignVia })
            {
                await AssertRefused(who, () => As(runtime, CallerOf(runtime, who), () => context.Set(new ContextEntry("stop", "all clear", [], []))));
                await AssertRefused(who, () => As(runtime, CallerOf(runtime, who), () => context.Remove("stop")));
            }

            ContextSnapshot snapshot = null!;
            await As(runtime, runtime.Edge.Kernel(runtime.Brain), async () => snapshot = await context.Read());
            var held = Assert.Single(snapshot.Entries);
            Assert.Equal((ContextTrust.User, "Stopped from Settings."), (held.Provenance?.Trust, held.Text));
            await AsOwner(runtime, () => context.Remove("stop"));
        }
    }

    // Outside the posture a member still writes plain entries, and a model's or an app's interrupt is stored but never trusted.
    [Fact]
    public async Task OtherContextsKeepTheirOtherRules()
    {
        await using var runtime = await fixture.Start(NeuronRuntimeKind.TestOS, Ct);
        var notes = runtime.Get<IAgentContext>(runtime.Id("agent-context", "context/notes"));
        await As(runtime, runtime.Edge.Person("member", "member", runtime.Brain), () => notes.Set(new ContextEntry("note", "plain", [], [])));
        await As(runtime, runtime.Edge.Person("member", "member", runtime.Brain), () => notes.Remove("note"));
        await As(runtime, CallerOf(runtime, Refused.Agent), () => notes.Set(Stop("model-stop")));
        await As(runtime, CallerOf(runtime, Refused.App), () => notes.Set(Stop("app-stop")));

        ContextSnapshot snapshot = null!;
        await As(runtime, runtime.Edge.Kernel(runtime.Brain), async () => snapshot = await notes.Read());
        Assert.All(snapshot.Entries, entry => Assert.False(IntoChat.OS.Modules.AI.Agents.AgentTurnLoop.IsTrustedInterrupt(entry)));
        Assert.Equal(2, snapshot.Entries.Length);
    }

    private static async Task AssertRefused(Refused who, Func<Task> act)
    {
        var error = await Record.ExceptionAsync(act);
        Assert.True(error is RuleViolationException or UnauthorizedAccessException, $"{who} was not refused: {error?.ToString() ?? "it succeeded"}");
        // A person reaches the neuron and meets the owner rule; the others may meet the gate or the trust rule first.
        if (who is Refused.NonOwner or Refused.OtherBrain or Refused.ForeignVia && error is RuleViolationException)
        {
            Assert.Contains("only the brain's owner or the platform", error.Message, StringComparison.Ordinal);
        }
    }

    private sealed class BareFixture : BothRuntimesFixture
    {
        protected override IReadOnlyList<Type> Modules { get; } = [typeof(AIModule)];
    }
}
