using IntoChat.OS.Tests.Fakes.Integrations;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Webhooks;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Integrations;
using IntoChat.OS.Modules.Linear.Signals;
using IntoChat.OS.Modules.Linear.Webhook;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.OS.Modules.Linear.Tests.Unit;

public sealed class LinearWorkspaceFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Org = "org-1";
    // An obviously fake key: the prefix Linear uses, then filler.
    private static readonly string ApiKey = "lin_api_" + new string('x', 24);
    private static readonly Uri PublicUrl = new("https://hooks.example.test");
    // A second workspace's obviously fake token (another organization).
    private static readonly string OtherKey = "lin_oauth_" + new string('z', 24);
    private const string OtherOrg = "org-2";

    [Fact]
    public void ConnectorOffersOAuthAsTheAppWithPkceAndApiKeys()
    {
        var connector = LinearModule.Connector;
        Assert.Equal(["oauth", "api-key"], connector.AuthMethods);
        var oauth = Assert.Single(connector.OAuthMethods);
        Assert.True(oauth.Pkce);
        Assert.True(oauth.PublicClient);
        Assert.Equal("app", oauth.AuthorizationParameters["actor"]);
        // Admin, so the workspace can create its live-events webhook; the same scopes go to the cloud broker's sign-in.
        Assert.Equal(["read", "write", "issues:create", "comments:create", "admin"], oauth.Scopes);
        Assert.Contains(typeof(LinearIssueChanged), connector.Signals);
        Assert.Contains(typeof(LinearCommentAdded), connector.Signals);
        Assert.Contains(LinearModule.Manifest.Needs, static n => n.Name == "/hooks/linear/{hook}");
        connector.Validate();
    }

    // A workspace makes its own organization webhook (opaque hook, fresh secret sealed in the connection). The hooks route lets in
    // only fresh deliveries signed with that secret for this organization, each once; disconnecting deletes the webhook.
    [Fact]
    public async Task ApiKeyConnectCreatesItsWebhookAndAppliesOnlyItsOwnSignedDeliveriesOnce()
    {
        var brain = new BrainId("linear-one");
        var api = new FakeLinearApi();
        await using var os = CreateOs(api, new FakeIntegrationCloudBroker());
        var connId = new NeuronId(brain, "linear", "connection/linear/main");

        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            var view = await os.Get<IConnection>(connId).Connect("api-key", ApiKey);
            Assert.Equal(ConnectionStatus.Connected, view.Status);
            Assert.Equal("Acme", view.Account);
            Assert.DoesNotContain(ApiKey, JsonSerializer.Serialize(view), StringComparison.Ordinal);
        }

        await os.Idle();
        var (method, payload) = Assert.Single(RecordingMcp.ConnectCalls);
        Assert.Equal("bearer-token", method);
        using (var doc = JsonDocument.Parse(payload))
        {
            Assert.Equal("https://mcp.linear.app/mcp", doc.RootElement.GetProperty("url").GetString());
            Assert.Equal(ApiKey, doc.RootElement.GetProperty("token").GetString());
        }

        var (url, secret) = Assert.Single(api.Webhooks.Values);
        Assert.Matches("^https://hooks\\.example\\.test/hooks/linear/[0-9a-f]{32}$", url.AbsoluteUri);
        Assert.Matches("^[0-9a-f]{64}$", secret);
        var hook = url.AbsolutePath.Split('/')[^1];
        var receiver = new LinearHookReceiver(os.Services);
        var now = os.Clock.GetUtcNow().ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        var issue = Encoding.UTF8.GetBytes($$$$"""{"action":"create","type":"Issue","organizationId":"{{{{Org}}}}","webhookTimestamp":{{{{now}}}},"url":"https://linear.app/acme/issue/ENG-1","data":{"id":"issue-1","identifier":"ENG-1","title":"Login fails","state":{"name":"Todo"},"assignee":{"name":"Ada"},"team":{"key":"ENG"},"updatedAt":"2026-11-30T12:00:00Z"}}""");
        var comment = Encoding.UTF8.GetBytes($$$$"""{"action":"create","type":"Comment","organizationId":"{{{{Org}}}}","webhookTimestamp":{{{{now}}}},"data":{"id":"c-1","issueId":"issue-1","user":{"name":"Bob"}}}""");
        var otherOrg = Encoding.UTF8.GetBytes($$$$"""{"action":"create","type":"Issue","organizationId":"other","webhookTimestamp":{{{{now}}}},"data":{"id":"issue-2"}}""");
        var stale = Encoding.UTF8.GetBytes($$$$"""{"action":"create","type":"Issue","organizationId":"{{{{Org}}}}","webhookTimestamp":1000,"data":{"id":"issue-3"}}""");
        WebhookDelivery Delivery(string toHook, byte[] body, string delivery, string? signature)
        {
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Linear-Delivery"] = delivery, ["Linear-Event"] = "Issue" };
            if (signature is not null) { headers["Linear-Signature"] = signature; }
            return new WebhookDelivery("linear", toHook, $"/hooks/linear/{toHook}", body, headers);
        }

        string Sign(byte[] body, string key) => WebhookSignature.Sign(WebhookScheme.Linear, body, WebhookSignature.SecretBytes(key));

        Assert.Equal(WebhookOutcome.Refused, await receiver.ReceiveAsync(Delivery(hook, issue, "del-1", Sign(issue, "another-secret-value")), Ct));
        Assert.Equal(WebhookOutcome.Refused, await receiver.ReceiveAsync(Delivery(hook, issue, "del-1", null), Ct));
        Assert.Equal(WebhookOutcome.Unknown, await receiver.ReceiveAsync(Delivery(WebhookRoutes.NewHook(), issue, "del-1", Sign(issue, secret)), Ct));
        Assert.Equal(WebhookOutcome.Refused, await receiver.ReceiveAsync(Delivery(hook, stale, "del-0", Sign(stale, secret)), Ct));
        Assert.Equal(WebhookOutcome.Accepted, await receiver.ReceiveAsync(Delivery(hook, issue, "del-1", Sign(issue, secret)), Ct));
        Assert.Equal(WebhookOutcome.Duplicate, await receiver.ReceiveAsync(Delivery(hook, issue, "del-1", Sign(issue, secret)), Ct));
        Assert.Equal(WebhookOutcome.Accepted, await receiver.ReceiveAsync(Delivery(hook, comment, "del-2", Sign(comment, secret)), Ct));
        Assert.Equal(WebhookOutcome.Refused, await receiver.ReceiveAsync(Delivery(hook, otherOrg, "del-3", Sign(otherOrg, secret)), Ct));

        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            var issues = await os.Get<ILinearWorkspace>(connId).ReadIssues();
            Assert.Equal("ENG-1", Assert.Single(issues).Identifier);
        }

        var changed = os.Journal(brain).Signals(connId).Select(e => e.Signal).OfType<LinearIssueChanged>().ToArray();
        var created = Assert.Single(changed);
        Assert.Equal("create", created.Action);
        Assert.Equal($"linear:{Org}:issue:issue-1", created.SubjectKey);
        var added = Assert.Single(os.Journal(brain).Signals(connId).Select(e => e.Signal).OfType<LinearCommentAdded>());
        Assert.Equal("ENG-1", added.Identifier);
        Assert.Equal("Bob", added.Author);

        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            await os.Get<IConnection>(connId).Disconnect();
        }

        Assert.Empty(api.Webhooks);
        Assert.Equal(WebhookOutcome.Unknown, await receiver.ReceiveAsync(Delivery(hook, issue, "del-4", Sign(issue, secret)), Ct));
    }

    [Fact]
    public void LinearApiParsesBlocksAndBlockedByRelationsAndWebhookPayload()
    {
        using var doc = JsonDocument.Parse("""
            {
              "id": "issue-10",
              "identifier": "ENG-10",
              "title": "Fix auth race",
              "url": "https://linear.app/acme/issue/ENG-10",
              "priority": 1,
              "createdAt": "2026-11-29T10:00:00Z",
              "updatedAt": "2026-11-30T12:00:00Z",
              "state": { "name": "In Progress" },
              "assignee": { "name": "Ada" },
              "team": { "key": "ENG" },
              "relations": {
                "nodes": [
                  { "type": "blocks", "relatedIssue": { "identifier": "ENG-11" } },
                  { "type": "blocks", "relatedIssue": { "identifier": "ENG-12" } },
                  { "type": "related", "relatedIssue": { "identifier": "ENG-99" } }
                ]
              },
              "inverseRelations": {
                "nodes": [
                  { "type": "blocks", "issue": { "identifier": "ENG-09" } },
                  { "type": "duplicate", "issue": { "identifier": "ENG-08" } }
                ]
              }
            }
            """);

        var snapshot = LinearApi.Issue(doc.RootElement);
        Assert.Equal("ENG-10", snapshot.Identifier);
        Assert.Equal(["ENG-11", "ENG-12"], snapshot.Blocks!);
        Assert.Equal(["ENG-09"], snapshot.BlockedBy!);

        using var webhookDoc = JsonDocument.Parse("""
            {
              "action": "update",
              "type": "Issue",
              "organizationId": "org-1",
              "webhookTimestamp": 1764504000000,
              "url": "https://linear.app/acme/issue/ENG-10",
              "data": {
                "id": "issue-10",
                "identifier": "ENG-10",
                "title": "Fix auth race",
                "state": { "name": "In Progress" },
                "assignee": { "name": "Ada" },
                "team": { "key": "ENG" },
                "updatedAt": "2026-11-30T12:05:00Z",
                "relations": {
                  "nodes": [
                    { "type": "blocks", "relatedIssue": { "identifier": "ENG-11" } }
                  ]
                },
                "inverseRelations": {
                  "nodes": [
                    { "type": "blocks", "issue": { "identifier": "ENG-09" } }
                  ]
                }
              }
            }
            """);

        var evt = LinearWebhookPayload.Parse("del-rel-1", webhookDoc.RootElement);
        Assert.NotNull(evt);
        Assert.Equal(["ENG-11"], evt!.Blocks!);
        Assert.Equal(["ENG-09"], evt.BlockedBy!);
    }

    [Fact]
    public async Task LinearWorkspaceSyncPropagatesBlocksAndBlockedByOnLinearIssueChanged()
    {
        var brain = new BrainId("linear-blockers");
        var api = new FakeLinearApi();
        await using var os = CreateOs(api, new FakeIntegrationCloudBroker());
        var connId = new NeuronId(brain, "linear", "connection/linear/main");

        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            await os.Get<IConnection>(connId).Connect("api-key", ApiKey);
        }

        await os.Idle();

        var updatedAt = os.Clock.GetUtcNow().AddMinutes(2);
        api.Issues =
        [
            .. api.Issues,
            new LinearIssueSnapshot(
                "issue-20",
                "ENG-20",
                "Database migration",
                "https://linear.app/acme/issue/ENG-20",
                "In Progress",
                "Ada",
                "ENG",
                updatedAt,
                Priority: 1,
                CreatedAt: updatedAt,
                Blocks: ["ENG-21"],
                BlockedBy: ["ENG-19"]),
        ];

        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            await os.Get<ILinearWorkspace>(connId).Sync(Ct);
            var issues = await os.Get<ILinearWorkspace>(connId).ReadIssues();
            var stored = Assert.Single(issues);
            Assert.Equal(["ENG-21"], stored.Blocks!);
            Assert.Equal(["ENG-19"], stored.BlockedBy!);
        }

        var signal = Assert.Single(os.Journal(brain).Signals(connId).Select(e => e.Signal).OfType<LinearIssueChanged>());
        Assert.Equal("ENG-20", signal.Identifier);
        Assert.Equal(["ENG-21"], signal.Blocks!);
        Assert.Equal(["ENG-19"], signal.BlockedBy!);
    }

    // Catch-up is a one-shot since-query: the connect seeds quietly, a Sync (or a hook refresh) announces what changed since the
    // cursor, and time passing alone asks Linear nothing.
    [Fact]
    public async Task CatchUpSeedsQuietlyThenAnnouncesWhatChangedSinceItsCursorAndNeverPolls()
    {
        var brain = new BrainId("linear-catch-up");
        var api = new FakeLinearApi();
        await using var os = CreateOs(api, broker: null);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        var t0 = os.Clock.GetUtcNow();
        api.Issues = [Issue("i-1", "ENG-1", t0.AddMinutes(-5), created: t0.AddDays(-3))];

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        await os.Get<IConnection>(connId).Connect("api-key", ApiKey);
        var workspace = os.Get<ILinearWorkspace>(connId);
        Assert.Empty(os.Journal(brain).Signals(connId).Select(e => e.Signal).OfType<LinearIssueChanged>());
        Assert.Single(await workspace.ReadIssues());
        var calls = api.IssueQueries;

        os.Clock.Advance(TimeSpan.FromMinutes(10));
        await os.Idle();
        Assert.Equal(calls, api.IssueQueries);

        api.Issues = [Issue("i-1", "ENG-1", t0.AddMinutes(1)), Issue("i-2", "ENG-2", t0.AddMinutes(2), created: t0.AddMinutes(2))];
        api.Comments = [new LinearComment("c-1", "i-1", "ENG-1", "Bob", "https://linear.app/c/1", t0.AddMinutes(3))];
        await workspace.Sync(Ct);

        var changed = os.Journal(brain).Signals(connId).Select(e => e.Signal).OfType<LinearIssueChanged>().ToArray();
        Assert.Equal([("ENG-1", "update"), ("ENG-2", "create")], changed.Select(c => (c.Identifier, c.Action)).ToArray());
        Assert.Single(os.Journal(brain).Signals(connId).Select(e => e.Signal).OfType<LinearCommentAdded>());
        // The cursor follows what Linear reported (the seed's newest update, then this sync's), not the kernel clock.
        Assert.Equal(t0.AddMinutes(-5), api.LastIssuesSince);
        await workspace.Sync(Ct);
        Assert.Equal(t0.AddMinutes(2), api.LastIssuesSince);
        Assert.Equal(2, os.Journal(brain).Signals(connId).Select(e => e.Signal).OfType<LinearIssueChanged>().Count());
    }

    // A workspace whose credential may not manage webhooks still connects; it catches up once and makes no webhook.
    [Fact]
    public async Task WithoutWebhookPermissionTheWorkspaceConnectsWithoutAWebhook()
    {
        var brain = new BrainId("linear-no-admin");
        var api = new FakeLinearApi { AllowWebhooks = false };
        await using var os = CreateOs(api, broker: null);
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        var view = await os.Get<IConnection>(new NeuronId(brain, "linear", "connection/linear/main")).Connect("api-key", ApiKey);
        Assert.Equal(ConnectionStatus.Connected, view.Status);
        Assert.Empty(api.Webhooks);
        Assert.Equal(1, api.IssueQueries);
    }

    // The admin scope is asked for, but a person may decline it or not be a workspace admin. Linear then refuses webhookCreate
    // with FORBIDDEN; the real client reads that as "no webhook" (not a bad credential), and an OAuth workspace without admin still
    // connects, catches up once and keeps working, only without live events.
    [Fact]
    public async Task ANonAdminOAuthWorkspaceConnectsAndCatchesUpWithoutAWebhook()
    {
        using var handler = new GraphQlHandler();
        var real = new LinearApi(new SingleClientEgress(handler), Options.Create(new LinearOptions()));
        Assert.Null(await real.CreateWebhookAsync("oauth-token-without-admin", new Uri("https://hooks.example.test/hooks/linear/abc"), "secret", Ct));
        Assert.Contains("webhookCreate", handler.LastQuery, StringComparison.Ordinal);
        Assert.Equal("Acme", (await real.ReadIdentityAsync("oauth-token-without-admin", Ct)).OrganizationName);

        var brain = new BrainId("linear-non-admin");
        var api = new FakeLinearApi { AllowWebhooks = false };
        await using var os = CreateOs(api, broker: null);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        var view = await os.Get<IConnectionInbound>(connId).AcceptGrant(new OAuthGrant("oauth", ApiKey, "refresh-1", null, "read write issues:create comments:create", null, "{}"));

        Assert.Equal(ConnectionStatus.Connected, view.Status);
        Assert.Empty(api.Webhooks);
        Assert.Equal(1, api.IssueQueries);
        Assert.Equal(ConnectionStatus.Connected, (await os.Get<IConnection>(connId).Read()).Status);
    }

    // Disconnecting an OAuth workspace revokes its admin-scoped grant at Linear (access and refresh token), unbinds the brain's Linear
    // MCP tools and forgets the token: nothing of the removed workspace stays usable.
    [Fact]
    public async Task DisconnectingAnOAuthWorkspaceRevokesItsGrantAtLinearAndUnbindsTheMcpTools()
    {
        var brain = new BrainId("linear-revoke");
        var api = new FakeLinearApi();
        await using var os = CreateOs(api, broker: null);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        await os.Get<IConnectionInbound>(connId).AcceptGrant(new OAuthGrant("oauth", ApiKey, "refresh-main", null, "read write admin", null, "{}"));
        RecordingMcp.Reset();

        await os.Get<IConnection>(connId).Disconnect();

        Assert.Equal([(ApiKey, (string?)"refresh-main")], api.Revocations);
        Assert.Equal(1, RecordingMcp.Disconnects);
        Assert.Empty(RecordingMcp.ConnectCalls);
        Assert.False((await os.Get<ILinearWorkspace>(connId).ReadWorkspace()).RevokePending);
        Assert.Equal(ConnectionStatus.Disconnected, (await os.Get<IConnection>(connId).Read()).Status);
    }

    // When Linear cannot be reached, the grant stays sealed (apart from the cleared secrets), the workspace says the revocation is
    // pending, and a timer tries again until Linear takes it.
    [Fact]
    public async Task ARevocationLinearDidNotTakeIsRetriedUntilItIsAndShownMeanwhile()
    {
        var brain = new BrainId("linear-revoke-retry");
        var api = new FakeLinearApi { RevokeFails = true };
        await using var os = CreateOs(api, broker: null);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        await os.Get<IConnectionInbound>(connId).AcceptGrant(new OAuthGrant("oauth", ApiKey, "refresh-main", null, "read write admin", null, "{}"));

        await os.Get<IConnection>(connId).Disconnect();
        Assert.True((await os.Get<ILinearWorkspace>(connId).ReadWorkspace()).RevokePending);
        Assert.Single(api.Revocations);

        os.Clock.Advance(LinearWorkspaceNeuron.RevokeRetryAfter(1));
        await os.Idle();
        Assert.Equal(2, api.Revocations.Count);
        Assert.True((await os.Get<ILinearWorkspace>(connId).ReadWorkspace()).RevokePending);

        api.RevokeFails = false;
        os.Clock.Advance(LinearWorkspaceNeuron.RevokeRetryAfter(2));
        await os.Idle();
        Assert.Equal(3, api.Revocations.Count);
        Assert.All(api.Revocations, r => Assert.Equal((ApiKey, (string?)"refresh-main"), r));
        Assert.False((await os.Get<ILinearWorkspace>(connId).ReadWorkspace()).RevokePending);

        os.Clock.Advance(TimeSpan.FromHours(7));
        await os.Idle();
        Assert.Equal(3, api.Revocations.Count);
    }

    // With two workspaces, disconnecting one leaves the brain's Linear MCP tools bound to the other's token, never the removed one's.
    [Fact]
    public async Task DisconnectingOneOfTwoWorkspacesRebindsTheMcpToolsToTheOther()
    {
        var brain = new BrainId("linear-two");
        var api = new FakeLinearApi();
        await using var os = CreateOs(api, broker: null);
        var first = new NeuronId(brain, "linear", "connection/linear/first");
        var second = new NeuronId(brain, "linear", "connection/linear/second");
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        await os.Get<IConnectionInbound>(second).AcceptGrant(new OAuthGrant("oauth", OtherKey, "refresh-second", null, "read write admin", null, "{}"));
        await os.Get<IConnectionInbound>(first).AcceptGrant(new OAuthGrant("oauth", ApiKey, "refresh-first", null, "read write admin", null, "{}"));
        await os.Idle();
        Assert.Contains(ApiKey, RecordingMcp.ConnectCalls[^1].Payload, StringComparison.Ordinal);
        RecordingMcp.Reset();

        await os.Get<IConnection>(first).Disconnect();
        await os.Idle();

        Assert.Equal(1, RecordingMcp.Disconnects);
        var (_, payload) = Assert.Single(RecordingMcp.ConnectCalls);
        Assert.Contains(OtherKey, payload, StringComparison.Ordinal);
        Assert.DoesNotContain(ApiKey, payload, StringComparison.Ordinal);
        Assert.Equal([(ApiKey, (string?)"refresh-first")], api.Revocations);
    }

    // A personal API key has no revocation API at Linear: the person revokes it there; nothing is attempted here.
    [Fact]
    public async Task DisconnectingAnApiKeyWorkspaceAttemptsNoRevocation()
    {
        var brain = new BrainId("linear-api-key-off");
        var api = new FakeLinearApi();
        await using var os = CreateOs(api, broker: null);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        await os.Get<IConnection>(connId).Connect("api-key", ApiKey);

        await os.Get<IConnection>(connId).Disconnect();

        Assert.Empty(api.Revocations);
        Assert.False((await os.Get<ILinearWorkspace>(connId).ReadWorkspace()).RevokePending);
    }

    // The real client against /oauth/revoke: with an access token Linear no longer holds and a live refresh token, the refresh token
    // goes first, as the OAuth client (client_id, never a token as bearer); Linear's "Token not found" for the access token counts as
    // nothing left to cut, so the grant is revoked.
    [Fact]
    public async Task TheRealClientRevokesTheRefreshTokenFirstAsTheOAuthClient()
    {
        using var linear = new RevokeEndpoint();
        var real = new LinearApi(new SingleClientEgress(linear), Options.Create(new LinearOptions()));

        var outcome = await real.RevokeAsync(PublicClient.ClientId, null, "expired-access", "live-refresh", NoOp, Ct);

        Assert.Equal(new LinearRevokeResult(LinearRevocation.Revoked, RefreshRevoked: true), outcome);
        Assert.Equal(2, linear.Requests.Count);
        Assert.Equal(("live-refresh", "refresh_token"), (linear.Requests[0].Form["token"], linear.Requests[0].Form["token_type_hint"]));
        Assert.Equal(("expired-access", "access_token"), (linear.Requests[1].Form["token"], linear.Requests[1].Form["token_type_hint"]));
        Assert.All(linear.Requests, r => Assert.Equal(PublicClient.ClientId, r.Form["client_id"]));
        Assert.All(linear.Requests, r => Assert.False(r.Bearer));
        Assert.All(linear.Requests, r => Assert.False(r.Form.ContainsKey("client_secret")));
    }

    // Only "Token not found" says Linear holds nothing; every other refusal (a client Linear did not accept, a malformed request, an
    // unsupported token type, a body that is not that JSON) leaves the token live.
    [Theory]
    [InlineData(400, """{"error":"invalid_client"}""")]
    [InlineData(400, """{"error":"invalid_request"}""")]
    [InlineData(400, """{"error":"unsupported_token_type"}""")]
    [InlineData(401, """{"error":"invalid_grant"}""")]
    [InlineData(401, """{"error":"invalid_token"}""")]
    [InlineData(400, "not json")]
    [InlineData(400, "")]
    [InlineData(401, """{"error":"invalid_client"}""")]
    [InlineData(401, """{"error":{"message":"Token not found"}}""")]
    [InlineData(500, """{"error":"Token not found"}""")]
    [InlineData(401, """{"error":"Token not found","error_description":"x"}""")]
    [InlineData(401, """{"error":"Token not found","error":"Token not found"}""")]
    [InlineData(401, """{"error":"token not found"}""")]
    [InlineData(401, """{"error":"Token Not Found"}""")]
    [InlineData(401, """{"error":"Token not found "}""")]
    [InlineData(401, "Token not found")]
    [InlineData(401, """["Token not found"]""")]
    public async Task ARefusalOtherThanTokenNotFoundIsNotARevocation(int status, string body)
    {
        using var linear = new RevokeEndpoint { Refusal = ((System.Net.HttpStatusCode)status, body) };
        var real = new LinearApi(new SingleClientEgress(linear), Options.Create(new LinearOptions()));

        Assert.Equal(LinearRevocation.Failed, (await real.RevokeAsync(PublicClient.ClientId, null, "access", "refresh", NoOp, Ct)).Outcome);
        Assert.Single(linear.Requests);
    }

    [Theory]
    [InlineData(400, """{"error":"Token not found"}""")]
    [InlineData(401, """{"error":"Token not found"}""")]
    [InlineData(401, " { \"error\" :\n \"Token not found\" } ")]
    [InlineData(400, """{"error":"invalid_grant"}""")]
    [InlineData(400, """{"error":"invalid_token"}""")]
    public async Task ATokenLinearNoLongerHoldsIsARevocation(int status, string body)
    {
        using var linear = new RevokeEndpoint { Refusal = ((System.Net.HttpStatusCode)status, body) };
        var real = new LinearApi(new SingleClientEgress(linear), Options.Create(new LinearOptions()));

        Assert.Equal(LinearRevocation.Revoked, (await real.RevokeAsync(PublicClient.ClientId, null, "access", "refresh", NoOp, Ct)).Outcome);
        Assert.Equal(2, linear.Requests.Count);
    }

    // Through the workspace: a 400 invalid_client keeps the grant pending (and the notice up); the grant clears only once Linear
    // answers 200 or "Token not found".
    [Fact]
    public async Task AnInvalidClientRefusalKeepsTheGrantPendingUntilLinearRevokesIt()
    {
        var brain = new BrainId("linear-revoke-strict");
        using var linear = new RevokeEndpoint { Refusal = (System.Net.HttpStatusCode.BadRequest, """{"error":"invalid_client"}""") };
        var api = new FakeLinearApi { RealRevoke = new LinearApi(new SingleClientEgress(linear), Options.Create(new LinearOptions())) };
        await using var os = CreateOs(api, broker: null);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        await os.Get<IConnectionInbound>(connId).AcceptGrant(new OAuthGrant("oauth", ApiKey, "refresh-live", null, "read write admin", null, "{}"));
        await os.Get<IConnection>(connId).Disconnect();

        Assert.True((await os.Get<ILinearWorkspace>(connId).ReadWorkspace()).RevokePending);

        os.Clock.Advance(LinearWorkspaceNeuron.RevokeRetryAfter(1));
        await os.Idle();
        Assert.True((await os.Get<ILinearWorkspace>(connId).ReadWorkspace()).RevokePending);

        linear.Refusal = null;
        os.Clock.Advance(LinearWorkspaceNeuron.RevokeRetryAfter(2));
        await os.Idle();
        Assert.False((await os.Get<ILinearWorkspace>(connId).ReadWorkspace()).RevokePending);
        Assert.Equal(("refresh-live", "refresh_token"), (linear.Requests[^2].Form["token"], linear.Requests[^2].Form["token_type_hint"]));
    }

    // With no client id configured the kernel cannot authenticate a revocation: nothing is sent, and the grant stays pending.
    [Fact]
    public async Task WithoutAClientIdTheGrantStaysPending()
    {
        var brain = new BrainId("linear-revoke-no-client");
        var api = new FakeLinearApi();
        await using var os = CreateOs(api, broker: null, clientId: null);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        await os.Get<IConnectionInbound>(connId).AcceptGrant(new OAuthGrant("oauth", ApiKey, "refresh-live", null, "read write admin", null, "{}"));
        await os.Get<IConnection>(connId).Disconnect();
        os.Clock.Advance(LinearWorkspaceNeuron.RevokeRetryAfter(1));
        await os.Idle();

        Assert.Empty(api.Revocations);
        var view = await os.Get<ILinearWorkspace>(connId).ReadWorkspace();
        Assert.Equal(["Acme"], view.RevokeByHand ?? []);
        Assert.False(view.RevokePending);
        Assert.Contains(IntoChat.OS.Modules.Linear.Screens.LinearApp.RevokePath, IntoChat.OS.Modules.Linear.Screens.LinearApp.RevokeByHandNotice(view.RevokeByHand!));
    }

    // The cloud answers 403 not_grant_owner for a grant it holds no binding of to this brain: that grant is never tried again and
    // never silently dropped; the person is told to revoke it in Linear, naming the workspace.
    [Fact]
    public async Task AGrantTheCloudDoesNotOwnIsLeftForThePersonToRevoke()
    {
        var brain = new BrainId("linear-not-grant-owner");
        var broker = new FakeIntegrationCloudBroker { RevokeAnswer = BrokerRevocation.NotGrantOwner };
        var api = new FakeLinearApi();
        await using var os = CreateOs(api, broker);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            await os.Get<ILinearWorkspace>(connId).BeginSignIn(Ct);
        }

        broker.CompleteSignIn(Assert.Single(broker.PendingSignIns), new BrokerTokens(ApiKey, "Bearer", 86400, "refresh-old", null, "read write admin"));
        os.Clock.Advance(LinearWorkspaceNeuron.SignInCheck);
        await os.Idle();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        await os.Get<IConnection>(connId).Disconnect();

        Assert.Equal([("linear", "refresh-old", "refresh_token")], broker.RevokedTokens);
        var view = await os.Get<ILinearWorkspace>(connId).ReadWorkspace();
        Assert.False(view.RevokePending);
        Assert.Equal(["Acme"], view.RevokeByHand ?? []);

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            os.Clock.Advance(LinearWorkspaceNeuron.RevokeRetryAfter(attempt));
            await os.Idle();
        }

        Assert.Single(broker.RevokedTokens);
        Assert.Equal(["Acme"], (await os.Get<ILinearWorkspace>(connId).ReadWorkspace()).RevokeByHand ?? []);
        var notice = IntoChat.OS.Modules.Linear.Screens.LinearApp.RevokeByHandNotice(["Acme"]);
        Assert.Contains("Acme", notice);
        Assert.Contains("Settings > Account > Security & Access > Authorized applications", notice);
    }

    // A brokered grant the cloud has not revoked ({"revoked":false}, a refusal) stays pending until the cloud revokes it.
    [Fact]
    public async Task ABrokeredGrantTheCloudRefusesStaysPending()
    {
        var brain = new BrainId("linear-brokered-refused");
        var broker = new FakeIntegrationCloudBroker { RevokeAnswer = BrokerRevocation.NotRevoked };
        var api = new FakeLinearApi();
        await using var os = CreateOs(api, broker);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            await os.Get<ILinearWorkspace>(connId).BeginSignIn(Ct);
        }

        broker.CompleteSignIn(Assert.Single(broker.PendingSignIns), new BrokerTokens(ApiKey, "Bearer", 86400, "refresh-brokered", null, "read write admin"));
        os.Clock.Advance(LinearWorkspaceNeuron.SignInCheck);
        await os.Idle();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        await os.Get<IConnection>(connId).Disconnect();

        Assert.True((await os.Get<ILinearWorkspace>(connId).ReadWorkspace()).RevokePending);
        Assert.Empty(api.Revocations);

        broker.RevokeAnswer = BrokerRevocation.Revoked;
        os.Clock.Advance(LinearWorkspaceNeuron.RevokeRetryAfter(2));
        await os.Idle();
        Assert.False((await os.Get<ILinearWorkspace>(connId).ReadWorkspace()).RevokePending);
        Assert.Empty(api.Revocations);
    }

    // A brokered sign-in whose identity read fails leaves no brokered mark behind: the next grant, signed in here, is revoked here.
    [Fact]
    public async Task AFailedBrokeredSignInDoesNotMarkTheNextGrantBrokered()
    {
        var brain = new BrainId("linear-brokered-reset");
        var broker = new FakeIntegrationCloudBroker();
        var api = new FakeLinearApi { IdentityFails = true };
        await using var os = CreateOs(api, broker);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            await os.Get<ILinearWorkspace>(connId).BeginSignIn(Ct);
        }

        broker.CompleteSignIn(Assert.Single(broker.PendingSignIns), new BrokerTokens(ApiKey, "Bearer", 86400, "refresh-brokered", null, "read write admin"));
        os.Clock.Advance(LinearWorkspaceNeuron.SignInCheck);
        await os.Idle();

        api.IdentityFails = false;
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        await os.Get<IConnectionInbound>(connId).AcceptGrant(new OAuthGrant("oauth", ApiKey, "refresh-local", null, "read write admin", null, "{}"));
        await os.Get<IConnection>(connId).Disconnect();

        Assert.Equal([(ApiKey, (string?)"refresh-local")], api.Revocations);
        Assert.Empty(broker.RevokedTokens);
    }

    // The cloud revokes the refresh token (and forgets its binding), then the access token fails for now. The retry sends the access
    // token only: sending the revoked refresh token again would answer not_grant_owner and stop a grant that is not done yet.
    [Fact]
    public async Task ARetryAfterTheRefreshTokenWasRevokedSendsOnlyTheAccessToken()
    {
        var brain = new BrainId("linear-refresh-then-access");
        var refreshRevoked = false;
        var accessTries = 0;
        var broker = new FakeIntegrationCloudBroker
        {
            // A cloud that forgets the binding of a token it revoked, and fails the first access-token revocation.
            RevokeAnswerFor = request =>
            {
                if (request.TokenTypeHint != "refresh_token") { return ++accessTries == 1 ? BrokerRevocation.NotRevoked : BrokerRevocation.Revoked; }
                if (refreshRevoked) { return BrokerRevocation.NotGrantOwner; }
                refreshRevoked = true;
                return BrokerRevocation.Revoked;
            },
        };
        var api = new FakeLinearApi();
        await using var os = CreateOs(api, broker);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            await os.Get<ILinearWorkspace>(connId).BeginSignIn(Ct);
        }

        broker.CompleteSignIn(Assert.Single(broker.PendingSignIns), new BrokerTokens(ApiKey, "Bearer", 86400, "refresh-brokered", null, "read write admin"));
        os.Clock.Advance(LinearWorkspaceNeuron.SignInCheck);
        await os.Idle();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        await os.Get<IConnection>(connId).Disconnect();

        Assert.True((await os.Get<ILinearWorkspace>(connId).ReadWorkspace()).RevokePending);

        os.Clock.Advance(LinearWorkspaceNeuron.RevokeRetryAfter(1));
        await os.Idle();

        Assert.Equal(
            [("linear", "refresh-brokered", "refresh_token"), ("linear", ApiKey, "access_token"), ("linear", ApiKey, "access_token")],
            broker.RevokedTokens);
        var view = await os.Get<ILinearWorkspace>(connId).ReadWorkspace();
        Assert.False(view.RevokePending);
        Assert.Empty(view.RevokeByHand ?? []);
    }

    // The same on the local path: once Linear took the refresh token, a retry revokes the access token alone.
    [Fact]
    public async Task ALocalRetryAfterTheRefreshTokenWasRevokedSendsOnlyTheAccessToken()
    {
        var brain = new BrainId("linear-local-refresh-then-access");
        var api = new FakeLinearApi
        {
            RevokeAnswerFor = static (_, refresh) => refresh is not null
                ? new LinearRevokeResult(LinearRevocation.Failed, RefreshRevoked: true)
                : new LinearRevokeResult(LinearRevocation.Revoked, RefreshRevoked: false),
        };
        await using var os = CreateOs(api, broker: null);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        await os.Get<IConnectionInbound>(connId).AcceptGrant(new OAuthGrant("oauth", ApiKey, "refresh-local", null, "read write admin", null, "{}"));
        await os.Get<IConnection>(connId).Disconnect();
        os.Clock.Advance(LinearWorkspaceNeuron.RevokeRetryAfter(1));
        await os.Idle();

        Assert.Equal([(ApiKey, "refresh-local"), (ApiKey, null)], api.Revocations);
        var view = await os.Get<ILinearWorkspace>(connId).ReadWorkspace();
        Assert.False(view.RevokePending);
        Assert.Empty(view.RevokeByHand ?? []);
    }

    // Through the real LinearApi: Linear takes the refresh token, the access token fails for now (503); the retry sends the access
    // token alone and the grant clears.
    [Fact]
    public async Task ARealClientRetryAfterTheRefreshTokenWasRevokedSendsOnlyTheAccessToken()
    {
        var brain = new BrainId("linear-real-refresh-then-access");
        var accessTries = 0;
        using var linear = new RevokeEndpoint
        {
            AnswerFor = form => form["token_type_hint"] == "access_token" && ++accessTries == 1
                ? (System.Net.HttpStatusCode.ServiceUnavailable, "{}")
                : (System.Net.HttpStatusCode.OK, "{}"),
        };
        var api = new FakeLinearApi { RealRevoke = new LinearApi(new SingleClientEgress(linear), Options.Create(new LinearOptions())) };
        await using var os = CreateOs(api, broker: null);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        await os.Get<IConnectionInbound>(connId).AcceptGrant(new OAuthGrant("oauth", ApiKey, "refresh-live", null, "read write admin", null, "{}"));
        await os.Get<IConnection>(connId).Disconnect();

        Assert.True((await os.Get<ILinearWorkspace>(connId).ReadWorkspace()).RevokePending);

        os.Clock.Advance(LinearWorkspaceNeuron.RevokeRetryAfter(1));
        await os.Idle();

        Assert.Equal(
            [("refresh-live", "refresh_token"), (ApiKey, "access_token"), (ApiKey, "access_token")],
            linear.Requests.Select(static r => (r.Form["token"], r.Form["token_type_hint"])).ToArray());
        var view = await os.Get<ILinearWorkspace>(connId).ReadWorkspace();
        Assert.False(view.RevokePending);
        Assert.Empty(view.RevokeByHand ?? []);
    }

    // The kernel stops between the two revocations (the access-token call never returns). The refresh token was persisted as
    // revoked first, so the next try sends the access token alone and the grant clears instead of stopping on not_grant_owner.
    [Fact]
    public async Task AStopBetweenTheTwoRevocationsNeverResendsTheRefreshToken()
    {
        var brain = new BrainId("linear-stop-between");
        var refreshRevoked = false;
        var stopOnAccess = false;
        var broker = new FakeIntegrationCloudBroker
        {
            // A cloud that forgets the binding of a token it revoked; the first try fails before anything is revoked.
            RevokeAnswerFor = request =>
            {
                if (request.TokenTypeHint == "refresh_token")
                {
                    if (refreshRevoked) { return BrokerRevocation.NotGrantOwner; }
                    if (!stopOnAccess) { return BrokerRevocation.NotRevoked; }
                    refreshRevoked = true;
                    return BrokerRevocation.Revoked;
                }

                if (stopOnAccess)
                {
                    stopOnAccess = false;
                    throw new OperationCanceledException("the kernel is stopping");
                }

                return BrokerRevocation.Revoked;
            },
        };
        var api = new FakeLinearApi();
        await using var os = CreateOs(api, broker);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            await os.Get<ILinearWorkspace>(connId).BeginSignIn(Ct);
        }

        broker.CompleteSignIn(Assert.Single(broker.PendingSignIns), new BrokerTokens(ApiKey, "Bearer", 86400, "refresh-brokered", null, "read write admin"));
        os.Clock.Advance(LinearWorkspaceNeuron.SignInCheck);
        await os.Idle();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        await os.Get<IConnection>(connId).Disconnect();

        stopOnAccess = true;
        os.Clock.Advance(LinearWorkspaceNeuron.RevokeRetryAfter(1));
        await os.Idle();
        os.Clock.Advance(LinearWorkspaceNeuron.RevokeRetryAfter(1));
        await os.Idle();

        Assert.Equal(
            [
                ("linear", "refresh-brokered", "refresh_token"),
                ("linear", "refresh-brokered", "refresh_token"),
                ("linear", ApiKey, "access_token"),
                ("linear", ApiKey, "access_token"),
            ],
            broker.RevokedTokens);
        var view = await os.Get<ILinearWorkspace>(connId).ReadWorkspace();
        Assert.False(view.RevokePending);
        Assert.Empty(view.RevokeByHand ?? []);
    }

    // A broker call that throws (the network, the device link) is not an answer: the grant stays pending, never stopped.
    [Fact]
    public async Task ABrokerThatThrowsLeavesTheGrantPending()
    {
        var brain = new BrainId("linear-broker-throws");
        var throws = true;
        var broker = new FakeIntegrationCloudBroker
        {
            RevokeAnswerFor = _ => throws ? throw new HttpRequestException("the cloud is unreachable") : BrokerRevocation.Revoked,
        };
        var api = new FakeLinearApi();
        await using var os = CreateOs(api, broker);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            await os.Get<ILinearWorkspace>(connId).BeginSignIn(Ct);
        }

        broker.CompleteSignIn(Assert.Single(broker.PendingSignIns), new BrokerTokens(ApiKey, "Bearer", 86400, "refresh-brokered", null, "read write admin"));
        os.Clock.Advance(LinearWorkspaceNeuron.SignInCheck);
        await os.Idle();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        await os.Get<IConnection>(connId).Disconnect();

        var pending = await os.Get<ILinearWorkspace>(connId).ReadWorkspace();
        Assert.True(pending.RevokePending);
        Assert.Empty(pending.RevokeByHand ?? []);

        throws = false;
        os.Clock.Advance(LinearWorkspaceNeuron.RevokeRetryAfter(1));
        await os.Idle();
        Assert.False((await os.Get<ILinearWorkspace>(connId).ReadWorkspace()).RevokePending);
        Assert.Empty(api.Revocations);
    }

    // A 401 (the client was not authenticated) leaves the refresh token live: the outcome is Failed, so the caller keeps the grant.
    [Fact]
    public async Task AnUnauthenticatedRevocationIsNotARevocation()
    {
        using var linear = new RevokeEndpoint(authenticates: false);
        var real = new LinearApi(new SingleClientEgress(linear), Options.Create(new LinearOptions()));

        Assert.Equal(LinearRevocation.Failed, (await real.RevokeAsync(PublicClient.ClientId, null, "access", "refresh", NoOp, Ct)).Outcome);
        Assert.Single(linear.Requests);
    }

    // A grant still waiting from an earlier disconnect stays queued when the workspace is reconnected and disconnected again; each
    // leaves the queue only when Linear took its revocation.
    [Fact]
    public async Task AReconnectAndASecondDisconnectKeepEveryUnrevokedGrant()
    {
        var brain = new BrainId("linear-revoke-queue");
        var api = new FakeLinearApi { RevokeFails = true };
        await using var os = CreateOs(api, broker: null);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        await os.Get<IConnectionInbound>(connId).AcceptGrant(new OAuthGrant("oauth", ApiKey, "refresh-one", null, "read write admin", null, "{}"));
        await os.Get<IConnection>(connId).Disconnect();
        await os.Get<IConnectionInbound>(connId).AcceptGrant(new OAuthGrant("oauth", ApiKey, "refresh-two", null, "read write admin", null, "{}"));
        await os.Get<IConnection>(connId).Disconnect();

        Assert.Contains((ApiKey, (string?)"refresh-one"), api.Revocations);
        Assert.Contains((ApiKey, (string?)"refresh-two"), api.Revocations);
        Assert.True((await os.Get<ILinearWorkspace>(connId).ReadWorkspace()).RevokePending);

        api.RevokeFails = false;
        api.Revocations.Clear();
        os.Clock.Advance(LinearWorkspaceNeuron.RevokeRetryAfter(2));
        await os.Idle();

        Assert.Equal([(ApiKey, (string?)"refresh-one"), (ApiKey, (string?)"refresh-two")], api.Revocations.Order().ToArray());
        Assert.Equal(PublicClient.ClientId, api.RevokedWithClient);
        Assert.False((await os.Get<ILinearWorkspace>(connId).ReadWorkspace()).RevokePending);
    }

    // A grant the cloud brokered is revoked by the cloud, which holds the client secret: refresh token first, then access token.
    [Fact]
    public async Task ABrokeredGrantIsRevokedThroughTheCloud()
    {
        var brain = new BrainId("linear-brokered-revoke");
        var broker = new FakeIntegrationCloudBroker();
        var api = new FakeLinearApi();
        await using var os = CreateOs(api, broker);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            await os.Get<ILinearWorkspace>(connId).BeginSignIn(Ct);
        }

        broker.CompleteSignIn(Assert.Single(broker.PendingSignIns), new BrokerTokens(ApiKey, "Bearer", 86400, "refresh-brokered", null, "read write admin"));
        os.Clock.Advance(LinearWorkspaceNeuron.SignInCheck);
        await os.Idle();

        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            await os.Get<IConnection>(connId).Disconnect();
            Assert.False((await os.Get<ILinearWorkspace>(connId).ReadWorkspace()).RevokePending);
        }

        Assert.Equal([("linear", "refresh-brokered", "refresh_token"), ("linear", ApiKey, "access_token")], broker.RevokedTokens);
        Assert.Empty(api.Revocations);
    }

    // The inbound face is the Linear module's: a person (or any app or agent) of the brain cannot hand a workspace a delivery,
    // rebind its MCP tools or flip its hook.
    [Fact]
    public async Task OnlyTheLinearModuleReachesAWorkspacesInboundFace()
    {
        var brain = new BrainId("linear-inbound-gate");
        await using var os = CreateOs(new FakeLinearApi(), broker: null);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        await os.Get<IConnection>(connId).Connect("api-key", ApiKey);

        foreach (var caller in new[]
        {
            os.Edge.Person("owner", "owner", brain),
            os.Edge.Agent(new DigitalBrain.Access.Actor.Person("owner", "owner"), brain),
            os.Edge.App("app.notes", new DigitalBrain.Access.Actor.Person("owner", "owner"), brain),
        })
        {
            using (os.Edge.Enter(caller))
            {
                var inbound = os.Get<ILinearInbound>(connId);
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => inbound.AcceptHook(new LinearHookDelivery("hook", "d-1", "{}"u8.ToArray(), null), Ct));
                await Assert.ThrowsAsync<UnauthorizedAccessException>(inbound.RebindMcp);
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => inbound.RefreshHook(force: true));
                await Assert.ThrowsAsync<UnauthorizedAccessException>(inbound.RetryRevoke);
            }
        }
    }

    // The owner's choice: a linked desktop signs in to Linear through the cloud broker. The connection holds the PKCE verifier and
    // asks the cloud whether the browser came back, only while the sign-in is pending; the matching verifier gets the tokens.
    [Fact]
    public async Task ALinkedDesktopSignsInThroughTheCloudBroker()
    {
        var brain = new BrainId("linear-broker");
        var broker = new FakeIntegrationCloudBroker();
        await using var os = CreateOs(new FakeLinearApi(), broker);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");

        string? url;
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            url = await os.Get<ILinearWorkspace>(connId).BeginSignIn(Ct);
        }

        var state = Assert.Single(broker.PendingSignIns);
        Assert.Contains(state, url, StringComparison.Ordinal);
        Assert.Contains("admin", broker.SignInScopes);
        os.Clock.Advance(LinearWorkspaceNeuron.SignInCheck);
        await os.Idle();
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            Assert.NotEqual(ConnectionStatus.Connected, (await os.Get<IConnection>(connId).Read()).Status);
        }

        broker.CompleteSignIn(state, new BrokerTokens(ApiKey, "Bearer", 86400, "refresh-1", null, "read write"));
        os.Clock.Advance(LinearWorkspaceNeuron.SignInCheck);
        await os.Idle();

        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            var view = await os.Get<IConnection>(connId).Read();
            Assert.Equal((ConnectionStatus.Connected, "oauth", "Acme"), (view.Status, view.AuthMethodId, view.Account));
        }

        Assert.Empty(broker.PendingSignIns);
    }

    // A sign-in the browser never finishes lapses: the connection stops asking the cloud and forgets the verifier.
    [Fact]
    public async Task ABrokeredSignInThatNeverFinishesLapses()
    {
        var brain = new BrainId("linear-lapse");
        var broker = new FakeIntegrationCloudBroker();
        await using var os = CreateOs(new FakeLinearApi(), broker);
        var connId = new NeuronId(brain, "linear", "connection/linear/main");
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            Assert.NotNull(await os.Get<ILinearWorkspace>(connId).BeginSignIn(Ct));
        }

        os.Clock.Advance(LinearWorkspaceNeuron.LongestSignIn + LinearWorkspaceNeuron.SignInCheck);
        await os.Idle();
        var state = Assert.Single(broker.PendingSignIns);
        broker.CompleteSignIn(state, new BrokerTokens(ApiKey, "Bearer", 86400, "refresh-1", null, "read write"));
        os.Clock.Advance(LinearWorkspaceNeuron.SignInCheck);
        await os.Idle();
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            Assert.NotEqual(ConnectionStatus.Connected, (await os.Get<IConnection>(connId).Read()).Status);
        }
    }

    // A local-only kernel (no cloud link) keeps its own loopback sign-in, so Linear works without IntoChat Cloud.
    [Fact]
    public async Task WithoutACloudLinkSignInFallsBackToTheKernelsOwnLoopback()
    {
        var brain = new BrainId("linear-local");
        var broker = new FakeIntegrationCloudBroker { Available = false };
        await using var os = CreateOs(new FakeLinearApi(), broker);
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        Assert.Null(await os.Get<ILinearWorkspace>(new NeuronId(brain, "linear", "connection/linear/main")).BeginSignIn(Ct));
        Assert.Empty(broker.PendingSignIns);
    }

    [Fact]
    public void WebhookPayloadNeedsLinearsSignatureAFreshTimestampAndAFollowedType()
    {
        const string secret = "linear-webhook-signing-secret";
        var body = Encoding.UTF8.GetBytes("""{"action":"create","type":"Comment","organizationId":"org-1","webhookTimestamp":1764504000000,"url":"https://linear.app/c","data":{"id":"c-1","issueId":"i-1","user":{"name":"Bob"},"issue":{"id":"i-1","identifier":"ENG-1"}}}""");
        var signature = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));
        Assert.True(WebhookSignature.Holds(WebhookScheme.Linear, signature, body, WebhookSignature.SecretBytes(secret)));
        Assert.False(WebhookSignature.Holds(WebhookScheme.Linear, signature, body, WebhookSignature.SecretBytes("another-secret-value")));
        Assert.False(WebhookSignature.Holds(WebhookScheme.Linear, "zz", body, WebhookSignature.SecretBytes(secret)));

        using var doc = JsonDocument.Parse(body);
        Assert.True(LinearWebhookPayload.Fresh(doc.RootElement, DateTimeOffset.FromUnixTimeMilliseconds(1764504030000)));
        Assert.False(LinearWebhookPayload.Fresh(doc.RootElement, DateTimeOffset.FromUnixTimeMilliseconds(1764504061000)));

        var parsed = LinearWebhookPayload.Parse("del", doc.RootElement);
        Assert.NotNull(parsed);
        Assert.Equal(("Comment", "c-1", "i-1", "ENG-1", "Bob"), (parsed!.Type, parsed.CommentId, parsed.IssueId, parsed.Identifier, parsed.CommentAuthor));

        using var project = JsonDocument.Parse("""{"action":"update","type":"Project","organizationId":"org-1","data":{"id":"p"}}""");
        Assert.Null(LinearWebhookPayload.Parse("del", project.RootElement));
    }

    private static LinearIssueSnapshot Issue(string id, string identifier, DateTimeOffset updated, DateTimeOffset? created = null)
        => new(id, identifier, $"Title {identifier}", $"https://linear.app/acme/issue/{identifier}", "Todo", null, "ENG", updated, 0, created ?? updated.AddDays(-10));

    private static TestOS CreateOs(FakeLinearApi api, FakeIntegrationCloudBroker? broker, string? clientId = PublicClient.ClientId)
    {
        RecordingMcp.Reset();
        TestOS? osRef = null;
        var services = new ServiceCollection();
        services.AddSingleton<ILinearApi>(api);
        services.AddSingleton<ISecretSealer>(new PlainSealer());
        services.AddSingleton<IReadOnlyList<ConnectorDefinition>>([LinearModule.Connector]);
        services.AddSingleton<IOptions<LinearOptions>>(Options.Create(new LinearOptions()));
        services.AddSingleton(new PublicIngress(PublicUrl));
        services.AddSingleton<DigitalBrain.Capabilities.Connections.Integrations.IModuleIntegrations<LinearModule>>(new PublicClient(clientId));
        services.AddSingleton<INeuronProxies>(new Proxies(() => osRef!));
        services.AddSingleton(_ => osRef!.Edge);
        if (broker is not null) { services.AddSingleton<IIntegrationCloudBroker>(broker); }
        var os = TestOS.Local(o => o.Services = services.BuildServiceProvider());
        os.Register<LinearWorkspaceNeuron>()
            .Register<LinearHookIndex>()
            .Register<RecordingMcp>()
            .Register<ConnectionCatalogNeuron>();
        osRef = os;
        return os;
    }

    // Linear's GraphQL endpoint for a credential without admin: identity reads work, webhook management is FORBIDDEN.
    private sealed class GraphQlHandler : HttpMessageHandler
    {
        public string LastQuery { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastQuery = await request.Content!.ReadAsStringAsync(cancellationToken);
            var body = LastQuery.Contains("webhookCreate", StringComparison.Ordinal)
                ? """{"data":null,"errors":[{"message":"Forbidden","extensions":{"code":"FORBIDDEN"}}]}"""
                : """{"data":{"viewer":{"id":"u","name":"Ada","displayName":"Ada"},"organization":{"id":"org-1","name":"Acme","urlKey":"acme"}}}""";
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class SingleClientEgress(HttpMessageHandler handler) : DigitalBrain.Capabilities.Http.IEgress
    {
        public HttpClient Client(string name) => new(handler, disposeHandler: false);
    }

    // The linear Integration as a desktop holds it: the public client id only (none when clientId is null), no secret.
    private sealed class PublicClient(string? clientId) : DigitalBrain.Capabilities.Connections.Integrations.IModuleIntegrations<LinearModule>,
        DigitalBrain.Capabilities.Connections.Integrations.IIntegrationHandle
    {
        public const string ClientId = "linear-public-client";
        public string IntegrationId => LinearModule.ManifestName;
        public DigitalBrain.Capabilities.Connections.Integrations.IIntegrationHandle Get(string integrationId) => this;
        public Task<DigitalBrain.Capabilities.Connections.Integrations.IntegrationSnapshot> ReadAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new DigitalBrain.Capabilities.Connections.Integrations.IntegrationSnapshot
            {
                IntegrationId = LinearModule.ManifestName,
                Status = DigitalBrain.Capabilities.Connections.Integrations.IntegrationStatus.Partial,
                Revision = 1,
                Settings = clientId is null ? new(StringComparer.Ordinal) : new(StringComparer.Ordinal) { [LinearModule.ClientIdField] = clientId },
            });
        public Task<string> ReadSecretAsync(string field, CancellationToken cancellationToken = default) => throw new KeyNotFoundException(field);
        public Task<DigitalBrain.Capabilities.Connections.Integrations.ReleasedIntegration> ReleaseAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new DigitalBrain.Capabilities.Connections.Integrations.ReleasedIntegration { Values = new(StringComparer.Ordinal) });
    }

    // Linear's /oauth/revoke as it answers: 200 when it revoked the token, 401 {"error":"Token not found"} for a token it no longer
    // holds. This one holds the access token gone already and the refresh token live; Refusal, when set, is what it answers
    // instead (an error status and body).
    private static Task NoOp() => Task.CompletedTask;

    private sealed class RevokeEndpoint(bool authenticates = true) : HttpMessageHandler
    {
        public List<(Dictionary<string, string> Form, bool Bearer)> Requests { get; } = [];

        public (System.Net.HttpStatusCode Status, string Body)? Refusal { get; set; }

        // When set, answers each request (by its form) before Refusal and the defaults.
        public Func<Dictionary<string, string>, (System.Net.HttpStatusCode Status, string Body)?>? AnswerFor { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var form = (await request.Content!.ReadAsStringAsync(cancellationToken)).Split('&')
                .Select(static pair => pair.Split('='))
                .ToDictionary(static kv => Uri.UnescapeDataString(kv[0]), static kv => Uri.UnescapeDataString(kv[1]), StringComparer.Ordinal);
            Requests.Add((form, request.Headers.Authorization is not null));
            if (AnswerFor?.Invoke(form) is { } answered) { return Answer(answered.Status, answered.Body); }
            if (Refusal is { } refusal) { return Answer(refusal.Status, refusal.Body); }
            if (!authenticates || form.GetValueOrDefault("client_id") != PublicClient.ClientId)
            {
                return Answer(System.Net.HttpStatusCode.Unauthorized, """{"error":"invalid_client"}""");
            }

            return form["token_type_hint"] == "refresh_token"
                ? new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                : Answer(System.Net.HttpStatusCode.Unauthorized, """{"error":"Token not found"}""");
        }

        private static HttpResponseMessage Answer(System.Net.HttpStatusCode status, string body) => new(status)
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };
    }

    private sealed class Proxies(Func<TestOS> os) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => os().Get<T>(id);
    }

    private sealed class PlainSealer : ISecretSealer
    {
        public SealedSecret Seal(string name, string plaintext) => new() { KeyId = "k", Cipher = "x" + Convert.ToBase64String(Encoding.UTF8.GetBytes(plaintext)) };
        public string Open(SealedSecret secret) => Encoding.UTF8.GetString(Convert.FromBase64String(secret.Cipher[1..]));
    }

    private sealed class FakeLinearApi : ILinearApi
    {
        private int _next;

        public LinearIssueSnapshot[] Issues { get; set; } = [];
        public LinearComment[] Comments { get; set; } = [];
        public DateTimeOffset? LastIssuesSince { get; private set; }
        public int IssueQueries { get; private set; }
        public bool AllowWebhooks { get; set; } = true;
        public Dictionary<string, (Uri Url, string Secret)> Webhooks { get; } = new(StringComparer.Ordinal);
        public bool RevokeFails { get; set; }
        public List<(string Access, string? Refresh)> Revocations { get; } = [];

        public bool IdentityFails { get; set; }

        public Task<LinearIdentity> ReadIdentityAsync(string token, CancellationToken ct)
            => IdentityFails ? throw new HttpRequestException("Linear is unreachable")
                : token == ApiKey ? Task.FromResult(new LinearIdentity(Org, "Acme", "acme", "Ada"))
                : token == OtherKey ? Task.FromResult(new LinearIdentity(OtherOrg, "Other Co", "other", "Ada"))
                : throw new LinearAccessDeniedException("refused");

        public string? RevokedWithClient { get; private set; }

        // When set, revocations go through the real client (against a stubbed Linear) instead of RevokeFails.
        public LinearApi? RealRevoke { get; set; }

        // When set, answers each revocation (access, refresh) instead of RevokeFails.
        public Func<string, string?, LinearRevokeResult>? RevokeAnswerFor { get; set; }

        public Task<LinearRevokeResult> RevokeAsync(string clientId, string? clientSecret, string accessToken, string? refreshToken, Func<Task> refreshRevoked, CancellationToken ct)
        {
            RevokedWithClient = clientId;
            Revocations.Add((accessToken, refreshToken));
            if (RealRevoke is { } real) { return real.RevokeAsync(clientId, clientSecret, accessToken, refreshToken, refreshRevoked, ct); }
            if (RevokeAnswerFor is { } answer) { return Task.FromResult(answer(accessToken, refreshToken)); }
            return Task.FromResult(RevokeFails ? new LinearRevokeResult(LinearRevocation.Failed, false) : new LinearRevokeResult(LinearRevocation.Revoked, refreshToken is not null));
        }

        public Task<LinearIssueSnapshot[]> ListIssuesUpdatedSinceAsync(string token, DateTimeOffset since, CancellationToken ct)
        {
            LastIssuesSince = since;
            IssueQueries++;
            return Task.FromResult(Issues.Where(i => i.UpdatedAt > since).ToArray());
        }

        public Task<LinearComment[]> ListCommentsCreatedSinceAsync(string token, DateTimeOffset since, CancellationToken ct)
            => Task.FromResult(Comments.Where(c => c.CreatedAt > since).ToArray());

        public Task<string?> CreateWebhookAsync(string token, Uri url, string secret, CancellationToken ct)
        {
            if (!AllowWebhooks) { return Task.FromResult<string?>(null); }
            var id = $"wh-{++_next}";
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
            Webhooks.Remove(webhookId);
            return Task.CompletedTask;
        }
    }

    [Neuron("mcp")]
    public sealed class RecordingMcp : Neuron, IConnection
    {
        public static List<(string Method, string Payload)> ConnectCalls { get; } = [];
        public static int Disconnects { get; private set; }

        public static void Reset()
        {
            ConnectCalls.Clear();
            Disconnects = 0;
        }

        public Task<ConnectionView> Read() => Task.FromResult(new ConnectionView("mcp", "linear", "bearer-token", ConnectionStatus.Connected, null, null, null, null));
        public Task<ConnectionView> Connect(string authMethodId, string value) { ConnectCalls.Add((authMethodId, value)); return Read(); }
        public Task<ConnectionView> Probe() => Read();
        public Task Disconnect()
        {
            Disconnects++;
            return Task.CompletedTask;
        }
        public Task ShareInto(string brainId, string app) => Task.CompletedTask;
        public Task UnshareFrom(string brainId, string app) => Task.CompletedTask;
        public Task<bool> IsSharedInto(string brainId, string app) => Task.FromResult(false);
        public Task ShareWith(string principalId) => Task.CompletedTask;
        public Task UnshareWith(string principalId) => Task.CompletedTask;
        public Task<bool> IsSharedWith(string principalId) => Task.FromResult(false);
        public Task<ConnectionView> Adopt(string authMethodId, string? account) => Read();
        public Task<Dictionary<string, SealedSecret>> ExportFor(string brainId) => Task.FromResult(new Dictionary<string, SealedSecret>(StringComparer.Ordinal));
        public Task<ConnectionView> Import(string authMethodId, string? account, Dictionary<string, SealedSecret> secrets, ConnectionStatus status, string? detail) => Read();
    }
}
