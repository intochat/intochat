using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Runtime;
using EdgeKernelHarness = IntoChat.OS.Tests.Integration.Security.Gate20EdgeApprovalWallFacts.EdgeKernelHarness;

namespace IntoChat.OS.Tests.Integration.Security;

// T13 cutover fixes: a loopback-proved owner through /mcp and /brains/{id}/mcp is stood as the owner person (the same standing the
// REST door proves), so confirmations_list / confirmations_decide work and a pending codebase_trash is completed by the person's
// approval; a remote-relayed request stays refused; an unknown brain id on the brain MCP route is refused, never auto-created.
public sealed class McpOwnerStandingAndBrainRouteFacts(McpOwnerStandingAndBrainRouteFacts.LoopbackMcpFixture fixture)
    : IClassFixture<McpOwnerStandingAndBrainRouteFacts.LoopbackMcpFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private EdgeKernelHarness Host => fixture.Host;

    [Fact]
    public async Task LoopbackMcpConfirmationsListAndDecide_ListPending_ApprovePlan_AndPresenceAgentCannot()
    {
        var scope = Host.Scope;
        var planId = await RaisePendingPlanAsync(scope, "Approval over MCP");
        Assert.True(await IsPendingAsync(scope, planId));

        // The loopback owner on the brain MCP route: the same stood person the REST door proves.
        await using (var client = await McpClientAsync($"/brains/{scope}/mcp", presenceToken: null))
        {
            var listed = await client.CallToolAsync("confirmations_list", new Dictionary<string, object?>(), cancellationToken: Ct);
            Assert.NotEqual(true, listed.IsError);
            Assert.Contains(planId, ExtractText(listed), StringComparison.Ordinal);

            var decided = await client.CallToolAsync(
                "confirmations_decide",
                new Dictionary<string, object?> { ["planId"] = planId, ["approve"] = true },
                cancellationToken: Ct);
            Assert.True(decided.IsError != true, $"Expected confirmations_decide to succeed, got: {ExtractText(decided)}");
            Assert.Contains("\"delivered\":true", ExtractText(decided), StringComparison.OrdinalIgnoreCase);
        }

        Assert.False(await IsPendingAsync(scope, planId));
        Assert.True(await OutcomeApprovedAsync(scope, planId));

        // The root /mcp loopback owner is stood too.
        var rootPlanId = await RaisePendingPlanAsync(scope, "Approval over root MCP");
        await using (var rootClient = await McpClientAsync("/mcp", presenceToken: null))
        {
            var listed = await rootClient.CallToolAsync("confirmations_list", new Dictionary<string, object?>(), cancellationToken: Ct);
            Assert.NotEqual(true, listed.IsError);
            Assert.Contains(rootPlanId, ExtractText(listed), StringComparison.Ordinal);

            var decided = await rootClient.CallToolAsync(
                "confirmations_decide",
                new Dictionary<string, object?> { ["planId"] = rootPlanId, ["approve"] = true },
                cancellationToken: Ct);
            Assert.True(decided.IsError != true, $"Expected root confirmations_decide to succeed, got: {ExtractText(decided)}");
        }
        Assert.True(await OutcomeApprovedAsync(scope, rootPlanId));

        // A presence-proved caller is the assistant acting for the person (not the loopback person): no owner standing for confirmations.
        var agentPlanId = await RaisePendingPlanAsync(scope, "Approval by a presence agent");
        await using (var agentClient = await McpClientAsync($"/brains/{scope}/mcp", presenceToken: Host.PresenceToken))
        {
            var listed = await agentClient.CallToolAsync("confirmations_list", new Dictionary<string, object?>(), cancellationToken: Ct);
            Assert.True(listed.IsError == true, $"Expected a non-loopback MCP caller to be refused confirmations_list, got: {ExtractText(listed)}");
            Assert.Contains("requires a direct owner person caller", ExtractText(listed), StringComparison.Ordinal);
        }
        Assert.True(await IsPendingAsync(scope, agentPlanId));
    }

    [Fact]
    public async Task LoopbackMcpCodebaseTrash_ReturnsPendingFast_ThenConfirmationsDecideDeletesTheFile()
    {
        var scope = Host.Scope;
        var repo = Directory.CreateTempSubdirectory("intochat-t13-trash-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(repo, "src"));
            var file = Path.Combine(repo, "src", "disposable.txt");
            await File.WriteAllTextAsync(file, "remove me", Ct);

            await using var client = await McpClientAsync($"/brains/{scope}/mcp", presenceToken: null);
            var opened = await client.CallToolAsync(
                "codebase_open",
                new Dictionary<string, object?> { ["repository"] = repo },
                cancellationToken: Ct);
            Assert.True(opened.IsError != true, $"Expected codebase_open to succeed, got: {ExtractText(opened)}");

            // codebase_trash must return promptly with a pending plan instead of blocking on the person's answer.
            var trash = await client.CallToolAsync(
                "codebase_trash",
                new Dictionary<string, object?> { ["path"] = "src/disposable.txt" },
                cancellationToken: Ct).AsTask().WaitAsync(TimeSpan.FromSeconds(20), Ct);
            Assert.True(trash.IsError != true, $"Expected codebase_trash to succeed, got: {ExtractText(trash)}");
            using var trashJson = JsonDocument.Parse(ExtractText(trash));
            var result = trashJson.RootElement;
            Assert.Equal("pending", Property(result, "reason").GetString());
            var planId = Property(result, "planId").GetString();
            Assert.False(string.IsNullOrWhiteSpace(planId));
            Assert.False(Property(result, "removed").GetBoolean());
            Assert.True(File.Exists(file));

            // The person lists the pending plan and approves it over MCP: the file is removed after approval only.
            var listed = await client.CallToolAsync("confirmations_list", new Dictionary<string, object?>(), cancellationToken: Ct);
            Assert.NotEqual(true, listed.IsError);
            Assert.Contains(planId!, ExtractText(listed), StringComparison.Ordinal);

            var decided = await client.CallToolAsync(
                "confirmations_decide",
                new Dictionary<string, object?> { ["planId"] = planId!, ["approve"] = true },
                cancellationToken: Ct);
            Assert.True(decided.IsError != true, $"Expected confirmations_decide to approve the trash, got: {ExtractText(decided)}");

            await AsyncWait.EventuallyAsync(() => !File.Exists(file), timeout: TimeSpan.FromSeconds(20),
                message: "The approved codebase trash did not remove the file.", ct: Ct);
            Assert.False(File.Exists(file));
        }
        finally
        {
            try { Directory.Delete(repo, recursive: true); } catch (IOException) { }
        }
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

    private async Task<string> RaisePendingPlanAsync(string scope, string title)
    {
        var planId = $"t13-{Guid.NewGuid():N}";
        var plan = new ConfirmationPlan(
            planId,
            ConfirmationAction.Other,
            Destructive: false,
            Title: title,
            Body: "T13 MCP confirmation standing fact",
            ApproveLabel: "Approve",
            DenyLabel: "Deny",
            TargetLabel: scope)
        {
            Expiry = TimeSpan.FromMinutes(4),
            RequiresPerson = true,
        };
        var edge = Edge();
        using var _ = edge.EnterInProcess();
        using var __ = edge.Enter(edge.Scheduler(new BrainId(scope)));
        var requests = Host.Services.GetRequiredService<INeuronProxies>().Get<IConfirmationRequests>(IConfirmationRequests.Of(new BrainId(scope)));
        Assert.Null(await requests.Request(plan));
        return planId;
    }

    private async Task<bool> IsPendingAsync(string scope, string planId)
    {
        using var _ = Edge().EnterKernel(new BrainId(scope));
        var inbox = Host.Services.GetRequiredService<INeuronProxies>().Get<IConfirmationInbox>(IConfirmationInbox.Key(scope));
        var state = await inbox.Read();
        return state.Pending.Any(p => string.Equals(p.PlanId, planId, StringComparison.Ordinal));
    }

    private async Task<bool> OutcomeApprovedAsync(string scope, string planId)
    {
        using var _ = Edge().EnterKernel(new BrainId(scope));
        var outcome = await Host.Services.GetRequiredService<INeuronProxies>().Get<IConfirmationRequests>(IConfirmationRequests.Of(new BrainId(scope))).Outcome(planId);
        return outcome is { Outcome: ConfirmationOutcome.Approved };
    }

    private EdgeAuthority Edge() => Host.Services.GetRequiredService<EdgeAuthority>();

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
                [EdgeOptions.SectionName + ":TrustLoopbackAgents"] = "true",
            });

        public async ValueTask DisposeAsync()
        {
            if (Host is not null) { await Host.DisposeAsync(); }
        }
    }
}
