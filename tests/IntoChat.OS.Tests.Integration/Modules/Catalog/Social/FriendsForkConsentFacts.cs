using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections.Broker;
using DigitalBrain.Confirmation;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Scripting;
using DigitalBrain.Testing;
using IntoChat.OS.Apps;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Social;
using IntoChat.OS.Modules.Flutter;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace IntoChat.OS.Modules.Apps.Tests.Integration.Social;

/// <summary>
/// Verifies the full social App-Post lifecycle and 1-click fork/install consent flow:
/// 1. Author publishes an App-Post containing C# behavior files to the post store.
/// 2. Forking the post takes the files the stored post carries and inspects capabilities on IBehaviorHost.
/// 3. Non-person callers cannot call [PersonOnly] IBehaviorHost.Mount directly and raise a RequiresPerson approval card.
/// 4. Recipient executes ApproveAsPerson to grant consent and mounts the verified SHA-256 on IBehaviorHost.
/// </summary>
public sealed class FriendsForkConsentFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string SharedBehaviorAlias = "circleroom";

    private static IReadOnlyDictionary<string, string> SampleBehaviorFiles() => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["CircleRoom.cs"] = """
            using DigitalBrain.Time;
            using IntoChat.OS.Modules.AI.Memory;

            var memory = Brain.Get<IMemory>();
            await foreach (var ev in Brain.On<Tick>(ct: ct))
            {
                await memory.CaptureEpisode("circle-room", $"tick={ev.Signal.At:O}", importance: 1);
            }
            """,
        ["spec.md"] = "# Shared Circle Room\nA reactive room companion behavior.\n",
        ["scenarios.json"] = """[{"name":"captures-tick","given":"Tick","then":"captures episode"}]""",
    };

    private sealed class EmptyCapabilityConnections : ICapabilityConnections
    {
        public Task<IReadOnlyList<BrainConnection>> ListInOrder(BrainId brain, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<BrainConnection>>([]);

        public Task<TCapability> Bind<TCapability>(BrainId brain, string connectionKey, string callerApp, CancellationToken ct = default)
            where TCapability : class
            => throw new NotSupportedException();

        public Task RequestConnection(BrainId brain, CapabilityId capability, string callerApp, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class SocialConsentFixture : BothRuntimesFixture
    {
        protected override IReadOnlyList<Type> Modules => [.. CatalogFamily.Modules, typeof(FlutterModule)];

        protected override void ConfigureSilo(IServiceCollection services)
        {
            AppsModule.ConfigureServices(services, new ConfigurationBuilder().Build());
            services.AddJournalPayloads(typeof(IApp).Assembly);
            services.AddJournalPayloads(typeof(AppsModule).Assembly);
            services.AddJournalPayloads(typeof(IntoChat.OS.Modules.AI.Agents.Context.Signals.ContextUpdated).Assembly);
            services.AddJournalPayloads(typeof(FlutterModule).Assembly);
            services.AddJournalPayloads(typeof(IntoChat.OS.Modules.Flutter.Views.IView).Assembly);
            services.AddJournalPayloads(typeof(DigitalBrain.Signals.Activated).Assembly);
            services.TryAddSingleton<ICapabilityConnections, EmptyCapabilityConnections>();
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton<ISimulatedScriptRunner>(new DigitalBrain.Runtime.Synapses.SimulationScriptRunner());
        }
    }

    private static IDisposable AsPerson(INeuronRuntime runtime)
        => runtime.Edge.Enter(runtime.Edge.Person("person", "person", runtime.Brain));

    private static IPosts PostsOf(INeuronRuntime runtime) => runtime.Get<IPosts>(new NeuronId(runtime.Brain, "social.posts", IPosts.DefaultKey));

    private static IBehaviorHost BehaviorHostOf(INeuronRuntime runtime)
        => runtime.Get<IBehaviorHost>(new NeuronId(runtime.Brain, "behavior.host", IBehaviorHost.DefaultKey));

    // An App-Post as the Friends screen publishes it: the behavior files travel in the post.
    private static PostDraft AppPost(string id, string text, string title, IReadOnlyDictionary<string, string> files) => new(
        text,
        [],
        new AppDefinitionShare(SharedBehaviorAlias, title, [.. files.OrderBy(static file => file.Key, StringComparer.Ordinal).Select(static file => new SharedSourceFile(file.Key, file.Value))]),
        Id: id,
        Title: title,
        Audience: new Audience.Friends());

    private static async Task<(string Source, BehaviorCapabilities Capabilities)> ForkAndInspectAsync(INeuronRuntime runtime, string postId)
    {
        var post = Assert.Single((await PostsOf(runtime).Since(0, Ct)).Posts, stored => stored.Id == postId);
        var entry = Assert.Single(post.SharedApp!.Files, static file => file.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase));
        var caps = await BehaviorHostOf(runtime).InspectCapabilities(post.SharedApp.AppId, entry.Content, Ct);
        return (entry.Content, caps);
    }

    [Fact]
    public async Task AuthorPublishesAppPostWithUnitFiles_PostIsPersistedAndVisibleInFeed()
    {
        await using var fixture = new SocialConsentFixture();
        await using var runtime = await fixture.Start(NeuronRuntimeKind.Silo, Ct);
        using var person = AsPerson(runtime);

        var files = SampleBehaviorFiles();
        Assert.NotEmpty(files);

        await PostsOf(runtime).Publish(AppPost("post-room-1", "Check out this circle room app template!", "Shared Circle Room", files), Ct);

        var found = Assert.Single((await PostsOf(runtime).Since(0, Ct)).Posts);
        Assert.Equal("post-room-1", found.Id);
        Assert.Equal(SharedBehaviorAlias, found.SharedApp!.AppId);
        var paths = found.SharedApp.Files.Select(static file => file.Path).ToArray();
        Assert.Contains("CircleRoom.cs", paths);
        Assert.Contains("spec.md", paths);
        Assert.Contains("scenarios.json", paths);
    }

    [Fact]
    public async Task RecipientForksAppPost_InspectsCapabilitiesViaBehaviorHost()
    {
        await using var fixture = new SocialConsentFixture();
        await using var runtime = await fixture.Start(NeuronRuntimeKind.Silo, Ct);
        using var person = AsPerson(runtime);

        var files = SampleBehaviorFiles();

        await PostsOf(runtime).Publish(AppPost("post-source", "Original shared template", "Original Template", files), Ct);

        var (_, caps) = await ForkAndInspectAsync(runtime, "post-source");
        Assert.True(caps.IsValid, string.Join("; ", caps.ValidationErrors));
        Assert.False(string.IsNullOrWhiteSpace(caps.Sha256));
        Assert.Contains(caps.ScopedContracts, static c => c.Contains("ai.memory", StringComparison.Ordinal) || c.Contains("IMemory", StringComparison.Ordinal));
        Assert.NotEmpty(caps.SubscribedSignals);
    }

    [Fact]
    public async Task ForkedAppPostMount_AwaitsSynapseStagedConsentAndApprovesToMounted()
    {
        await using var fixture = new SocialConsentFixture();
        await using var runtime = await fixture.Start(NeuronRuntimeKind.Silo, Ct);
        var host = BehaviorHostOf(runtime);
        var approvals = runtime.Get<IApprovals>(IApprovals.Key(runtime.Brain.Value));
        var files = SampleBehaviorFiles();

        using (AsPerson(runtime))
        {
            await PostsOf(runtime).Publish(AppPost("post-room-consent", "Circle room template requiring consent", "Circle Room Behavior", files), Ct);
        }

        // Agent caller inspects forked capabilities and requests [PersonOnly] approval before mount.
        (string Source, BehaviorCapabilities Caps) forked;
        var planId = $"hot-mount:{SharedBehaviorAlias}:fork";
        using (runtime.Edge.Enter(runtime.Edge.Agent(new Actor.Person("person", "person"), runtime.Brain)))
        {
            forked = await ForkAndInspectAsync(runtime, "post-room-consent");
            Assert.True(forked.Caps.IsValid);

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                host.Mount(SharedBehaviorAlias, forked.Source, forked.Caps.Sha256, ct: Ct));

            var requests = runtime.Get<IConfirmationRequests>(IConfirmationRequests.Of(runtime.Brain));
            var plan = new ConfirmationPlan(
                Id: planId,
                Action: ConfirmationAction.Other,
                Destructive: false,
                Title: $"Mount {SharedBehaviorAlias}",
                Body: $"Contracts: {string.Join(", ", forked.Caps.ScopedContracts)}",
                ApproveLabel: "Allow",
                DenyLabel: "Deny",
                TargetLabel: SharedBehaviorAlias)
            {
                RequiresPerson = true,
                Kind = ConfirmationPlan.SynapseInstallKind,
                Subject = SharedBehaviorAlias,
            };
            Assert.Null(await requests.Request(plan));
        }

        using (AsPerson(runtime))
        {
            var pendingApprovals = await approvals.Pending(Ct);
            var card = Assert.Single(pendingApprovals, a => a.PlanId == planId);
            Assert.Equal(ApprovalKind.SynapseStaged, card.Kind);
            Assert.Equal(SharedBehaviorAlias, card.Subject);

            await runtime.ApproveAsPerson(planId, Ct);

            var outcome = await host.Mount(SharedBehaviorAlias, forked.Source, forked.Caps.Sha256, ct: Ct);
            Assert.True(outcome.Succeeded, string.Join("; ", outcome.Errors));

            var mounted = await host.ListMounted(Ct);
            Assert.Contains(mounted, static m => m.ScriptId == SharedBehaviorAlias);
        }
    }
}
