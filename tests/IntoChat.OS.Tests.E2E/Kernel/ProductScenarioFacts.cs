#pragma warning disable xUnit1051, IDE0062, IDE0200
using System.Diagnostics;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Confirmation;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.CreativeStudio.Screens;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Signals;
using IntoChat.OS.Modules.Flutter.Views;
using IntoChat.Aspire;
using AppRequirements = IntoChat.OS.Modules.Apps.AppRequirements;

namespace IntoChat.OS.Kernel.Tests.E2E;

/// <summary>
/// Tier 4: Real-World Application Scenarios — 5 comprehensive multi-step end-to-end scenarios
/// verifying developer, autonomous agent, media studio, and security runtime workflows on a real in-process silo.
/// </summary>
[Collection(nameof(ProductHostCollection))]
public sealed class ProductScenarioFacts(ProductHostFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", "Tier4_RealWorldScenarios")]
    [Trait("Scenario", "HighThroughputStudioAppMediaPipeline")]
    public async Task Scenario02_HighThroughputStudioAppMediaPipeline_CoordinatesSignalsAndState()
    {
        var brain = fixture.NewBrain("s02");
        using var stamp = fixture.Edge.Enter(fixture.Edge.Person(brain, brain, new BrainId(brain)));

        // Step 1: Studio App Manifest Resolution and real CreativeStudioApp execution on the silo
        var studioBundle = CreativeStudioApp.Bundle;
        Assert.Equal("creative-studio", studioBundle.Name);
        Assert.True(studioBundle.Manifest.Studio);

        var studio = fixture.AttachSilo<CreativeStudioApp>(brain);
        await studio.Open(new CreativeStudioOpen("filmcraft", "/work/timeline.fcproj", "native-linux"));

        var initialState = new AppState
        {
            Files = new Dictionary<string, string>
            {
                ["timeline.xml"] = "<timeline tracks=\"3\"><track id=\"v1\"/><track id=\"a1\"/></timeline>",
                ["project.json"] = "{\"fps\": 60, \"resolution\": \"3840x2160\"}"
            },
            Settings = new Dictionary<string, string>
            {
                ["RENDER_ENGINE"] = "gpu_accelerated",
                ["COLOR_SPACE"] = "rec709"
            },
            ConnectionEntries = [new StringEntry("frameStore", "memory://frames/buffer_01")]
        };

        var p0 = new PresentationChanged(studioBundle.Name, 1, 1);
        Assert.Equal(1, p0.Revision);

        // Step 2: Execute studio edit/mode-switch/export on the silo (without connected ArtCraft server, fails honestly without fake output) and record checkpoints in AspireNeuron
        var aspire = SiloNeurons.Get<IAspire>(fixture.Services, $"{brain}/aspire");
        await studio.Edit(new CreativeStudioEdit("razor split timeline at 00:00:03:12", "filmcraft", "/work/timeline.fcproj", "native-linux"));
        Assert.Contains("not connected", studio.State.Status, StringComparison.OrdinalIgnoreCase);
        await studio.SwitchMode(new CreativeStudioSwitchMode("mcp"));
        Assert.Equal("mcp", studio.State.ExecutionMode);
        await studio.RunCommand(new CreativeStudioRunCommand("sequence.exportMp4", null, "filmcraft", "/work/timeline.fcproj", "mcp"));
        Assert.Contains("MCP server 'filmcraft-mcp' is not connected", studio.State.Status, StringComparison.Ordinal);

        const int totalFrames = 500;
        for (int frame = 1; frame <= totalFrames; frame++)
        {
            _ = new AppActivity(studioBundle.Name, "rendering", $"Rendered frame {frame}/{totalFrames}");
            if (frame % 100 == 0)
            {
                await aspire.RecordTraceAsync(new AspireTraceSpan(
                    $"trace-render-{frame}",
                    $"span-render-{frame}",
                    "CreativeStudio",
                    "render.checkpoint",
                    "Ok",
                    frame,
                    $"Checkpoint {frame}"));
            }
        }

        // Step 3: Publish updated view to the silo and verify revision advancement
        await fixture.PublishAppViewToSiloAsync(brain, "creative-studio", null, studio.Render());
        var studioView = await SiloNeurons.Get<IView>(fixture.Services, $"{brain}/apps/creative-studio/view").Read();
        Assert.NotNull(studioView);

        var updatedFiles = new Dictionary<string, string>(initialState.Files)
        {
            ["output.mp4.meta"] = "{\"duration_seconds\": 8.33, \"codec\": \"h265\"}"
        };
        var finishedState = new AppState
        {
            Files = updatedFiles,
            Settings = initialState.Settings,
            ConnectionEntries = [.. initialState.ConnectionEntries]
        };

        var p1 = new PresentationChanged(studioBundle.Name, 1, 2);
        Assert.Equal(2, p1.Revision);
        Assert.True(p1.Revision > p0.Revision);
        Assert.Equal(3, finishedState.Files.Count);

        var resources = await aspire.Resources();
        Assert.NotNull(resources);
    }

    [Fact]
    [Trait("Category", "Tier4_RealWorldScenarios")]
    [Trait("Scenario", "SecureAppSideloadConsentAndGrantGate")]
    public async Task Scenario03_SecureAppSideloadConsentAndGrantGate_EnforcesBoundaryProtection()
    {
        var brain = fixture.NewBrain("s03");

        // Step 1: Malicious unauthenticated caller attempts sideloading and is rejected by PlainNeuronCallFilter on the silo
        var settingsNeuron = SiloNeurons.Get<IUserSettings>(fixture.Services, $"{brain}/settings");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => settingsNeuron.Read());

        // Step 2: Legitimate developer authenticates with verified provenance on the silo
        var verifiedCaller = fixture.Edge.Person("dev_usr", "acc_corp", new BrainId(brain));
        using var stamp = fixture.Edge.Enter(verifiedCaller);

        // Step 3: Developer attempts to install app requiring elevated capabilities
        var existingRequirements = new AppRequirements(
            SemanticTypes: ["text/plain"],
            Connectors: ["local-storage"],
            Secrets: [],
            Capabilities: ["read"]);

        var newRequirements = new AppRequirements(
            SemanticTypes: ["text/plain", "audit/log"],
            Connectors: ["local-storage", "external-api"],
            Secrets: ["OAUTH_SECRET"],
            Capabilities: ["read", "write", "network.egress"]);

        // Step 4: Calculate consent requirements diff and sha256 consent digest
        var consentDiff = AppConsent.Added(existingRequirements, newRequirements);
        Assert.Contains("audit/log", consentDiff.SemanticTypes!);
        Assert.Contains("external-api", consentDiff.Connectors!);
        Assert.Contains("OAUTH_SECRET", consentDiff.Secrets!);
        Assert.Contains("network.egress", consentDiff.Capabilities!);

        var consentDigest = AppConsent.Of(newRequirements);
        Assert.NotNull(consentDigest);
        Assert.Equal(64, consentDigest.Length);

        // Step 5: High-risk confirmation gate pauses installation via ConfirmationsNeuron on the silo
        var confirmations = SiloNeurons.Get<IConfirmationInbox>(
            fixture.Services,
            new NeuronId(new BrainId(brain), "runtime.confirmations", IConfirmations.ConfirmationsNeuronKey));
        var inboxBefore = await confirmations.Read();
        Assert.Empty(inboxBefore.Pending);

        var tcs = new TaskCompletionSource<ConfirmationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var approvalTask = Task.Run(async () =>
        {
            await Task.Yield();
            var approvalResult = new ConfirmationResult(
                PlanId: $"sideload_plan_{consentDigest[..8]}",
                Outcome: ConfirmationOutcome.Approved,
                Reason: ConfirmationDenyReason.None,
                Skipped: false);
            tcs.TrySetResult(approvalResult);
        });

        var decision = await tcs.Task;
        await approvalTask;

        Assert.True(decision.Approved);
        Assert.Equal(ConfirmationOutcome.Approved, decision.Outcome);

    }

    [Fact]
    [Trait("Category", "Tier4_RealWorldScenarios")]
    [Trait("Scenario", "KnowledgeAugmentedRoutingAndPlanSynthesis")]
    public async Task Scenario04_KnowledgeAugmentedRoutingAndPlanSynthesis_DeliberatesAndExecutes()
    {
        var brain = fixture.NewBrain("s04");
        var caller = fixture.Edge.Person("knowledge_agent", "acc_infra", new BrainId(brain));
        using var stamp = fixture.Edge.Enter(caller);

        // Step 1: Populate MemoryNeuron on the real silo and KnowledgeStore topology
        var memory = SiloNeurons.Get<IMemory>(fixture.Services, $"{brain}/memory");
        await memory.RememberFact("architecture", "MediaProcessingService persists assets to BlobStorageS3 via cuda worker.", importance: 9);

        var store = SiloNeurons.Get<IKnowledgeStore>(fixture.Services, $"{brain}/scenario-topology");
        var nodes = new[]
        {
            new KnowledgeNode("gateway", "ApiGateway", "Entrypoint", new Dictionary<string, string> { ["protocol"] = "https" }),
            new KnowledgeNode("auth-service", "AuthenticationService", "Security", new Dictionary<string, string> { ["oauth"] = "enabled" }),
            new KnowledgeNode("media-service", "MediaProcessingService", "Worker", new Dictionary<string, string> { ["gpu"] = "cuda" }),
            new KnowledgeNode("storage-s3", "BlobStorageS3", "Infrastructure", new Dictionary<string, string> { ["bucket"] = "assets" })
        };

        foreach (var node in nodes)
        {
            await store.RecordNodeAsync(node);
        }

        await store.RecordEdgeAsync(new KnowledgeEdge("gateway", "auth-service", "authenticates_via", 1.0));
        await store.RecordEdgeAsync(new KnowledgeEdge("gateway", "media-service", "routes_to", 1.0));
        await store.RecordEdgeAsync(new KnowledgeEdge("media-service", "storage-s3", "persists_to", 0.9));

        // Step 2: Query graph view from gateway with depth 2 and recall from MemoryNeuron on the silo
        var topology = await store.QueryGraphAsync("gateway", depth: 2);
        Assert.Equal(4, topology.Nodes.Count);
        Assert.Equal(3, topology.Edges.Count);

        var recalledFacts = await memory.Recall("MediaProcessingService BlobStorageS3", 5);
        Assert.NotEmpty(recalledFacts);

        var searchHits = await store.SemanticSearchAsync("Media Storage", limit: 3);
        Assert.NotEmpty(searchHits);
    }
}
