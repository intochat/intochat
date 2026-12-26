using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Confirmation;
using IntoChat.Sdk.Tools.Confirmation;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Neurons;
using IntoChat.Sdk.Tools;
using IntoChat.Signals.Watch;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using IntoChat.Boot.Contracts;
using IntoChat.Sdk.Cloud.Boot;
using IntoChat.Capabilities.Identity;
using IntoChat.Runtime;

namespace IntoChat.Tests.Integration.Security;

// Zero-trust MCP invariants: every MCP caller (even loopback with TrustLoopbackAgents=true or a presence token on /mcp and
// /brains/{id}/mcp) is always stamped as Actor.Agent — confirmations_decide is never exposed, and confirmations_list
// refuses MCP callers. Owner confirmation answers go through the owner REST door (POST /brains/{id}/confirmations/{planId}
// with PresenceProof). Unknown brain ids on /brains/{id}/mcp return 404 without auto-creation, and remote-relayed requests stay refused.
public sealed class McpOwnerStandingAndBrainRouteFacts(McpOwnerStandingAndBrainRouteFacts.LoopbackMcpFixture fixture)
    : IClassFixture<McpOwnerStandingAndBrainRouteFacts.LoopbackMcpFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private EdgeKernelHarness Host => fixture.Host;

    [Fact]
    public async Task McpCallers_EvenLoopback_StayConfinedAsAgent_WhileOwnerRestDoorApprovesConfirmations()
    {
        var scope = Host.Scope;
        var planId = await RaisePendingPlanAsync(scope, "Approval via owner REST door");
        Assert.True(await IsPendingAsync(scope, planId));

        foreach (var (path, token) in new (string Path, string? Token)[]
        {
            ($"/brains/{scope}/mcp", null),
            ("/mcp", null),
            ($"/brains/{scope}/mcp", Host.PresenceToken),
        })
        {
            await using var client = await McpClientAsync(path, token);
            var tools = await client.ListToolsAsync(cancellationToken: Ct);
            Assert.DoesNotContain(tools, t =>
                string.Equals(t.Name, "confirmations_list", StringComparison.Ordinal) ||
                string.Equals(t.Name, "confirmations_decide", StringComparison.Ordinal));

            var ex = await Assert.ThrowsAsync<McpProtocolException>(() =>
                client.CallToolAsync("confirmations_list", new Dictionary<string, object?>(), cancellationToken: Ct).AsTask());
            Assert.Contains("Unknown tool", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        Assert.True(await IsPendingAsync(scope, planId));

        using var ownerHttp = new HttpClient { BaseAddress = Host.BaseAddress };
        ownerHttp.DefaultRequestHeaders.Add(PresenceProof.HeaderName, Host.PresenceToken);
        using var approved = await ownerHttp.PostAsJsonAsync($"/brains/{scope}/confirmations/{planId}", new { approve = true }, Ct);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);

        Assert.False(await IsPendingAsync(scope, planId));
        Assert.True(await OutcomeApprovedAsync(scope, planId));
    }

    [Fact]
    public async Task BrainMcpRoute_RefusesUnknownBrainId_WithoutAutoCreating_AndStillAdmitsTheOwnerBrain()
    {
        var scope = Host.Scope;
        var unknown = "t13-unknown-" + Guid.NewGuid().ToString("N")[..8];

        // Unknown brain id on the brain MCP route: refused (404) before admission/initializer can create it.
        using var refused = await SendInitializeAsync($"/brains/{unknown}/mcp", presenceToken: null);
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);

        // It was not created: a second probe is still 404 and the brain is not in the owner's brain list.
        using var refusedAgain = await SendInitializeAsync($"/brains/{unknown}/mcp", presenceToken: null);
        Assert.Equal(HttpStatusCode.NotFound, refusedAgain.StatusCode);

        // The real owner brain is still admitted on the loopback MCP route, and the unknown id never entered its brain list.
        await using var client = await McpClientAsync($"/brains/{scope}/mcp", presenceToken: null);
        var context = await client.CallToolAsync("neurons_context", new Dictionary<string, object?>(), cancellationToken: Ct);
        Assert.True(context.IsError != true, $"Expected neurons_context on the owner brain to succeed, got: {ExtractText(context)}");
        var contextText = ExtractText(context);
        Assert.Contains($"\"brainId\":\"{scope}\"", contextText, StringComparison.OrdinalIgnoreCase);
        using var contextJson = JsonDocument.Parse(contextText);
        var brains = Property(contextJson.RootElement, "brains").EnumerateArray().Select(static b => b.GetString() ?? "").ToHashSet(StringComparer.Ordinal);
        Assert.Contains(scope, brains);
        Assert.DoesNotContain(unknown, brains);
    }

    [Fact]
    public async Task RemoteRelayedRequests_StayRefused_OnRootAndBrainMcp_WhileLoopbackIsAdmitted()
    {
        var scope = Host.Scope;
        foreach (var path in new[] { "/mcp", $"/brains/{scope}/mcp" })
        {
            // Plain loopback is admitted (the local-dev proof).
            using var ok = await SendInitializeAsync(path, presenceToken: null);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

            // A public tunnel / external proxy relayed request is refused at the edge.
            using var xff = await SendInitializeAsync(path, presenceToken: null, headers: new Dictionary<string, string>
            {
                ["X-Forwarded-For"] = "203.0.113.42",
                ["X-Forwarded-Host"] = "my-brain.trycloudflare.com",
            });
            Assert.Equal(HttpStatusCode.Unauthorized, xff.StatusCode);

            using var forwarded = await SendInitializeAsync(path, presenceToken: null, headers: new Dictionary<string, string>
            {
                ["Forwarded"] = "for=203.0.113.42",
            });
            Assert.Equal(HttpStatusCode.Unauthorized, forwarded.StatusCode);
        }
    }

    [Fact]
    public async Task SignalsWait_IsListed_ReceivesPublishedSignal_AndRefusesGuestCallers()
    {
        var scope = Host.Scope;
        await using var client = await McpClientAsync($"/brains/{scope}/mcp", presenceToken: null);
        var tools = await client.ListToolsAsync(cancellationToken: Ct);
        Assert.Contains(tools, t => string.Equals(t.Name, "signals_wait", StringComparison.Ordinal));

        var workId = "work-" + Guid.NewGuid().ToString("N")[..8];
        var waitTask = client.CallToolAsync("signals_wait", new Dictionary<string, object?> { ["workId"] = workId, ["timeoutSeconds"] = 10 }, cancellationToken: Ct).AsTask();
        await Task.Delay(150, Ct);
        await Host.Services.GetRequiredService<IGrainSignalSink>().PublishAsync(
            new NeuronId(new BrainId(scope), "test.source", workId),
            new WorkUpdated(workId, "owner", "Test", WorkStatus.Completed, 1, 1, "done"),
            ct: Ct);

        var result = await waitTask;
        Assert.True(result.IsError != true, ExtractText(result));
        Assert.Contains(workId, ExtractText(result), StringComparison.Ordinal);

        var edge = Edge();
        using var guestScope = Host.Services.CreateScope();
        using var _ = edge.Enter(edge.App(GuestSurface.AppId, new Actor.Person("try-guest", "try-guest"), new BrainId(scope)));
        Assert.Throws<UnauthorizedAccessException>(guestScope.ServiceProvider.GetRequiredService<ISignalWatch>);
    }

    private async Task<string> RaisePendingPlanAsync(string scope, string title)
    {
        var planId = $"t13-{Guid.NewGuid():N}";
        var plan = new ConfirmationRequest(
            planId,
            title,
            "T13 MCP confirmation standing fact",
            scope,
            Timeout: TimeSpan.FromMinutes(4),
            ApproveLabel: "Approve",
            DenyLabel: "Deny");
        var edge = Edge();
        using var _ = edge.EnterInProcess();
        using var __ = edge.Enter(edge.Scheduler(new BrainId(scope)));
        var requests = Host.Services.GetRequiredService<INeuronProxies>().Get<IConfirmations>(IConfirmations.Of(new BrainId(scope)));
        await requests.Request(plan);
        return planId;
    }

    private async Task<bool> IsPendingAsync(string scope, string planId)
    {
        using var _ = Edge().EnterKernel(new BrainId(scope));
        var inbox = Host.Services.GetRequiredService<INeuronProxies>().Get<IConfirmations>(IConfirmations.Key(scope));
        var pending = await inbox.Pending();
        return pending.Any(p => string.Equals(p.Request.Id, planId, StringComparison.Ordinal));
    }

    private async Task<bool> OutcomeApprovedAsync(string scope, string planId)
    {
        using var _ = Edge().EnterKernel(new BrainId(scope));
        var outcome = await Host.Services.GetRequiredService<INeuronProxies>().Get<IConfirmations>(IConfirmations.Of(new BrainId(scope))).Get(planId);
        return outcome is { Approved: true };
    }

    private CallerAuthority Edge() => Host.Services.GetRequiredService<CallerAuthority>();

    private Task<McpClient> McpClientAsync(string path, string? presenceToken)
    {
        var http = new HttpClient { BaseAddress = Host.BaseAddress };
        if (presenceToken is not null)
        {
            http.DefaultRequestHeaders.Add(PresenceProof.HeaderName, presenceToken);
        }
        return McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(Host.BaseAddress, path),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, http, ownsHttpClient: true),
            cancellationToken: Ct);
    }

    private async Task<HttpResponseMessage> SendInitializeAsync(string path, string? presenceToken, IReadOnlyDictionary<string, string>? headers = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""",
                Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (presenceToken is not null)
        {
            request.Headers.Add(PresenceProof.HeaderName, presenceToken);
        }
        if (headers is not null)
        {
            foreach (var (name, value) in headers)
            {
                request.Headers.TryAddWithoutValidation(name, value);
            }
        }
        return await Host.Client.SendAsync(request, Ct);
    }

    private static string ExtractText(CallToolResult result)
        => string.Join("\n", result.Content.OfType<TextContentBlock>().Select(b => b.Text));

    private static JsonElement Property(JsonElement element, string name)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) { return property.Value; }
        }
        throw new KeyNotFoundException($"Property '{name}' not found in {element.GetRawText()}");
    }

    public sealed class LoopbackMcpFixture : IAsyncLifetime
    {
        internal EdgeKernelHarness Host { get; private set; } = null!;

        public async ValueTask InitializeAsync()
            => Host = await EdgeKernelHarness.StartAsync(CancellationToken.None, settings: new Dictionary<string, string?>
            {
                [CallerAuthOptions.SectionName + ":TrustLoopbackAgents"] = "true",
            });

        public async ValueTask DisposeAsync()
        {
            if (Host is not null) { await Host.DisposeAsync(); }
        }
    }
}
