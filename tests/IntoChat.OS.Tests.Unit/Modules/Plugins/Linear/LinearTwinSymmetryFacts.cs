using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Linear.Signals;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Linear.Tests.Unit;

public sealed class LinearTwinSymmetryFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void ILinearTeam_HasNoDefaultNeuronKeyAttribute()
    {
        Assert.Null(DefaultNeuronKeyAttribute.Of(typeof(ILinearTeam)));
    }

    [Fact]
    public async Task CreateIssue_WithoutActiveLinearConnection_ThrowsInvalidOperationException()
    {
        var catalogState = new FakeCatalogState();
        await using var services = new ServiceCollection()
            .AddSingleton(catalogState)
            .AddSingleton(new FakeLinearBackend())
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<LinearTeamNeuron>();
        os.Register<LinearProjectNeuron>();
        os.Register<LinearIssueNeuron>();
        os.Register<FakeConnectionCatalog>();
        os.Register<FakeLinearInbound>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var team = os.Brain.Get<ILinearTeam>("ACME");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            team.CreateIssue("Offline fabrication must fail", ct: Ct));

        Assert.Contains("No active Linear connection", error.Message, StringComparison.Ordinal);
        Assert.Empty((await team.State(Ct)).Issues);
    }

    [Fact]
    public async Task CreateIssue_WhenInboundReturnsNull_ThrowsInvalidOperationException()
    {
        var catalogState = new FakeCatalogState
        {
            Rows =
            [
                new CatalogRow("owner/connection/linear/main", LinearModule.ManifestName, "main", ConnectionStatus.Connected, "Acme", DateTimeOffset.UtcNow),
            ],
        };
        var backend = new FakeLinearBackend { ReturnNullOnCreate = true };

        await using var services = new ServiceCollection()
            .AddSingleton(catalogState)
            .AddSingleton(backend)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<LinearTeamNeuron>();
        os.Register<LinearProjectNeuron>();
        os.Register<LinearIssueNeuron>();
        os.Register<FakeConnectionCatalog>();
        os.Register<FakeLinearInbound>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var team = os.Brain.Get<ILinearTeam>("ACME");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            team.CreateIssue("Null inbound return must fail", ct: Ct));

        Assert.Contains("did not return a created issue", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateIssue_OutboundAndInboundWebhook_EmitSymmetricLinearIssueCreatedFromLinearIssueNeuron()
    {
        var createdAt = new DateTimeOffset(2026, 12, 3, 8, 0, 0, TimeSpan.Zero);
        const string organizationId = "org-acme-1";
        const string issueUuid = "iss-uuid-101";
        const string identifier = "ACME-1";
        const string title = "Unify Linear aggregate twin publisher";
        const string description = "Ensure inbound and outbound emit identical LinearIssueCreated from linear.issue.";
        const string url = "https://linear.app/acme/issue/ACME-1";
        string[] labels = ["architecture", "twins"];

        var outboundCatalog = new FakeCatalogState
        {
            Rows =
            [
                new CatalogRow("owner/connection/linear/main", LinearModule.ManifestName, "main", ConnectionStatus.Connected, "Acme", createdAt),
            ],
        };
        var outboundBackend = new FakeLinearBackend
        {
            OrganizationId = organizationId,
            OrganizationName = "Acme",
            NextIssueId = issueUuid,
            NextIdentifier = identifier,
            NextUrl = url,
            FixedNow = createdAt,
        };

        await using var outboundServices = new ServiceCollection()
            .AddSingleton(outboundCatalog)
            .AddSingleton(outboundBackend)
            .AddSingleton(new RecordingProbeState())
            .BuildServiceProvider();

        await using var outboundOs = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = outboundServices;
        });
        outboundOs.Register<LinearTeamNeuron>();
        outboundOs.Register<LinearProjectNeuron>();
        outboundOs.Register<LinearIssueNeuron>();
        outboundOs.Register<FakeConnectionCatalog>();
        outboundOs.Register<FakeLinearInbound>();
        outboundOs.Register<LinearIssueSubscriberNeuron>();

        using var outboundCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await using var outboundStream = outboundOs.Brain.On<LinearIssueCreated>(ct: outboundCts.Token).GetAsyncEnumerator(outboundCts.Token);

        BrainEvent<LinearIssueCreated> outboundEvent;
        using (outboundOs.Edge.Enter(outboundOs.Edge.Person("owner", "owner", OwnerBrain)))
        {
            var team = outboundOs.Brain.Get<ILinearTeam>("ACME");
            var summary = await team.CreateIssue(
                title,
                description,
                project: "platform-core",
                milestone: "Phase Alpha",
                priority: 2,
                labels: labels,
                ct: Ct);
            await outboundOs.Idle();

            Assert.Equal(identifier, summary.Identifier);
            Assert.Equal(url, summary.Url);
            Assert.True(await outboundStream.MoveNextAsync().AsTask().WaitAsync(Ct));
            outboundEvent = outboundStream.Current;
        }

        // Echoing the exact create webhook after outbound CreateIssue must be idempotently deduplicated.
        using (outboundOs.Edge.Enter(outboundOs.Edge.Module(LinearModule.ManifestName, OwnerBrain)))
        {
            var sync = outboundOs.Brain.Get<ILinearIssueSync>(LinearKeys.IssueId(OwnerBrain, identifier));
            await sync.ApplyWebhookEvent(
                new LinearWebhookEvent(
                    Delivery: "del-echo-1",
                    Type: "Issue",
                    Action: "create",
                    OrganizationId: organizationId,
                    IssueId: issueUuid,
                    Identifier: identifier,
                    Title: title,
                    Url: url,
                    State: "Todo",
                    Team: "ACME",
                    UpdatedAt: createdAt,
                    Priority: 2,
                    Description: description,
                    Project: "platform-core",
                    Milestone: "Phase Alpha",
                    Labels: labels,
                    CreatedAt: createdAt),
                organizationId,
                Ct);

            var duplicateNext = outboundStream.MoveNextAsync().AsTask();
            await outboundOs.Idle();
            Assert.False(duplicateNext.IsCompleted);
            await outboundCts.CancelAsync();
            try
            {
                await duplicateNext;
            }
            catch (OperationCanceledException)
            {
                // Expected cancellation when shutting down stream probe.
            }
        }

        var probe = outboundServices.GetRequiredService<RecordingProbeState>();
        Assert.Single(probe.Received);

        // Now deliver the same issue creation via inbound webhook on a clean brain.
        await using var inboundOs = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        inboundOs.Register<LinearTeamNeuron>();
        inboundOs.Register<LinearProjectNeuron>();
        inboundOs.Register<LinearIssueNeuron>();

        await using var inboundStream = inboundOs.Brain.On<LinearIssueCreated>(ct: Ct).GetAsyncEnumerator(Ct);

        BrainEvent<LinearIssueCreated> inboundEvent;
        using (inboundOs.Edge.Enter(inboundOs.Edge.Module(LinearModule.ManifestName, OwnerBrain)))
        {
            var sync = inboundOs.Brain.Get<ILinearIssueSync>(LinearKeys.IssueId(OwnerBrain, identifier));
            await sync.ApplyWebhookEvent(
                new LinearWebhookEvent(
                    Delivery: "del-inbound-1",
                    Type: "Issue",
                    Action: "create",
                    OrganizationId: organizationId,
                    IssueId: issueUuid,
                    Identifier: identifier,
                    Title: title,
                    Url: url,
                    State: "Todo",
                    Team: "ACME",
                    UpdatedAt: createdAt,
                    Priority: 2,
                    Description: description,
                    Project: "platform-core",
                    Milestone: "Phase Alpha",
                    Labels: labels,
                    CreatedAt: createdAt),
                organizationId,
                Ct);

            Assert.True(await inboundStream.MoveNextAsync().AsTask().WaitAsync(Ct));
            inboundEvent = inboundStream.Current;
        }

        Assert.Equal(LinearKeys.IssueId(OwnerBrain, identifier), outboundEvent.Publisher);
        Assert.Equal(outboundEvent.Publisher, inboundEvent.Publisher);
        Assert.Equal(inboundEvent.Signal.IssueId, outboundEvent.Signal.IssueId);
        Assert.Equal(inboundEvent.Signal.Identifier, outboundEvent.Signal.Identifier);
        Assert.Equal(inboundEvent.Signal.Title, outboundEvent.Signal.Title);
        Assert.Equal(inboundEvent.Signal.Url, outboundEvent.Signal.Url);
        Assert.Equal(inboundEvent.Signal.Status, outboundEvent.Signal.Status);
        Assert.Equal(inboundEvent.Signal.Priority, outboundEvent.Signal.Priority);
        Assert.Equal(inboundEvent.Signal.Assignee, outboundEvent.Signal.Assignee);
        Assert.Equal(inboundEvent.Signal.Team, outboundEvent.Signal.Team);
        Assert.Equal(inboundEvent.Signal.Project, outboundEvent.Signal.Project);
        Assert.Equal(inboundEvent.Signal.Milestone, outboundEvent.Signal.Milestone);
        Assert.Equal(inboundEvent.Signal.Labels, outboundEvent.Signal.Labels);
        Assert.Equal(inboundEvent.Signal.Blocks, outboundEvent.Signal.Blocks);
        Assert.Equal(inboundEvent.Signal.BlockedBy, outboundEvent.Signal.BlockedBy);
        Assert.Equal(inboundEvent.Signal.SubjectKey, outboundEvent.Signal.SubjectKey);
        Assert.Equal(inboundEvent.Signal.Version, outboundEvent.Signal.Version);
    }

    private sealed class FakeCatalogState
    {
        public CatalogRow[] Rows { get; init; } = [];
    }

    private sealed class FakeLinearBackend
    {
        public bool ReturnNullOnCreate { get; init; }
        public string OrganizationId { get; init; } = "org-1";
        public string OrganizationName { get; init; } = "Acme";
        public string NextIssueId { get; init; } = "iss-1";
        public string NextIdentifier { get; init; } = "ACME-1";
        public string NextUrl { get; init; } = "https://linear.app/acme/issue/ACME-1";
        public DateTimeOffset FixedNow { get; init; } = DateTimeOffset.UtcNow;
    }

    private sealed class RecordingProbeState
    {
        public List<LinearIssueCreated> Received { get; } = [];
    }

    [Neuron(IConnectionCatalog.TypeName)]
    private sealed class FakeConnectionCatalog(FakeCatalogState state) : Neuron, IConnectionCatalog
    {
        public Task Subscribed() => Task.CompletedTask;

        public Task<ConnectionCatalog> Read()
            => Task.FromResult(new ConnectionCatalog { Rows = state.Rows, Revision = 1 });
    }

    [Neuron(LinearModule.ManifestName)]
    private sealed class FakeLinearInbound(FakeLinearBackend backend) : Neuron, ILinearInbound
    {
        public Task<WebhookOutcome> AcceptHook(LinearHookDelivery delivery, CancellationToken cancellationToken = default)
            => Task.FromResult(WebhookOutcome.Accepted);

        public Task RefreshHook(bool force) => Task.CompletedTask;

        public Task<bool> RebindMcp() => Task.FromResult(false);

        public Task RetryRevoke() => Task.CompletedTask;

        public Task<string?> BeginSignIn(CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(null);

        public Task<LinearConnectionView> Sync(CancellationToken cancellationToken = default)
            => ReadConnection(cancellationToken);

        public Task<LinearConnectionView> ReadConnection(CancellationToken cancellationToken = default)
            => Task.FromResult(new LinearConnectionView(
                "main",
                Connected: true,
                backend.OrganizationId,
                backend.OrganizationName,
                UrlKey: "acme",
                Viewer: "Ada",
                KnownIssueCount: 0,
                LastSyncedAt: backend.FixedNow,
                LastWebhookAt: null));

        public Task<LinearIssueState?> CreateIssue(
            string teamKey,
            string title,
            string description,
            string? project,
            string? milestone,
            string? parentId,
            int priority,
            string[]? labels,
            CancellationToken ct = default)
        {
            if (backend.ReturnNullOnCreate)
            {
                return Task.FromResult<LinearIssueState?>(null);
            }

            return Task.FromResult<LinearIssueState?>(new LinearIssueState
            {
                Id = backend.NextIssueId,
                Identifier = backend.NextIdentifier,
                Title = title,
                Description = description,
                Url = backend.NextUrl,
                Status = "Todo",
                Priority = priority,
                Team = teamKey,
                Project = project,
                Milestone = milestone,
                ParentId = parentId,
                Labels = labels ?? [],
                CreatedAt = backend.FixedNow,
                UpdatedAt = backend.FixedNow,
            });
        }

        public Task<LinearIssueState?> TransitionIssue(string issueKey, string statusName, CancellationToken ct = default)
            => Task.FromResult<LinearIssueState?>(null);

        public Task<LinearIssueState?> UpdateIssueSpec(string issueKey, string? title, string? description, string[]? addBlockedBy, CancellationToken ct = default)
            => Task.FromResult<LinearIssueState?>(null);

        public Task<LinearIssueState?> AssignIssue(string issueKey, string? userOrAgent, CancellationToken ct = default)
            => Task.FromResult<LinearIssueState?>(null);

        public Task<LinearCommentEntry?> CreateComment(string issueKey, string markdown, CancellationToken ct = default)
            => Task.FromResult<LinearCommentEntry?>(null);

        public Task<LinearMilestoneSummary?> EnsureMilestone(string projectSlug, string name, string description, CancellationToken ct = default)
            => Task.FromResult<LinearMilestoneSummary?>(null);

        public Task<LinearIssueState?> ReadIssue(string issueKey, CancellationToken ct = default)
            => Task.FromResult<LinearIssueState?>(null);

        public Task<LinearProjectState?> ReadProject(string projectSlug, CancellationToken ct = default)
            => Task.FromResult<LinearProjectState?>(null);

        public Task<LinearTeamState?> ReadTeam(string teamKey, CancellationToken ct = default)
            => Task.FromResult<LinearTeamState?>(null);
    }

    [Neuron("test.linear-issue-subscriber")]
    [Reacts(typeof(ILinearIssue), typeof(LinearIssueCreated))]
    private sealed class LinearIssueSubscriberNeuron(RecordingProbeState state) : Neuron
    {
        [On]
        public Task On(LinearIssueCreated created)
        {
            state.Received.Add(created);
            return Task.CompletedTask;
        }
    }
}
