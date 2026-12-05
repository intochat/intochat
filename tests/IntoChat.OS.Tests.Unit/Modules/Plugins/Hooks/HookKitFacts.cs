using DigitalBrain;
using DigitalBrain.Runtime.Http.Webhooks;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Hooks;
using IntoChat.OS.Modules.Linear;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace IntoChat.OS.Modules.Hooks.Tests.Unit;

public sealed class HookKitFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static HookOwners<ILinearHookIndex> Owners => LinearHookKeys.Owners;

    [Fact]
    public void AConnectionKeyNamesTheModulesNeuronInItsBrain()
    {
        var id = Owners.ConnectionOf("owner/connection/linear/main");
        Assert.Equal(new NeuronId(new BrainId("owner"), LinearModule.ManifestName, "connection/linear/main"), id);
    }

    [Fact]
    public async Task OnlyAHookWithExactlyOneOwnerReachesAConnection()
    {
        var proxies = new FakeNeuronProxies();
        Index(proxies, Owners.HookKey("one"), "owner/connection/linear/main");
        Index(proxies, Owners.HookKey("two"), "owner/connection/linear/a", "other/connection/linear/b");
        Index(proxies, Owners.HookKey("none"));
        await using var services = Services(proxies);

        Assert.Equal(Owners.ConnectionOf("owner/connection/linear/main"), await Owners.OwnerAsync(services, "one"));
        Assert.Null(await Owners.OwnerAsync(services, "two"));
        Assert.Null(await Owners.OwnerAsync(services, "none"));
    }

    [Fact]
    public async Task AddingAHookListsItsOwnerAndEveryHookedConnectionAndRemovingItForgetsBoth()
    {
        var proxies = new FakeNeuronProxies();
        var hook = Index(proxies, Owners.HookKey("h1"));
        var hooks = Index(proxies, Owners.HooksKey);
        await using var services = Services(proxies);

        await Owners.AddHookAsync(services, "owner/connection/linear/main", "h1");
        Assert.Equal(["owner/connection/linear/main"], hook.Keys);
        Assert.Equal(["owner/connection/linear/main"], hooks.Keys);

        await Owners.RemoveHookAsync(services, "owner/connection/linear/main", "h1");
        Assert.Empty(hook.Keys);
        Assert.Empty(hooks.Keys);
    }

    [Fact]
    public async Task AHostThatReachesNoNeuronsReadsNothingAndChangesNothing()
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        Assert.Empty(await Owners.ReadAsync(services, Owners.HooksKey));
        Assert.Null(await Owners.OwnerAsync(services, "h1"));
        await Owners.AddHookAsync(services, "owner/connection/linear/main", "h1");
        await Owners.AddHookAsync(null, "owner/connection/linear/main", "h1");
    }

    [Fact]
    public async Task EveryWalkRunsOnStartAndAFailingConnectionNeverStopsTheRest()
    {
        var proxies = new FakeNeuronProxies();
        Index(proxies, Owners.HooksKey, "owner/connection/linear/broken", "owner/connection/linear/main");
        Index(proxies, ILinearHookIndex.RevokesKey, "other/connection/linear/gone");
        var broken = Inbound(proxies, "owner/connection/linear/broken", fails: true);
        var main = Inbound(proxies, "owner/connection/linear/main");
        var gone = Inbound(proxies, "other/connection/linear/gone");
        await using var services = Services(proxies);
        using var lifetime = new StartedLifetime();
        // Swallowed failures refuse NullLogger, so the walk logs to a real logger with no providers.
        using var logs = new LoggerFactory();
        using var hooks = new ConnectorHooks<ILinearInbound>(
            services, new Ingress(), lifetime, Owners,
            [
                new(Owners.HooksKey, static target => target.RefreshHook(force: false), "refreshing"),
                new(ILinearHookIndex.RevokesKey, static target => target.RetryRevoke(), "revoking"),
            ],
            logs.CreateLogger("hooks"));

        await hooks.StartAsync(Ct);
        await gone.Revoked.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await hooks.StopAsync(Ct);

        Assert.Equal(1, broken.Refreshes);
        Assert.Equal(1, main.Refreshes);
        Assert.Equal(0, gone.Refreshes);
    }

    private static ServiceProvider Services(FakeNeuronProxies proxies)
        => new ServiceCollection().AddSingleton<DigitalBrain.Neurons.INeuronProxies>(proxies).BuildServiceProvider();

    private static FakeIndex Index(FakeNeuronProxies proxies, string key, params string[] keys)
    {
        var index = new FakeIndex { Keys = [.. keys] };
        proxies.Register<ILinearHookIndex>(SiloNeurons.IdOf(typeof(ILinearHookIndex), key), index);
        return index;
    }

    private static FakeInbound Inbound(FakeNeuronProxies proxies, string key, bool fails = false)
    {
        var inbound = new FakeInbound(fails);
        proxies.Register<ILinearInbound>(Owners.ConnectionOf(key), inbound);
        return inbound;
    }

    private sealed class FakeIndex : ILinearHookIndex
    {
        public List<string> Keys { get; init; } = [];

        public Task Add(string connectionKey)
        {
            if (!Keys.Contains(connectionKey)) { Keys.Add(connectionKey); }
            return Task.CompletedTask;
        }

        public Task Remove(string connectionKey)
        {
            Keys.Remove(connectionKey);
            return Task.CompletedTask;
        }

        public Task<string[]> Read() => Task.FromResult(Keys.ToArray());
    }

    private sealed class FakeInbound(bool fails) : ILinearInbound
    {
        public int Refreshes { get; private set; }

        public TaskCompletionSource Revoked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<WebhookOutcome> AcceptHook(LinearHookDelivery delivery, CancellationToken cancellationToken = default)
            => Task.FromResult(WebhookOutcome.Unknown);

        public Task RefreshHook(bool force)
        {
            Refreshes++;
            return fails ? Task.FromException(new InvalidOperationException("Linear is down.")) : Task.CompletedTask;
        }

        public Task<bool> RebindMcp() => Task.FromResult(false);

        public Task RetryRevoke()
        {
            Revoked.TrySetResult();
            return Task.CompletedTask;
        }

        public Task<string?> BeginSignIn(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IntoChat.OS.Modules.Linear.LinearConnectionView> Sync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IntoChat.OS.Modules.Linear.LinearConnectionView> ReadConnection(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IntoChat.OS.Modules.Linear.LinearIssueState?> CreateIssue(string teamKey, string title, string description, string? project, string? milestone, string? parentId, int priority, string[]? labels, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IntoChat.OS.Modules.Linear.LinearIssueState?> TransitionIssue(string issueKey, string statusName, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IntoChat.OS.Modules.Linear.LinearIssueState?> UpdateIssueSpec(string issueKey, string? title, string? description, string[]? addBlockedBy, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IntoChat.OS.Modules.Linear.LinearIssueState?> AssignIssue(string issueKey, string? userOrAgent, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IntoChat.OS.Modules.Linear.LinearCommentEntry?> CreateComment(string issueKey, string markdown, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IntoChat.OS.Modules.Linear.LinearMilestoneSummary?> EnsureMilestone(string projectSlug, string name, string description, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IntoChat.OS.Modules.Linear.LinearIssueState?> ReadIssue(string issueKey, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IntoChat.OS.Modules.Linear.LinearProjectState?> ReadProject(string projectSlug, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IntoChat.OS.Modules.Linear.LinearTeamState?> ReadTeam(string teamKey, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Ingress : IPublicIngress
    {
        public Uri? BaseUrl => null;

        public event Action<Uri?>? Changed { add { } remove { } }
    }

    private sealed class StartedLifetime : IHostApplicationLifetime, IDisposable
    {
        private readonly CancellationTokenSource _started = new();

        public StartedLifetime() => _started.Cancel();

        public CancellationToken ApplicationStarted => _started.Token;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication() { }

        public void Dispose() => _started.Dispose();
    }
}
