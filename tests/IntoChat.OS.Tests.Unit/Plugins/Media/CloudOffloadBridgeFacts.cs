using System.Net.WebSockets;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Microsoft.Playwright;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Tests.Unit.Plugins.Media;

public sealed class CloudOffloadBridgeFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void BuildCloudSetupFrameJson_SendsOnlyInstructionsAndToolSchemasWithoutCustodyKeys()
    {
        var curated = new AITool[]
        {
            TalkToolDispatcher.CreateBrainTurnTool(),
            AIFunctionFactory.Create((string q) => q, "memory_search", "Search personal memory"),
        };

        var json = TalkSessionBridge.BuildCloudSetupFrameJson("Be brief and helpful.", curated);

        Assert.Contains("\"type\":\"setup\"", json, StringComparison.Ordinal);
        Assert.Contains("Be brief and helpful.", json, StringComparison.Ordinal);
        Assert.Contains("\"name\":\"run_brain_turn\"", json, StringComparison.Ordinal);
        Assert.Contains("\"name\":\"memory_search\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("master.key", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SigningKey", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EnforceLocalToolPolicyAsync_RequiresPersonForWritePlanAndHonorsBrainCapabilityPolicy()
    {
        await using var os = TestOS.Local();
        var brain = new BrainId("brain-1");
        var owner = os.Edge.Person("owner-1", "acc-1", brain);
        var agent = os.Edge.Agent(new Actor.Person("owner-1", "acc-1"), brain);

        var deniedAgent = await TalkSessionBridge.EnforceLocalToolPolicyAsync(
            new DefaultBrainCapabilityPolicy(), brain, agent, "run_brain_turn", requiresPersonWrite: true, Ct);
        Assert.False(deniedAgent.Allowed);
        Assert.Contains("WritePlan.RequiresPerson", deniedAgent.DenialReason, StringComparison.Ordinal);

        var deniedPolicy = await TalkSessionBridge.EnforceLocalToolPolicyAsync(
            new DenyCapabilityPolicy(), brain, owner, "run_brain_turn", requiresPersonWrite: true, Ct);
        Assert.False(deniedPolicy.Allowed);
        Assert.Contains("CLAIM_REQUIRED", deniedPolicy.DenialReason, StringComparison.Ordinal);

        var allowed = await TalkSessionBridge.EnforceLocalToolPolicyAsync(
            new DefaultBrainCapabilityPolicy(), brain, owner, "run_brain_turn", requiresPersonWrite: true, Ct);
        Assert.True(allowed.Allowed);
    }

    [Fact]
    public void TryResolveCloudTalkUri_RequiresEntitlementTokenAndBuildsWssUri()
    {
        var missingToken = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IntoChatOS:Cloud:BaseUrl"] = "https://cloud.intochat.io",
        }).Build();
        Assert.False(TalkEndpoint.TryResolveCloudTalkUri(missingToken, out _, out _));

        var valid = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IntoChatOS:Cloud:BaseUrl"] = "https://cloud.intochat.io",
            ["IntoChatOS:Cloud:ComputeEntitlementToken"] = "jwt-token-value",
        }).Build();
        Assert.True(TalkEndpoint.TryResolveCloudTalkUri(valid, out var wsUri, out var token));
        Assert.Equal("wss://cloud.intochat.io/compute/v1/talk/ws", wsUri.ToString());
        Assert.Equal("jwt-token-value", token);
    }

    [Fact]
    public async Task InoCursorProtocol_EvaluateProposalPolicyAsync_EnforcesUserConfirmationAndWritePlanRequiresPerson()
    {
        await using var os = TestOS.Local();
        var brain = new BrainId("brain-2");
        var owner = os.Edge.Person("owner-2", "acc-2", brain);
        var agent = os.Edge.Agent(new Actor.Person("owner-2", "acc-2"), brain);
        var proposal = new InoCursorPacket("ino_action_proposal", 0.4, 0.6, "act-99", "Submit order");
        var writePlan = WritePlan.WriteFile(new ItemId("folder-1"), "order.txt") with { RequiresPerson = true };

        var rejectedUnconfirmed = await InoCursorProtocol.EvaluateProposalPolicyAsync(proposal, new DefaultBrainCapabilityPolicy(), owner, writePlan, userApproved: false, Ct);
        Assert.False(rejectedUnconfirmed.Approved);

        var rejectedAgent = await InoCursorProtocol.EvaluateProposalPolicyAsync(proposal, new DefaultBrainCapabilityPolicy(), agent, writePlan, userApproved: true, Ct);
        Assert.False(rejectedAgent.Approved);

        var rejectedCap = await InoCursorProtocol.EvaluateProposalPolicyAsync(proposal, new DenyCapabilityPolicy(), owner, writePlan, userApproved: true, Ct);
        Assert.False(rejectedCap.Approved);

        var approved = await InoCursorProtocol.EvaluateProposalPolicyAsync(proposal, new DefaultBrainCapabilityPolicy(), owner, writePlan, userApproved: true, Ct);
        Assert.True(approved.Approved);
        Assert.Equal("act-99", approved.ActionId);
    }

    [Fact]
    public async Task TalkToolDispatcher_ExecuteCallsAsync_EnforcesBrainCapabilityPolicyAndPersonLocally()
    {
        await using var os = TestOS.Local();
        var brain = new BrainId("brain-3");
        var owner = os.Edge.Person("owner-3", "acc-3", brain);
        var agent = os.Edge.Agent(new Actor.Person("owner-3", "acc-3"), brain);
        var turnRuns = 0;

        async Task<int> RunCallAsync(IBrainCapabilityPolicy policy, Caller caller, string callId)
        {
            await using var session = new TalkSessionBridge.CloudTalkWebSocketSession();
            var dispatcher = new TalkToolDispatcher(
                (_, _) => Task.CompletedTask,
                session,
                (_, _, _) => { turnRuns++; return Task.FromResult("ok-turn"); },
                null,
                authorizeLocalTool: (name, reqPerson, ct) => TalkSessionBridge.EnforceLocalToolPolicyAsync(policy, brain, caller, name, reqPerson, ct));
            var call = new FunctionCallContent(callId, TalkToolDispatcher.BrainTurnToolName, new Dictionary<string, object?> { ["request"] = "list" });
            await dispatcher.ExecuteCallsAsync([call], () => null, () => { }, Ct, Ct);
            return turnRuns;
        }

        Assert.Equal(0, await RunCallAsync(new DefaultBrainCapabilityPolicy(), agent, "c-1"));
        Assert.Equal(0, await RunCallAsync(new DenyCapabilityPolicy(), owner, "c-2"));
        Assert.Equal(1, await RunCallAsync(new DefaultBrainCapabilityPolicy(), owner, "c-3"));
    }

    [Fact]
    public async Task CloudSkyDiveClientSession_SendDecisionAsync_EnforcesLocalPolicyBeforeSendingPacket()
    {
        await using var os = TestOS.Local();
        var brain = new BrainId("brain-4");
        var owner = os.Edge.Person("owner-4", "acc-4", brain);
        var writePlan = WritePlan.WriteFile(new ItemId("f-1"), "ok.txt") with { RequiresPerson = true };
        var proposal = new InoCursorPacket("ino_action_proposal", 0.5, 0.5, "act-ws", "Confirm");
        var (app, wsUri, received) = await StartSkyDiveProbeHostAsync();
        await using var disposeApp = app;

        await using (var client = new CloudSkyDiveClientSession())
        {
            await client.ConnectAsync(wsUri, "ent-token", Ct);
            var sent = await client.SendDecisionAsync(proposal, new DenyCapabilityPolicy(), owner, writePlan, true, Ct);
            Assert.False(sent.Approved);
        }
        Assert.Contains("\"approved\":false", await received.Task.WaitAsync(Ct), StringComparison.Ordinal);
        await app.StopAsync(CancellationToken.None);
    }

    private static async Task<(WebApplication App, Uri WsUri, TaskCompletionSource<string> Received)> StartSkyDiveProbeHostAsync()
    {
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        app.UseWebSockets();
        app.Map("/compute/v1/skydive/session", async ctx =>
        {
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            var buf = new byte[4096];
            var res = await ws.ReceiveAsync(buf, ctx.RequestAborted);
            _ = received.TrySetResult(Encoding.UTF8.GetString(buf, 0, res.Count));
            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
        });
        await app.StartAsync(Ct);
        return (app, new UriBuilder(app.Urls.First()) { Scheme = "ws", Path = "/compute/v1/skydive/session" }.Uri, received);
    }

    [Fact]
    public void PlaywrightSessionProvider_TryResolveSkyDiveEndpoint_BuildsWssUri()
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IntoChatOS:Cloud:BaseUrl"] = "https://cloud.intochat.io",
            ["IntoChatOS:Cloud:ComputeEntitlementToken"] = "jwt-sd",
        }).Build();

        Assert.True(PlaywrightSessionProvider.TryResolveSkyDiveEndpoint(cfg, out var uri, out var token));
        Assert.Equal("wss://cloud.intochat.io/compute/v1/skydive/session", uri.ToString());
        Assert.Equal("jwt-sd", token);
    }

    private sealed class DenyCapabilityPolicy : IBrainCapabilityPolicy
    {
        public CapabilityDecision Evaluate(BrainResidency residency, BrainCapability capability, string? resource = null, int turnsUsed = 0)
            => CapabilityDecision.RequireClaim(capability, "Claim required", resource);

        public ValueTask<CapabilityDecision> EvaluateAsync(string brainId, BrainCapability capability, string? resource = null, CancellationToken ct = default)
            => ValueTask.FromResult(CapabilityDecision.RequireClaim(capability, "Claim required", resource));
    }
}
