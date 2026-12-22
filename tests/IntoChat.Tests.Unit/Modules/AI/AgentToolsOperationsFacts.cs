using System.Runtime.CompilerServices;
using DigitalBrain;
using IntoChat.Components;
using IntoChat.Neurons;
using IntoChat.Testing;
using IntoChat.Modules.AI;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Agents.Tools;
using IntoChat.Modules.AI.Inference;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.Flutter.Workspace;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Unit.Modules.AI;

public sealed class AgentToolsOperationsFacts
{
    private static readonly BrainId Brain = new("local");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static AppOperationsEntry AppEntryOf(string appId, string title, params string[] opNames)
        => new(
            Id: new ComponentId($"app.{appId}"),
            Title: title,
            Operations: [.. opNames.Select(name => new OperationSpec(name, $"Run {name}"))]);

    [Fact]
    public async Task OperationsReturnsOnlyDeclaredOperationsForPassedAppsAndOmitsClosedApps()
    {
        AppOperationsEntry[] entries =
        [
            AppEntryOf("alpha", "Alpha", "ping", "reset"),
            AppEntryOf("beta", "Beta", "export"),
            AppEntryOf("gamma", "Gamma", "destroy"),
            new AppOperationsEntry(
                Id: new ComponentId("module.storage"),
                Title: "Storage",
                Operations: [new OperationSpec("gc", "Garbage collect")]),
        ];

        await using var os = TestHost.Local();
        var tools = AgentTools.Operations(
            edge: null,
            proxies: os.Proxies,
            conversation: "local/conversations/main",
            appIds: ["alpha", "apps/beta"],
            entries: entries);

        var names = tools.Select(static t => t.Name).ToArray();
        Assert.Equal(["alpha_ping", "alpha_reset", "beta_export"], names);
        Assert.DoesNotContain(names, static n => n.Contains("gamma", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, static n => n.Contains("storage", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task OperationsReturnsEmptyWhenNoAppsAreScoped()
    {
        AppOperationsEntry[] entries =
        [
            AppEntryOf("alpha", "Alpha", "ping"),
            AppEntryOf("beta", "Beta", "export"),
        ];

        await using var os = TestHost.Local();
        Assert.Empty(AgentTools.Operations(null, os.Proxies, "local/conversations/main", [], entries));
        Assert.Empty(AgentTools.Operations(null, os.Proxies, "local/conversations/main", ["   ", ""], entries));
    }

    [Fact]
    public async Task OperationsNormalizesAppPathsAndPrefixesCaseInsensitivelyWithoutDuplicates()
    {
        AppOperationsEntry[] entries =
        [
            AppEntryOf("alpha", "Alpha", "ping"),
            AppEntryOf("beta", "Beta", "export"),
        ];

        await using var os = TestHost.Local();
        var tools = AgentTools.Operations(
            edge: null,
            proxies: os.Proxies,
            conversation: "local/conversations/main",
            appIds: ["local/apps/ALPHA", "app.alpha", "apps/Beta", "beta"],
            entries: entries);

        Assert.Equal(["alpha_ping", "beta_export"], tools.Select(static t => t.Name).ToArray());
    }

    [Fact]
    public async Task AgentTurnLoopExposesOpenAppOperationsAndDropsThemWhenAppCloses()
    {
        // Register isolated synthetic manifests for this test so it never depends on host app assemblies.
        var openEntry = AppEntryOf("slice6-open-app", "Open Probe", "refresh");
        var closedEntry = AppEntryOf("slice6-closed-app", "Closed Probe", "secret");
        var alwaysEntry = AppEntryOf("slice6-always-app", "Always Probe", "status");
        ScreenOperationsCatalog.Register(openEntry.Id, openEntry.Title, openEntry.Operations);
        ScreenOperationsCatalog.Register(closedEntry.Id, closedEntry.Title, closedEntry.Operations);
        ScreenOperationsCatalog.Register(alwaysEntry.Id, alwaysEntry.Title, alwaysEntry.Operations);

        await using var os = TestHost.Local();
        os.Register<FakeWorkspace>();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));

        var workspace = os.Get<IWorkspace>(new NeuronId(Brain, IWorkspace.Type, "main"));
        await workspace.Show("apps/slice6-open-app", "op-open-1", 0);

        var chatClient = new RecordingChatClient();
        var services = new ServiceCollection();
        services.AddOptions<AIOptions>();
        services.AddSingleton<IAiCredentials>(new FixedAiCredentials());
        services.AddSingleton<ModelCatalog>();
        services.AddSingleton<IChatClient>(chatClient);
        services.AddSingleton<INeuronProxies>(os.Proxies);
        using var provider = services.BuildServiceProvider();

        var loop = new AgentTurnLoop(provider);

        // Turn 1: slice6-open-app is open in IWorkspace; slice6-always-app is always-on; slice6-closed-app is closed.
        var plan1 = new TurnPlan(
            ScopeId: Brain.Value,
            Conversation: $"{Brain.Value}/conversations/main",
            RunId: "run-1",
            Transcript: [],
            Summary: null,
            Input: new AiMessage("user", [new AiText("Check status")]),
            Instructions: "Be concise.",
            Contexts: [],
            Model: null,
            Options: null,
            MaxModelCalls: 4,
            Streaming: false)
        {
            IncludeComponentOperations = true,
            AlwaysOnOperationApps = ["slice6-always-app"],
        };

        await foreach (var _ in loop.Run(plan1, Ct)) { }

        var turn1Tools = Assert.Single(chatClient.SeenToolNamesPerCall);
        Assert.Contains("slice6_open_app_refresh", turn1Tools);
        Assert.Contains("slice6_always_app_status", turn1Tools);
        Assert.DoesNotContain("slice6_closed_app_secret", turn1Tools);

        // Close slice6-open-app in IWorkspace.
        var current = await workspace.Read();
        await workspace.Close("apps/slice6-open-app", "op-close-1", current.Revision);

        // Turn 2: closed app's operation disappears; always-on app remains.
        chatClient.SeenToolNamesPerCall.Clear();
        await foreach (var _ in loop.Run(plan1 with { RunId = "run-2" }, Ct)) { }

        var turn2Tools = Assert.Single(chatClient.SeenToolNamesPerCall);
        Assert.DoesNotContain("slice6_open_app_refresh", turn2Tools);
        Assert.Contains("slice6_always_app_status", turn2Tools);
        Assert.DoesNotContain("slice6_closed_app_secret", turn2Tools);
    }

    [Neuron(IWorkspace.Type)]
    private sealed class FakeWorkspace : Neuron, IWorkspace
    {
        private readonly List<WorkspaceViewRef> _openViews = [];
        private long _revision;

        public Task<WorkspaceState> Apply(WorkspaceUpdate next, string operationId, long expectedRevision)
        {
            _openViews.Clear();
            _openViews.AddRange(next.OpenViews);
            _revision++;
            return Read();
        }

        public Task<WorkspaceState> Show(string app, string operationId, long expectedRevision)
        {
            if (!_openViews.Any(v => string.Equals(v.App, app, StringComparison.OrdinalIgnoreCase)))
            {
                _openViews.Add(new WorkspaceViewRef(app, app, "full", string.Empty));
            }
            _revision++;
            return Read();
        }

        public Task<WorkspaceState> Back(string operationId, long expectedRevision) => Read();

        public Task<WorkspaceState> Home(string operationId, long expectedRevision)
        {
            _openViews.Clear();
            _revision++;
            return Read();
        }

        public Task<WorkspaceState> Close(string app, string operationId, long expectedRevision)
        {
            _openViews.RemoveAll(v => string.Equals(v.App, app, StringComparison.OrdinalIgnoreCase));
            _revision++;
            return Read();
        }

        public Task<WorkspaceState> Read()
        {
            var views = _openViews.ToArray();
            var open = views.Select(static v => v.App).ToArray();
            return Task.FromResult(new WorkspaceState(_revision, [], open) { OpenViews = views });
        }
    }

    private sealed class RecordingChatClient : IChatClient
    {
        public List<string[]> SeenToolNamesPerCall { get; } = [];

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var names = (options?.Tools ?? [])
                .OfType<AIFunction>()
                .Select(static t => t.Name)
                .Order(StringComparer.Ordinal)
                .ToArray();
            SeenToolNamesPerCall.Add(names);
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Done.")));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var response = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
            yield return new ChatResponseUpdate(ChatRole.Assistant, response.Text);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}
