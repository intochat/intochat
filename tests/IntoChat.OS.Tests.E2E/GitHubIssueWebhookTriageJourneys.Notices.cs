using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http.Webhooks;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Integrations;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.GitHub.Webhook;
using IntoChat.OS.Modules.Notifications;
using IntoChat.Sdk;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.E2E;

// #848 journeys on the same in-process OS host: an assigned issue, a Linear workspace's own webhook, and a GitHub delivery IntoChat
// Cloud forwards for the shared App each reach the isolated hooks listener and end as a notice in the owner's inbox, once per
// delivery. Nothing starts Ino's notice follower: the kernel wakes it on the first signal a connection journals.
public sealed partial class GitHubIssueWebhookTriageJourneys
{
    // An obviously fake key: the prefix Linear uses, then filler.
    private static readonly string LinearApiKey = "lin_api_" + new string('y', 24);
    private const string LinearOrganization = "org-journey";

    [Fact]
    public async Task AnIssueAssignedOnGitHubBecomesAnInoNoticeOnce()
    {
        var webhookSecret = new string('a', 24);
        await using var host = await GitHubWebhookOsHost.StartAsync(IntegrationStatus.Partial, [],
            new Dictionary<string, string>(StringComparer.Ordinal) { ["WebhookSecret"] = webhookSecret });

        const string brain = "ghassign";
        var connId = new NeuronId(new BrainId(brain), "github", "connection/github/main");
        using (host.StampPerson(brain))
        {
            await SiloNeurons.Get<IConnectionInbound>(host.Services, connId).AcceptGrant(new OAuthGrant(
                "pat", "github_pat_" + new string('c', 32), null, null, "", "intochat/os", """{"auth_kind":"pat"}"""));
        }

        var delivery = Guid.NewGuid().ToString();
        var payload = JsonSerializer.Serialize(new
        {
            action = "assigned",
            repository = new { id = 54321, name = "os", full_name = "intochat/os", owner = new { login = "intochat" } },
            issue = new { number = 77, title = "Crash on start" },
            assignee = new { login = "owner" },
        });
        using (var first = await host.PostSignedWebhookAsync(webhookSecret, delivery, "issues", payload, Ct))
        {
            Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        }

        using (var again = await host.PostSignedWebhookAsync(webhookSecret, delivery, "issues", payload, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        var notices = await host.WaitForNoticesAsync(brain, items => items.Any(n => n.Title.Contains("assigned", StringComparison.Ordinal)), Ct);
        var assigned = Assert.Single(notices, n => n.Title.Contains("assigned", StringComparison.Ordinal));
        Assert.Equal("Issue intochat/os#77 assigned to owner", assigned.Title);
        Assert.Equal(NotificationPriority.High, assigned.Priority);
        Assert.Equal("github", assigned.Category);
    }

    // A Linear workspace connected with a personal API key creates its own organization webhook for the public hooks URL. Linear's
    // signed delivery to it becomes LinearIssueChanged and LinearCommentAdded; a redelivery is a duplicate, a forged or stale one
    // is refused, and the Linear MCP tools are bound to the key.
    [Fact]
    public async Task ALinearWebhookReachesTheWorkspaceAndBecomesInoNoticesWhileForgeriesAreRefused()
    {
        await using var host = await GitHubWebhookOsHost.StartAsync(IntegrationStatus.Unconfigured, [], []);
        const string brain = "linearhook";
        var connId = new NeuronId(new BrainId(brain), "linear", "connection/linear/main");
        using (host.StampPerson(brain))
        {
            var view = await SiloNeurons.Get<IConnection>(host.Services, connId).Connect("api-key", LinearApiKey);
            Assert.Equal(ConnectionStatus.Connected, view.Status);
            Assert.Equal("Journey Co", view.Account);
        }

        var (url, secret) = Assert.Single(host.LinearApi.Webhooks.Values);
        Assert.Equal(GitHubWebhookOsHost.PublicUrl.Host, url.Host);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var issue = $$$"""{"action":"create","type":"Issue","organizationId":"{{{LinearOrganization}}}","webhookTimestamp":{{{now}}},"url":"https://linear.app/journey/issue/ENG-7","data":{"id":"issue-7","identifier":"ENG-7","title":"Sync fails","state":{"name":"Todo"},"team":{"key":"ENG"},"updatedAt":"2026-11-30T12:00:00.000Z"}}""";
        using (var created = await PostLinearAsync(host, url, secret, "lin-del-1", issue))
        {
            Assert.Equal(HttpStatusCode.Accepted, created.StatusCode);
        }

        using (var redelivered = await PostLinearAsync(host, url, secret, "lin-del-1", issue))
        {
            Assert.Equal(HttpStatusCode.OK, redelivered.StatusCode);
        }

        using (var forged = await PostLinearAsync(host, url, "not-the-signing-secret-0000", "lin-del-2", issue))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, forged.StatusCode);
        }

        var stale = issue.Replace($"\"webhookTimestamp\":{now}", $"\"webhookTimestamp\":{now - 120_000}", StringComparison.Ordinal);
        using (var old = await PostLinearAsync(host, url, secret, "lin-del-3", stale))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, old.StatusCode);
        }

        var comment = $$$$"""{"action":"create","type":"Comment","organizationId":"{{{{LinearOrganization}}}}","webhookTimestamp":{{{{now}}}},"url":"https://linear.app/journey/issue/ENG-7#comment-1","data":{"id":"comment-1","issueId":"issue-7","user":{"name":"Bob"},"issue":{"id":"issue-7","identifier":"ENG-7"}}}""";
        using (var commented = await PostLinearAsync(host, url, secret, "lin-del-4", comment))
        {
            Assert.Equal(HttpStatusCode.Accepted, commented.StatusCode);
        }

        var notices = await host.WaitForNoticesAsync(brain, items => items.Count(n => n.Category == "linear") == 2, Ct);
        Assert.Contains(notices, n => n.Title == "New Linear issue ENG-7" && n.ActionUrl == "https://linear.app/journey/issue/ENG-7");
        Assert.Contains(notices, n => n.Title == "Bob commented on ENG-7");

        using (host.StampPerson(brain))
        {
            var issues = await SiloNeurons.Get<ILinearWorkspace>(host.Services, connId).ReadIssues();
            Assert.Equal("ENG-7", Assert.Single(issues).Identifier);
        }
    }

    // A desktop has no GitHub App webhook secret. Signed in with an App user token (ghu_), its connection registers its hook URL
    // with IntoChat Cloud for the installation that token reaches (the token is the ownership proof). The cloud forwards the
    // original delivery to that URL with a service assertion for this brain, the hook's origin and the exact body; the hooks
    // listener lets it in once, and refuses a replayed assertion or one signed by another key.
    [Fact]
    public async Task AGitHubDeliveryForwardedByTheCloudIsAppliedOnceAndAForgedForwardIsRefused()
    {
        await using var host = await GitHubWebhookOsHost.StartAsync(IntegrationStatus.Unconfigured, [], []);
        const string brain = "ghforward";
        const string userToken = "ghu_desktop_device_token_0000000000";
        var connId = new NeuronId(new BrainId(brain), "github", "connection/github/main");
        using (host.StampPerson(brain))
        {
            await SiloNeurons.Get<IConnectionInbound>(host.Services, connId).AcceptGrant(new OAuthGrant(
                "device", userToken, "ghr_refresh_token", null, "", "intochat/os", "{}"));
        }

        var registration = Assert.Single(host.Broker.Registrations);
        Assert.Equal((9001L, userToken), (registration.InstallationId, registration.AccessToken));
        var hookUrl = new Uri(registration.HookUrl);
        Assert.Equal(GitHubWebhookOsHost.PublicUrl.Host, hookUrl.Host);
        Assert.Contains(host.Broker.CatchUps, c => c.InstallationId == 9001);

        var body = Encoding.UTF8.GetBytes(BuildIssueWebhookJson(action: "opened", issueNumber: 501, repositoryId: 54321, installationId: 9001));
        var delivery = Guid.NewGuid().ToString();
        using (var forwarded = await ForwardAsync(host, hookUrl, body, delivery, brain, host.CloudKey, "jti-501"))
        {
            Assert.Equal(HttpStatusCode.Accepted, forwarded.StatusCode);
        }

        using (var replayed = await ForwardAsync(host, hookUrl, body, delivery, brain, host.CloudKey, "jti-501"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, replayed.StatusCode);
        }

        using (var redelivered = await ForwardAsync(host, hookUrl, body, delivery, brain, host.CloudKey, "jti-501-catch-up"))
        {
            Assert.Equal(HttpStatusCode.OK, redelivered.StatusCode);
        }

        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using (var forged = await ForwardAsync(host, hookUrl, body, Guid.NewGuid().ToString(), brain, otherKey, "jti-forged"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, forged.StatusCode);
        }

        using (var otherBrain = await ForwardAsync(host, hookUrl, body, Guid.NewGuid().ToString(), "someone-else", host.CloudKey, "jti-other"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, otherBrain.StatusCode);
        }

        var notices = await host.WaitForNoticesAsync(brain, items => items.Any(n => n.Title == "New issue: intochat/os#501"), Ct);
        Assert.Single(notices, n => n.Title == "New issue: intochat/os#501");
    }

    // The owner's choice for Linear: a linked desktop signs in through IntoChat Cloud. The app starts it, the browser finishes it
    // at the cloud, and the connection, which asks the cloud only while the sign-in is pending, exchanges its PKCE verifier and
    // connects.
    [Fact]
    public async Task ALinearSignInBrokeredByTheCloudConnectsOnceTheBrowserCameBack()
    {
        await using var host = await GitHubWebhookOsHost.StartAsync(IntegrationStatus.Unconfigured, [], []);
        const string brain = "linearbroker";
        var connId = new NeuronId(new BrainId(brain), "linear", "connection/linear/main");
        string? url;
        using (host.StampPerson(brain))
        {
            url = await SiloNeurons.Get<ILinearWorkspace>(host.Services, connId).BeginSignIn(Ct);
        }

        var state = Assert.Single(host.Broker.PendingSignIns);
        Assert.StartsWith("https://linear.app/oauth/authorize", url, StringComparison.Ordinal);
        host.Broker.CompleteSignIn(state, new BrokerTokens(LinearApiKey, "Bearer", 86400, "refresh-1", null, "read write"));

        ConnectionView? view = null;
        await UntilAsync(async () =>
        {
            using (host.StampPerson(brain))
            {
                view = await SiloNeurons.Get<IConnection>(host.Services, connId).Read();
            }

            // Connected, and its organization webhook made, in the same turn that finished the sign-in.
            return view.Status == ConnectionStatus.Connected && !host.LinearApi.Webhooks.IsEmpty;
        }, Ct);
        Assert.Equal((ConnectionStatus.Connected, "oauth", "Journey Co"), (view!.Status, view.AuthMethodId, view.Account));
        Assert.Empty(host.Broker.PendingSignIns);
        Assert.Single(host.LinearApi.Webhooks);
    }

    private static Task<HttpResponseMessage> PostLinearAsync(GitHubWebhookOsHost host, Uri url, string secret, string delivery, string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        return host.PostHookAsync(url.AbsolutePath, body, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Linear-Delivery"] = delivery,
            ["Linear-Event"] = "Issue",
            ["Linear-Signature"] = WebhookSignature.Sign(WebhookScheme.Linear, body, WebhookSignature.SecretBytes(secret)),
        }, Ct);
    }

    // IntoChat Cloud's forward: the original body and GitHub headers, without X-Hub-Signature-256, and a service assertion.
    private static Task<HttpResponseMessage> ForwardAsync(GitHubWebhookOsHost host, Uri hookUrl, byte[] body, string delivery, string subject, ECDsa key, string jti)
    {
        var token = ServiceAssertion.Sign(new ServiceAssertionClaims("intochat-cloud", WebhookRoutes.AudienceOf(hookUrl), WebhookRoutes.ForwardOperation,
            ServiceAssertion.Request("POST", hookUrl.PathAndQuery, body), jti, DateTimeOffset.UtcNow.AddSeconds(30), subject), key, TimeProvider.System);
        return host.PostHookAsync(hookUrl.PathAndQuery, body, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["X-GitHub-Event"] = "issues",
            ["X-GitHub-Delivery"] = delivery,
            ["X-GitHub-Hook-Installation-Target-ID"] = "9001",
            ["X-GitHub-Hook-Installation-Target-Type"] = "integration",
            ["Authorization"] = ServiceAssertion.Scheme + " " + token,
        }, Ct);
    }

    private sealed partial class GitHubWebhookOsHost
    {
        public async Task<NotificationItem[]> WaitForNoticesAsync(string brain, Func<NotificationItem[], bool> done, CancellationToken ct)
        {
            NotificationItem[] items = [];
            try
            {
                await UntilAsync(async () =>
                {
                    using (StampPerson(brain))
                    {
                        items = await SiloNeurons.Get<INotificationsInbox>(Services, INotificationsInbox.Key(brain)).ListAsync(100, cancellationToken: ct);
                    }

                    return done(items);
                }, ct);
            }
            catch (Xunit.Sdk.XunitException)
            {
                var grains = Services.GetRequiredService<Orleans.IGrainFactory>();
                var follower = grains.GetGrain<DigitalBrain.Runtime.Orleans.Hosting.INeuronHost>(
                    Orleans.Runtime.GrainId.Create("neuron.host", new NeuronId(new BrainId(brain), IntoChat.OS.Apps.Ino.InoNotices.TypeName, IntoChat.OS.Apps.Ino.InoNotices.DefaultKey).ToString()));
                using var asKernel = Edge.EnterKernel(new BrainId(brain));
                var state = await follower.InspectState(ct);
                throw new Xunit.Sdk.XunitException($"Notices never arrived. Inbox: [{string.Join(" | ", items.Select(i => i.Title))}]; follower state: {state}");
            }

            return items;
        }
    }

    internal sealed class JourneyLinearApi : ILinearApi
    {
        private int _next;

        // Linear's organization webhooks, by id: where each points and the secret it signs with.
        public ConcurrentDictionary<string, (Uri Url, string Secret)> Webhooks { get; } = new(StringComparer.Ordinal);

        public Task<LinearIdentity> ReadIdentityAsync(string token, CancellationToken ct)
            => token == LinearApiKey
                ? Task.FromResult(new LinearIdentity(LinearOrganization, "Journey Co", "journey", "Owner"))
                : throw new LinearAccessDeniedException("Linear refused the credential.");

        public Task<LinearIssueSnapshot[]> ListIssuesUpdatedSinceAsync(string token, DateTimeOffset since, CancellationToken ct) => Task.FromResult<LinearIssueSnapshot[]>([]);

        public Task<LinearComment[]> ListCommentsCreatedSinceAsync(string token, DateTimeOffset since, CancellationToken ct) => Task.FromResult<LinearComment[]>([]);

        public Task<string?> CreateWebhookAsync(string token, Uri url, string secret, CancellationToken ct)
        {
            var id = $"wh-{Interlocked.Increment(ref _next)}";
            Webhooks[id] = (url, secret);
            return Task.FromResult<string?>(id);
        }

        public Task<bool> UpdateWebhookAsync(string token, string webhookId, Uri url, string secret, CancellationToken ct)
        {
            if (!Webhooks.ContainsKey(webhookId)) { return Task.FromResult(false); }
            Webhooks[webhookId] = (url, secret);
            return Task.FromResult(true);
        }

        public Task DeleteWebhookAsync(string token, string webhookId, CancellationToken ct)
        {
            Webhooks.TryRemove(webhookId, out _);
            return Task.CompletedTask;
        }

        public Task<LinearRevokeResult> RevokeAsync(string clientId, string? clientSecret, string accessToken, string? refreshToken, Func<Task> refreshRevoked, CancellationToken ct) => Task.FromResult(new LinearRevokeResult(LinearRevocation.Revoked, refreshToken is not null));
    }

    // GitHub's webhook administration as a direct-token connection uses it, in memory.
    internal sealed class JourneyHookApi : IGitHubHookApi
    {
        private long _next = 900;

        public ConcurrentDictionary<long, (string Repository, Uri Url, string Secret)> Hooks { get; } = new();

        public Task<long?> CreateRepositoryHookAsync(string token, GitHubRepository repository, Uri url, string secret, CancellationToken ct)
        {
            var id = Interlocked.Increment(ref _next);
            Hooks[id] = ($"{repository.Owner}/{repository.Name}", url, secret);
            return Task.FromResult<long?>(id);
        }

        public Task<bool> UpdateRepositoryHookAsync(string token, GitHubRepository repository, long hookId, Uri url, string secret, CancellationToken ct)
        {
            if (!Hooks.ContainsKey(hookId)) { return Task.FromResult(false); }
            Hooks[hookId] = ($"{repository.Owner}/{repository.Name}", url, secret);
            return Task.FromResult(true);
        }

        public Task DeleteRepositoryHookAsync(string token, GitHubRepository repository, long hookId, CancellationToken ct)
        {
            Hooks.TryRemove(hookId, out _);
            return Task.CompletedTask;
        }

        public Task<int> RedeliverRepositoryHookAsync(string token, GitHubRepository repository, long hookId, DateTimeOffset since, CancellationToken ct) => Task.FromResult(0);

        public Task SetAppHookAsync(string appJwt, Uri url, CancellationToken ct) => Task.CompletedTask;

        public Task<int> RedeliverAppHookAsync(string appJwt, DateTimeOffset since, CancellationToken ct) => Task.FromResult(0);
    }

    // This install's trust in IntoChat Cloud's key for forwarded webhooks: the framework gate, and each assertion spent once.
    private sealed class JourneyCloudAssertions(ECDsa cloudKey) : IServiceAssertions
    {
        private readonly ConcurrentDictionary<string, byte> _spent = new(StringComparer.Ordinal);

        public Task<string?> Verify(string? authorization, string operation, string method, string pathAndQuery, ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
            => Task.FromResult<string?>(null);

        public Task<string?> VerifyForwardedWebhook(string? authorization, string audience, string brain, string pathAndQuery, ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
        {
            var decision = WebhookGate.Admit(WebhookScheme.GitHub, name => string.Equals(name, "Authorization", StringComparison.OrdinalIgnoreCase) ? authorization : null,
                body.Span, pathAndQuery, [], brain, issuer => issuer == "intochat-cloud" ? (cloudKey, audience) : null, TimeProvider.System);
            return Task.FromResult(decision is { Admission: WebhookAdmission.Forwarded, AssertionId: { } jti } && _spent.TryAdd(jti, 0) ? decision.Issuer : null);
        }
    }

    private sealed class StubLinearIntegrations : IModuleIntegrations<LinearModule>, IIntegrationHandle
    {
        public string IntegrationId => LinearModule.ManifestName;
        public IIntegrationHandle Get(string integrationId) => this;
        public Task<IntegrationSnapshot> ReadAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new IntegrationSnapshot { IntegrationId = LinearModule.ManifestName, Status = IntegrationStatus.Unconfigured, Revision = 1 });
        public Task<string> ReadSecretAsync(string field, CancellationToken cancellationToken = default) => throw new KeyNotFoundException(field);
        public Task<ReleasedIntegration> ReleaseAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new ReleasedIntegration { Values = new(StringComparer.Ordinal) });
    }
}
