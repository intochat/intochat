using DigitalBrain;
using IntoChat.Confirmation;
using IntoChat.Neurons;
using IntoChat.Modules.Flutter.WebBrowser;
using IntoChat.Tests.Unit;

namespace IntoChat.Modules.Flutter;

// A person's confirmation answer and the embedded browser's connector reports have their own routes; neither is a UI action.
public sealed class ConfirmationAndBrowserRoutesFacts
{
    private const string Scope = "owner";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The brain's owner, as the edge stands them: only the owner answers a confirmation (owner ruling, item 906).
    private static IDisposable AsPerson(string? conversation = null) => IntoChat.Tests.TestEdge.Authority.Enter(IntoChat.Testing.TestCallers.Stand(
        IntoChat.Tests.TestEdge.Authority.Person("person-ann", "person-ann", new BrainId(Scope), conversation), IntoChat.Access.Standing.Owner));

    [Fact]
    public void TheConfirmationRouteIsOnePostPerPlan()
    {
        var routes = RouteTable.Of(ConfirmationEndpoints.Map, services => services.Known<INeuronProxies>());

        Assert.Equal(["POST /brains/{brainId}/confirmations/{**planId}"], routes);
    }

    // The screen directory lists, reads and acts; it answers no confirmation. The one answer is the confirmations route above.
    [Fact]
    public void TheScreenDirectoryAnswersNoConfirmation()
        => Assert.DoesNotContain(
            typeof(IntoChat.Modules.Flutter.Screens.IScreenDirectory).GetMethods(),
            method => method.Name.Contains("Approv", StringComparison.Ordinal));

    [Fact]
    public void TheBrowserRoutesAreConnectDisconnectAndUnavailable()
    {
        var routes = RouteTable.Of(WebBrowserEndpoints.Map, services => services.Known<INeuronProxies>());

        Assert.Equal(
            ["POST /brains/{brainId}/browsers/connect", "POST /brains/{brainId}/browsers/disconnect", "POST /brains/{brainId}/browsers/unavailable"],
            routes);
    }

    [Fact]
    public async Task APersonAnswersAPlanOfTheirBrainsInbox()
    {
        var brain = new RecordingBrain();
        using var person = AsPerson();

        await ConfirmationEndpoints.Answer("plan-3", new(true), brain, Scope, IntoChat.Tests.TestEdge.Authority.Current, Ct);

        Assert.Equal(("owner/confirmations", "plan-3", true), Assert.Single(brain.Inbox.Resolved));
    }

    // The answer is typed: a missing answer, an empty plan or one longer than 128 characters is refused before anything is resolved.
    [Fact]
    public async Task AConfirmationAnswerIsTyped()
    {
        var brain = new RecordingBrain();
        using var person = AsPerson();
        var caller = IntoChat.Tests.TestEdge.Authority.Current;

        await Assert.ThrowsAsync<ArgumentException>(() => ConfirmationEndpoints.Answer("plan-3", new(null), brain, Scope, caller, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => ConfirmationEndpoints.Answer("", new(true), brain, Scope, caller, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => ConfirmationEndpoints.Answer(new string('p', 129), new(true), brain, Scope, caller, Ct));

        Assert.Empty(brain.Inbox.Resolved);
    }

    // Only a direct person answers: a person speaking inside a conversation, an agent and an app are refused. Another brain's person
    // never reaches this brain's inbox: the route's membership filter refuses them (Gate20EdgeApprovalWallFacts, over real HTTP).
    [Fact]
    public async Task ANonDirectCallerCannotAnswer()
    {
        var brain = new RecordingBrain();
        var ann = new IntoChat.Access.Actor.Person("person-ann", "person-ann");
        IntoChat.Access.Caller[] callers =
        [
            IntoChat.Tests.TestEdge.Authority.Person("person-ann", "person-ann", new BrainId(Scope), conversation: "c-1"),
            IntoChat.Tests.TestEdge.Authority.Agent(ann, new BrainId(Scope)),
            IntoChat.Tests.TestEdge.Authority.App("owner/apps/tasks", ann, new BrainId(Scope)),
        ];

        foreach (var caller in callers)
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ConfirmationEndpoints.Answer("plan-3", new(true), brain, Scope, caller, Ct));
        }
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ConfirmationEndpoints.Answer("plan-3", new(true), brain, Scope, null, Ct));

        Assert.Empty(brain.Inbox.Resolved);
    }

    // The route's gate is the inbox's own Answerer rule, so the edge refuses up front exactly whom the inbox would not take as the person.
    [Fact]
    public async Task TheGateIsTheInboxAnswererRule()
    {
        await using var os = IntoChat.Testing.TestHost.Local();
        var brain = new BrainId(Scope);
        var ann = new IntoChat.Access.Actor.Person("ann", "acct");
        var owner = IntoChat.Testing.TestCallers.Stand(os.Edge.Person("ann", "acct", brain), IntoChat.Access.Standing.Owner);
        foreach (var caller in new[]
        {
            owner,
            // Owner ruling (item 906): a member the brain was shared with, in person, does not answer; nor does the owner's person
            // with no standing proven at an edge.
            IntoChat.Testing.TestCallers.Stand(os.Edge.Person("bob", "bob", brain), IntoChat.Access.Standing.Member),
            os.Edge.Person("ann", "acct", brain),
            os.Edge.Person("ann", "acct", brain, "chat-1"),
            os.Edge.Person(IntoChat.Capabilities.AppPrincipal.Id(Scope + "/apps/notes"), "acct", brain),
            os.Edge.Agent(ann, brain),
            os.Edge.App("app.settings", ann, brain),
            os.Edge.RelayedPerson("ann", "acct", brain),
            os.Edge.VerifiedRemotePerson("ann", "acct", brain),
            os.Edge.Scheduler(brain),
        })
        {
            var refused = Record.Exception(() => ShellPresenceGate.RequireDirectPerson(caller, Scope)) is UnauthorizedAccessException;
            Assert.Equal(IntoChat.Confirmation.Answerer.Of(caller, brain).IsPerson && caller.IsOwnerPresent, !refused);
            Assert.Equal(ReferenceEquals(caller, owner), !refused);
        }

        // OS-64: a person under an app principal is no person in person, at the gate or in the inbox.
        var appPrincipal = os.Edge.Person(IntoChat.Capabilities.AppPrincipal.Id(Scope + "/apps/notes"), "acct", brain);
        Assert.Throws<UnauthorizedAccessException>(() => ShellPresenceGate.RequireDirectPerson(appPrincipal, Scope));
        Assert.False(IntoChat.Confirmation.Answerer.Of(appPrincipal, brain).IsPerson);
    }

    // #698 delta review B-1: the confirmation gate and view compare the brain by the id they are given, so an @-scope (system)
    // brain is never re-parsed as a user brain id (which throws). Its owner passes the gate and gets the answer buttons; a member is
    // refused and gets none. (The /brains/{brainId} routes answer 400 to an @ id before any handler: BrainRouteGroups.Session.)
    [Fact]
    public void AnAtScopeBrainsOwnerPassesTheConfirmationGateAndAMemberIsRefused()
    {
        var ops = BrainId.System("ops");
        var edge = IntoChat.Tests.TestEdge.Authority;
        var owner = IntoChat.Testing.TestCallers.Stand(edge.Person("ann", "acct", ops), IntoChat.Access.Standing.Owner);
        var member = IntoChat.Testing.TestCallers.Stand(edge.Person("bob", "bob", ops), IntoChat.Access.Standing.Member);

        ShellPresenceGate.RequireDirectPerson(owner, ops.Value);
        Assert.Throws<UnauthorizedAccessException>(() => ShellPresenceGate.RequireDirectPerson(member, ops.Value));
        Assert.True(ShellPresenceGate.IsOwnerInPerson(owner, ops.Value));
        Assert.False(ShellPresenceGate.IsOwnerInPerson(member, ops.Value));
        Assert.False(ShellPresenceGate.IsOwnerInPerson(owner, "ops"));
        Assert.NotNull(IntoChat.Modules.Flutter.Views.ConfirmationView.Render(new ConfirmationInbox(0, []), owner, ops.Value));
        Assert.NotNull(IntoChat.Modules.Flutter.Views.ConfirmationView.Render(new ConfirmationInbox(0, []), member, ops.Value));
    }

    [Fact]
    public async Task TheBrowserRoutesReachTheNamedBrowser()
    {
        var brain = new RecordingBrain();
        const string name = "owner/apps/researcher/browser";

        await WebBrowserEndpoints.Connect(new(name, 9222, "session-1"), brain, Scope, Ct);
        await WebBrowserEndpoints.Disconnect(new(name, "session-1"), brain, Scope, Ct);
        await WebBrowserEndpoints.Unavailable(new(name, "No WebView2 runtime."), brain, Scope, Ct);
        await WebBrowserEndpoints.Unavailable(new(name, null), brain, Scope, Ct);

        Assert.Equal(
            [
                (name, "connect 9222 session-1"),
                (name, "disconnect session-1"),
                (name, "unavailable No WebView2 runtime."),
                (name, "unavailable The browser is unavailable."),
            ],
            brain.Browser.Calls);
    }

    // A browser is named by its app UI in this brain; another brain's name, a name outside the app UI, and a missing session or
    // port are refused before the browser neuron is called.
    [Fact]
    public async Task ABrowserReportIsForThisBrainsAppUiAndTyped()
    {
        var brain = new RecordingBrain();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => WebBrowserEndpoints.Connect(new("other/apps/researcher/browser", 9222, "s"), brain, Scope, Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => WebBrowserEndpoints.Connect(new("owner/identity/vault", 9222, "s"), brain, Scope, Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => WebBrowserEndpoints.Unavailable(new(null, "x"), brain, Scope, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => WebBrowserEndpoints.Connect(new("owner/apps/researcher/browser", null, "s"), brain, Scope, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => WebBrowserEndpoints.Connect(new("owner/apps/researcher/browser", 9222, null), brain, Scope, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => WebBrowserEndpoints.Disconnect(new("owner/apps/researcher/browser", ""), brain, Scope, Ct));

        Assert.Empty(brain.Browser.Calls);
    }

    private sealed class RecordingBrain : INeuronProxies
    {
        public RecordingInbox Inbox { get; } = new();
        public RecordingBrowser Browser { get; } = new();

        public T Get<T>(NeuronId id) where T : class
        {
            var key = id.Brain.Value + "/" + id.Key;
            if (typeof(T) == typeof(IConfirmations)) { Inbox.Key = key; return (T)(object)Inbox; }
            if (typeof(T) == typeof(IWebBrowserConnector)) { Browser.Key = key; return (T)(object)Browser; }
            throw new InvalidOperationException($"No {typeof(T).Name} in this fake.");
        }
    }

    private sealed class RecordingInbox : IConfirmations
    {
        public string Key { get; set; } = "";
        public List<(string Key, string PlanId, bool Approve)> Resolved { get; } = [];
        public Task Request(ConfirmationRequest request) => Task.CompletedTask;
        public Task<ConfirmationAnswer?> Get(string id) => Task.FromResult<ConfirmationAnswer?>(null);
        public Task Cancel(string id) => Task.CompletedTask;
        public Task<ConfirmationRequested[]> Pending() => Task.FromResult<ConfirmationRequested[]>([]);
        public Task Answer(string id, bool approved, int? selectedOption = null) { Resolved.Add((Key, id, approved)); return Task.CompletedTask; }
    }

    private sealed class RecordingBrowser : IWebBrowserConnector
    {
        public string Key { get; set; } = "";
        public List<(string Key, string Call)> Calls { get; } = [];
        public Task Connect(int port, string sessionId) { Calls.Add((Key, $"connect {port} {sessionId}")); return Task.CompletedTask; }
        public Task Disconnect(string sessionId) { Calls.Add((Key, $"disconnect {sessionId}")); return Task.CompletedTask; }
        public Task Unavailable(string reason) { Calls.Add((Key, $"unavailable {reason}")); return Task.CompletedTask; }
    }
}
