using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Confirmation;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.UI;
using DigitalBrain.UI.Controls;
using IntoChat.CreativeStudio;
using IntoChat.Markdraw;
using IntoChat.Markdraw.Screens;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.Playwright;
using IntoChat.SoftwareEngineering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace IntoChat.OS.Tests.Browser;

/// <summary>
/// Adversarial User-Simulation and UI/UX Polish Browser + MCP Gauntlet running against a live ASP.NET Core Kernel,
/// Orleans Silo, compiled Flutter Web Shell, headless Chromium Playwright, and live <c>/mcp</c> + <c>/mcp/owner-person</c> endpoints.
/// </summary>
[Collection(nameof(Item350WebShellCollection))]
public sealed class FirstReleaseAdversarialGauntletFacts(Item350WebShellFixture host)
{
    private const int ViewportWidth = 1440;
    private const int ViewportHeight = 900;

    [Fact]
    public async Task Journey1_ConversationalSelfProgramming_LiveWebhook_And_WholeBrainInLightAndDarkThemes()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId(host.Scope);
        const string repoSlug = "intochat/adversarial";
        const int issueNumber = 404;
        const string issueTitle = "Stream pipeline backpressure spike";
        const string scriptId = "gh-arch-prereview";
        const string expectedComment = "Architectural pre-review: verified backpressure bounds on #404 (Stream pipeline backpressure spike).";

        host.GitHub.Repository(repoSlug, repositoryId: 40_404, installationId: 9_404);
        host.GitHub.Issue(repoSlug, issueNumber, issueTitle, "Observed queue growth under burst load.");

        var issueKey = GitHubIssueKey.Of(repoSlug, issueNumber);
        using (host.StampOwner())
        {
            var connection = SiloNeurons.Get<IConnection>(host.Services, new NeuronId(brainId, "github", GitHubTwinSupport.DefaultConnectionKey));
            var patPayload = JsonSerializer.Serialize(new { token = "ghp_adversarial_test_token_0123456789", repo = repoSlug });
            var connected = await connection.Connect("pat", patPayload);
            Assert.Equal(ConnectionStatus.Connected, connected.Status);
        }

        var now = DateTimeOffset.UtcNow;
        var seededSnapshot = new GitHubIssueState
        {
            RepositoryId = 40_404,
            Repository = repoSlug,
            Number = issueNumber,
            Title = issueTitle,
            Body = "Observed queue growth under burst load.",
            FencedBody = GitHubIssueState.FenceUntrustedBody(repoSlug, 40_404, issueNumber, "reporter", issueTitle, "Observed queue growth under burst load."),
            Url = $"https://github.com/{repoSlug}/issues/{issueNumber}",
            IsOpen = true,
            Author = "reporter",
            CreatedAt = now,
            UpdatedAt = now,
            ObservedAt = now,
            Revision = "rev-404",
        };

        var edge = host.Services.GetRequiredService<EdgeAuthority>();
        using (edge.Enter(edge.Module("github", brainId)))
        {
            await SiloNeurons.Get<IGitHubIssueSync>(host.Services, new NeuronId(brainId, "github.issue", issueKey))
                .ApplyInbound(seededSnapshot, eventId: null, action: "seeded", actor: "reporter", comment: null, addedLabels: null, removedLabel: null, ct: ct);
        }

        const string featureSpec = """
            Feature: GitHub Issue Architectural Pre-Review
              Automatically post an architectural pre-review comment when a GitHub issue opens.

              Scenario: Post architectural pre-review on opened GitHub issue
                Given a clean DigitalBrain TestOS
                And GitHub issue "intochat/adversarial#404" exists
                When GitHub issue "intochat/adversarial#404" is opened with event "evt-arch-404"
                Then signal "github.issue.opened" is journaled
                And signal "github.issue.commented" is journaled
                And GitHub issue "intochat/adversarial#404" has 1 comment containing "Pre-review"
                And capability "github.issue" is scoped
                And script subscribes to "github.issue.opened"
            """;

        const string behaviorScript = """
            using IntoChat.OS.Modules.Microsoft.GitHub;
            using IntoChat.OS.Modules.Microsoft.GitHub.Signals;

            await foreach (var ev in Brain.On<GitHubIssueOpened>(ct: ct))
            {
                var opened = ev.Signal;
                var issue = Brain.Get<IGitHubIssue>(GitHubIssueKey.Of(opened.Repository, opened.Number));
                await issue.Comment($"Architectural pre-review: verified backpressure bounds on #{opened.Number} ({opened.Title}).", ct);
            }
            """;

        await using var context = await host.NewBrowserContextAsync(ViewportWidth, ViewportHeight, ct);
        var page = await context.NewPageAsync();
        var errors = TrackBrowserErrors(page);

        try
        {
            // 1. Open Creator v2 workbench in Chromium and create + author the GitHubIssueOpened behavior + .feature spec.
            await page.GotoAsync(host.ShellFor("apps/creator/view"), new() { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(ct);
            await WaitForSemanticsHostAsync(page, ct);
            await WaitForSemanticsTextContainsAsync(page, "Behaviors & Experiences", ct);

            using (var kernel = host.CreateKernelClient())
            {
                await PostActAsync(kernel, host.Scope, "creator", ".", "creator.new-behavior", new { scriptId, experienceId = "arch-review" }, ct);
                await PostActAsync(kernel, host.Scope, "creator", ".", "creator.toggle-script-editor", new { show = true }, ct);
                await PostActAsync(kernel, host.Scope, "creator", ".", "creator.edit-behavior-feature", new { scriptId, value = featureSpec }, ct);
                await PostActAsync(kernel, host.Scope, "creator", ".", "creator.edit-behavior-script", new { scriptId, value = behaviorScript }, ct);
            }

            await WaitForSemanticsTextContainsAsync(page, scriptId, ct);
            await WaitForSemanticsTextContainsAsync(page, "AST Valid", ct);
            await WaitForSemanticsTextContainsAsync(page, "github.issue", ct);
            await WaitForSemanticsTextContainsAsync(page, "github.issue.opened", ct);

            // 2. Click "Run Scenarios" in Chromium and verify deterministic TestOS verification passes in the rendered UI.
            await page.ClickButtonAsync("behavior-run-scenarios", ct);
            await WaitForSemanticsTextContainsAsync(page, "All Scenarios Passed", ct);
            await WaitForSemanticsTextContainsAsync(page, "1/1 Passed", ct);

            // 3. Hot-mount the behavior into IBehaviorHost via the Creator UI button (owner surface -> approved SHA-256).
            await page.ClickButtonAsync("behavior-hot-mount", ct);
            await WaitForSemanticsTextContainsAsync(page, "Mounted ·", ct);
            await WaitForSemanticsTextContainsAsync(page, "Live Mounted", ct);

            using (host.StampOwner())
            {
                var behaviorHost = SiloNeurons.Get<IBehaviorHost>(host.Services, new NeuronId(brainId, "behavior.host", IBehaviorHost.DefaultKey));
                var mounted = await behaviorHost.ListMounted(ct);
                var active = Assert.Single(mounted, m => string.Equals(m.ScriptId, scriptId, StringComparison.Ordinal));
                Assert.True(active.Status is BehaviorMountStatus.Running or BehaviorMountStatus.Mounted, $"Unexpected status {active.Status} ({active.LastError})");
            }

            // 4. Emit a live GitHubIssueOpened webhook signal on the Brain and verify IGitHubIssue.State() records the comment!
            using (edge.Enter(edge.Module("github", brainId)))
            {
                await SiloNeurons.Get<IGitHubIssueSync>(host.Services, new NeuronId(brainId, "github.issue", issueKey))
                    .ApplyInbound(
                        seededSnapshot,
                        eventId: $"evt-live-{Guid.NewGuid():N}"[..16],
                        action: "opened",
                        actor: "reporter",
                        comment: null,
                        addedLabels: null,
                        removedLabel: null,
                        ct: ct);
            }

            await WaitForIssueCommentAsync(brainId, issueKey, expectedComment, ct);

            // 5. Verify full Aspire /apps/connect root boot (including reconnect over existing shipped desktop) and toggle into 3D Whole-Brain Observatory mode in BOTH Light and Dark themes!
            using (var connectClient = host.CreateKernelClient())
            {
                using var firstConnect = await connectClient.PostAsync($"/brains/{Uri.EscapeDataString(host.Scope)}/apps/connect", content: null, ct);
                Assert.Equal(HttpStatusCode.OK, firstConnect.StatusCode);
                var firstJson = JsonDocument.Parse(await firstConnect.Content.ReadAsStringAsync(ct));
                Assert.Equal($"{host.Scope}/apps/desktop/view", firstJson.RootElement.GetProperty("root").GetProperty("name").GetString());

                using var reconnect = await connectClient.PostAsync($"/brains/{Uri.EscapeDataString(host.Scope)}/apps/connect", content: null, ct);
                Assert.Equal(HttpStatusCode.OK, reconnect.StatusCode);
                var reconnectJson = JsonDocument.Parse(await reconnect.Content.ReadAsStringAsync(ct));
                Assert.Equal($"{host.Scope}/apps/desktop/view", reconnectJson.RootElement.GetProperty("root").GetProperty("name").GetString());
            }

            await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }).WaitAsync(ct);
            await page.GotoAsync(host.ShellFor("apps/desktop/view"), new() { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(ct);
            await WaitForSemanticsHostAsync(page, ct);

            var brainBtn = page.GetByRole(AriaRole.Button, new() { Name = "Brain", Exact = true }).First;
            await brainBtn.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 30_000 }).WaitAsync(ct);
            await brainBtn.ClickAsync(new() { Force = true, Timeout = 15_000 }).WaitAsync(ct);

            // Verify WholeBrainScene HUD & live timeline scrubber render in Light theme with live nodes/edges telemetry.
            await WaitForSemanticsTextContainsAsync(page, "NODES", ct);
            await WaitForSemanticsTextContainsAsync(page, "EDGES", ct);
            await WaitForSemanticsTextContainsAsync(page, "LIVE", ct);
            await WaitForSemanticsTextContainsAsync(page, "Light", ct);

            // Toggle to Dark theme directly on the 3D Whole-Brain toolbar and verify Dark theme renders with 0 shader/console errors!
            var lightToggleBtn = page.GetByRole(AriaRole.Button, new() { Name = "Light", Exact = true }).First;
            await lightToggleBtn.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 15_000 }).WaitAsync(ct);
            await lightToggleBtn.ClickAsync(new() { Force = true, Timeout = 15_000 }).WaitAsync(ct);

            await WaitForSemanticsTextContainsAsync(page, "Dark", ct);
            await WaitForSemanticsTextContainsAsync(page, "NODES", ct);
            await WaitForSemanticsTextContainsAsync(page, "LIVE", ct);

            // Toggle back to Light theme to verify round-trip theme resilience.
            var darkToggleBtn = page.GetByRole(AriaRole.Button, new() { Name = "Dark", Exact = true }).First;
            await darkToggleBtn.ClickAsync(new() { Force = true, Timeout = 15_000 }).WaitAsync(ct);
            await WaitForSemanticsTextContainsAsync(page, "Light", ct);
        }
        catch (Exception ex)
        {
            throw await BuildDiagnosticFailureAsync("Journey 1 (Creator v2 Live Webhook & Whole-Brain Light/Dark)", page, errors, ex, ct);
        }
        finally
        {
            try { await page.CloseAsync(); } catch { /* best effort */ }

            try
            {
                using (host.StampOwner())
                {
                    var behaviorHost = SiloNeurons.Get<IBehaviorHost>(host.Services, new NeuronId(brainId, "behavior.host", IBehaviorHost.DefaultKey));
                    _ = await behaviorHost.Unmount(scriptId, ct);
                }
            }
            catch
            {
                // Best-effort unmount cleanup.
            }
        }

        Assert.True(errors.Count == 0, string.Join("\n", errors));
    }

    [Fact]
    public async Task Journey2_StandingPreferences_And_SettingsMemoryFullCrud()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId(host.Scope);
        const string initialPreference = "Always use .NET 11 and NuGet preview";
        const string editedPreference = "Always use .NET 11 and NuGet preview with Central Package Management";

        await using var context = await host.NewBrowserContextAsync(ViewportWidth, ViewportHeight, ct);
        var page = await context.NewPageAsync();
        var errors = TrackBrowserErrors(page);

        try
        {
            // 1. Teach @Ino the standing preference via chat signal (`ino.send`).
            using (var kernel = host.CreateKernelClient())
            {
                await PostActAsync(kernel, host.Scope, "ino", ".", "ino.switch-conversation", new { conversationId = "main" }, ct);
                await PostActAsync(kernel, host.Scope, "ino", ".", "ino.send", new { message = initialPreference }, ct);
            }

            var taughtRule = await WaitForMemoryRuleAsync(brainId, initialPreference, ct);

            // 2. Navigate Settings -> Memory (`section: "memory"`) and open in Chromium.
            using (var kernel = host.CreateKernelClient())
            {
                await PostActAsync(kernel, host.Scope, "settings", ".", "settings.navigate", new { section = "memory" }, ct);
            }

            await page.GotoAsync(host.ShellFor("apps/settings/view"), new() { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(ct);
            await WaitForSemanticsHostAsync(page, ct);

            await WaitForSemanticsTextContainsAsync(page, "Ino's memory", ct);
            await WaitForSemanticsTextContainsAsync(page, initialPreference, ct);

            // 3. Exercise Edit: update the standing rule via settings.memory-save-rule (replaceId) and verify the UI updates cleanly!
            using (var kernel = host.CreateKernelClient())
            {
                await PostActAsync(
                    kernel,
                    host.Scope,
                    "settings",
                    ".",
                    "settings.memory-save-rule",
                    new
                    {
                        subject = taughtRule.Subject,
                        ruleText = editedPreference,
                        scope = taughtRule.Scope,
                        importance = 10,
                        replaceId = taughtRule.Id,
                    },
                    ct);
            }

            var updatedRule = await WaitForMemoryRuleAsync(brainId, editedPreference, ct);
            await page.ClickButtonAsync("memory:scope:owner-rules", ct);
            await WaitForSemanticsTextContainsAsync(page, editedPreference, ct);

            // 4. Exercise Export JSON: click "Export JSON" in Chromium and verify the JSON snapshot renders cleanly, then dismiss export preview.
            await page.ClickButtonAsync("memory:export", ct);
            await WaitForSemanticsTextContainsAsync(page, "Exported memory JSON", ct);
            await WaitForSemanticsTextContainsAsync(page, "Central Package Management", ct);
            await page.ClickButtonAsync("memory:clear-export", ct);

            // 5. Exercise Delete + Undo Delete through the rendered UI buttons and verify every transition in Flutter semantics!
            await page.ClickButtonAsync($"memory:delete:{updatedRule.Id}", ct);
            await WaitForSemanticsTextContainsAsync(page, "Memory deleted", ct);
            await WaitForSemanticsTextContainsAsync(page, "Undo delete", ct);

            var undoBtn = page.GetByRole(AriaRole.Button, new() { Name = "Undo delete" }).First;
            await undoBtn.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 15_000 }).WaitAsync(ct);
            await undoBtn.ClickAsync(new() { Force = true, Timeout = 15_000 }).WaitAsync(ct);
            await WaitForSemanticsTextContainsAsync(page, "Restored", ct);
            await WaitForSemanticsTextContainsAsync(page, editedPreference, ct);
        }
        catch (Exception ex)
        {
            throw await BuildDiagnosticFailureAsync("Journey 2 (Standing Preferences & Settings > Memory CRUD)", page, errors, ex, ct);
        }
        finally
        {
            try { await page.CloseAsync(); } catch { /* best effort */ }
        }

        Assert.True(errors.Count == 0, string.Join("\n", errors));
    }

    [Fact]
    public async Task Journey3_MarketplaceCreativeStudioInstall_And_MarkdrawHumanAgentCoDrawingZeroClobberedMoves()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId(host.Scope);

        // 1. Verify fresh desktop dock has 0 individual ArtCraft studio icons.
        using (var kernel = host.CreateKernelClient())
        {
            var desktopJson = await kernel.GetStringAsync($"/brains/{host.Scope}/apps/desktop/view", ct);
            foreach (var craft in new[] { "dock-photocraft", "dock-vectorcraft", "dock-filmcraft", "dock-artcraft" })
            {
                Assert.DoesNotContain($"\"{craft}\"", desktopJson, StringComparison.OrdinalIgnoreCase);
            }
        }

        await using var context = await host.NewBrowserContextAsync(ViewportWidth, ViewportHeight, ct);
        var page = await context.NewPageAsync();
        var errors = TrackBrowserErrors(page);

        try
        {
            // 2. Load Marketplace in Chromium, open SHA-256 consent for into-chat/creative-studio, and confirm install.
            await page.GotoAsync(host.ShellFor("apps/marketplace/view"), new() { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(ct);
            await WaitForSemanticsHostAsync(page, ct);
            await WaitForSemanticsTextContainsAsync(page, "Creative Studio", ct);

            await page.ClickButtonAsync($"marketplace:inspect-exp:{CreativeStudioExperience.Id}", ct);
            await WaitForSemanticsTextContainsAsync(page, "Bundle Manifest", ct);
            await WaitForSemanticsTextContainsAsync(page, CreativeStudioExperience.Id, ct);

            await page.ClickButtonAsync($"marketplace:install-exp:{CreativeStudioExperience.Id}", ct);
            await WaitForSemanticsTextContainsAsync(page, "Consent & SHA-256 Lock", ct);
            await WaitForSemanticsTextContainsAsync(page, "Approve & Install Experience", ct);

            await page.ClickButtonAsync("marketplace:consent-confirm-exp", ct);
            await WaitForSemanticsTextContainsAsync(page, $"Installed '{CreativeStudioExperience.Id}'", ct);

            // 3. Load Creative Studio in Chromium and verify live studio switching (ArtCraft -> VectorCraft -> PhotoCraft).
            await page.GotoAsync(host.ShellFor("apps/creative-studio/view"), new() { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(ct);
            await WaitForSemanticsHostAsync(page, ct);
            await WaitForSemanticsTextContainsAsync(page, "Creative Studio · ArtCraft", ct);

            await page.ClickButtonAsync("studio-vectorcraft", ct);
            await WaitForSemanticsTextContainsAsync(page, "Creative Studio · VectorCraft", ct);

            await page.ClickButtonAsync("studio-photocraft", ct);
            await WaitForSemanticsTextContainsAsync(page, "Creative Studio · PhotoCraft", ct);

            // 4. Load Markdraw in Chromium, open an architecture diagram, move a node as the human user, then co-draw as the agent!
            const string docPath = "/work/adversarial-codraw.markdraw";
            using (var kernel = host.CreateKernelClient())
            {
                await PostActAsync(kernel, host.Scope, "markdraw", ".", "markdraw.open", new { document = docPath, template = "architecture" }, ct);
            }

            await page.GotoAsync(host.ShellFor("apps/markdraw/view"), new() { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(ct);
            await WaitForSemanticsHostAsync(page, ct);
            await WaitForSemanticsTextContainsAsync(page, "adversarial-codraw.markdraw", ct);
            await WaitForSemanticsTextContainsAsync(page, "80,110 (220x80)", ct);

            // Human user moves "ino-agent" to custom coordinates on the live canvas!
            var nodeSem = page.Locator("[flt-semantics-identifier=\"canvas-node:ino-agent\"]").First;
            await nodeSem.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 }).WaitAsync(ct);
            var box = await nodeSem.BoundingBoxAsync().WaitAsync(ct);
            if (box is { Width: > 20, Height: > 20 })
            {
                var startX = box.X + (box.Width / 2f);
                var startY = box.Y + (box.Height / 2f);
                await page.Mouse.MoveAsync(startX, startY).WaitAsync(ct);
                await page.Mouse.DownAsync().WaitAsync(ct);
                await page.Mouse.MoveAsync(startX + 115f, startY + 55f, new() { Steps = 8 }).WaitAsync(ct);
                await page.Mouse.UpAsync().WaitAsync(ct);
            }
            else
            {
                using var kernel = host.CreateKernelClient();
                await PostActAsync(
                    kernel,
                    host.Scope,
                    "markdraw",
                    MarkdrawApp.CanvasChildKey,
                    "control.updateElement",
                    new { id = "ino-agent", x = 195d, y = 165d },
                    ct);
            }

            // Wait for MarkdrawApp to reconcile the human's moved coordinates on ino-agent (no longer at 80,110!).
            var humanCoords = await WaitForMarkdrawElementMovedAsync(brainId, "ino-agent", originalX: 80, originalY: 110, ct);
            await WaitForSemanticsTextContainsAsync(page, $"{humanCoords.X},{humanCoords.Y} (220x80)", ct);

            // Agent applies a co-drawing addition via markdraw.patch-elements!
            const string agentPatchDsl =
                "rect \"OTel Span Collector\" id=otel-collector at 660,280 size 220x80 fill=#064e3b color=#10b981 rounded=12\n" +
                "arrow ino-agent -> otel-collector \"OTLP Stream\" color=#34d399";
            using (var kernel = host.CreateKernelClient())
            {
                await PostActAsync(
                    kernel,
                    host.Scope,
                    "markdraw",
                    ".",
                    "markdraw.patch-elements",
                    new { document = docPath, addOrUpdateDsl = agentPatchDsl },
                    ct);
            }

            // Verify BOTH the human's custom node coordinates AND the agent's newly added node/arrow coexist (0 clobbered moves)!
            await WaitForSemanticsTextContainsAsync(page, "OTel Span Collector", ct);
            await WaitForSemanticsTextContainsAsync(page, "OTLP Stream", ct);
            await WaitForSemanticsTextContainsAsync(page, $"{humanCoords.X},{humanCoords.Y} (220x80)", ct);

            using (host.StampOwner())
            {
                var markdrawScreen = SiloNeurons.Get<IScreen>(host.Services, new NeuronId(brainId, "app.markdraw", "default"));
                var canvasPublished = await markdrawScreen.ReadChild(MarkdrawApp.CanvasChildKey);
                Assert.NotNull(canvasPublished);
                var parsedView = canvasPublished.View.Deserialize<View>(RuntimeProtocol.OptionsFor(typeof(View)));
                var canvasView = Assert.IsType<CanvasView>(parsedView?.Root);
                var movedNode = Assert.Single(canvasView.Elements, e => e.Id == "ino-agent");
                Assert.Equal(humanCoords.X, (int)Math.Round(movedNode.X));
                Assert.Equal(humanCoords.Y, (int)Math.Round(movedNode.Y));
                Assert.Contains(canvasView.Elements, e => e.Id == "otel-collector" && e.Label == "OTel Span Collector");
                Assert.Contains(canvasView.Edges, e => e.FromNodeId == "ino-agent" && e.ToNodeId == "otel-collector");
            }
        }
        catch (Exception ex)
        {
            throw await BuildDiagnosticFailureAsync("Journey 3 (Marketplace Creative Studio & Markdraw Co-Drawing)", page, errors, ex, ct);
        }
        finally
        {
            try { await page.CloseAsync(); } catch { /* best effort */ }
        }

        Assert.True(errors.Count == 0, string.Join("\n", errors));
    }

    [Fact]
    public async Task Journey4_FriendHandleHandshake_E2eeDmExperienceShare_SweInstall_And_PublicProfile()
    {
        var ct = TestContext.Current.CancellationToken;
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var aliceHandle = $"alice-{suffix}";
        var bobHandle = $"bob-{suffix}";
        const string password = "Adversarial-Password-2026!";
        const string privateAliceSecret = "ALICE-PRIVATE-MEMORY-CANARY-NEVER-PUBLIC";

        // 1. Provision User A (@alice-*) and User B (@bob-*) via real /identity/register and claim public handles!
        var (aliceClient, aliceAccountId, aliceBrainId) = await RegisterUserClientAsync(aliceHandle, "Alice Architect", password, ct);
        var (bobClient, bobAccountId, bobBrainId) = await RegisterUserClientAsync(bobHandle, "Bob Builder", password, ct);
        using var _aliceDispose = aliceClient;
        using var _bobDispose = bobClient;

        host.RegisterBrainOwner(aliceBrainId, aliceAccountId);
        host.RegisterBrainOwner(bobBrainId, bobAccountId);

        using (host.StampPerson(aliceHandle, aliceAccountId, aliceBrainId))
        {
            var aliceProfile = SiloNeurons.Get<IProfile>(host.Services, new NeuronId(new BrainId(aliceBrainId), "os.profile", "profile"));
            await aliceProfile.UpdateProfile(aliceHandle, "Alice Architect", "Distributed systems & DigitalBrain Experiences.", []);

            var aliceMemory = SiloNeurons.Get<IMemory>(host.Services, new NeuronId(new BrainId(aliceBrainId), "ai.memory", IMemory.DefaultKey));
            _ = await aliceMemory.RememberRule("private-canary", privateAliceSecret);
        }

        using (host.StampPerson(bobHandle, bobAccountId, bobBrainId))
        {
            var bobProfile = SiloNeurons.Get<IProfile>(host.Services, new NeuronId(new BrainId(bobBrainId), "os.profile", "profile"));
            await bobProfile.UpdateProfile(bobHandle, "Bob Builder", "Platform engineer.", []);
        }

        // Also publish an Experience under Alice's handle so GET /@alice-* showcases public metadata while leaking 0 private memory.
        await PostActAsync(
            aliceClient,
            aliceBrainId,
            "creator",
            ".",
            "creator.publish-experience",
            new
            {
                handle = $"{aliceHandle}/arch-kit",
                title = "Alice Architecture Kit",
                description = "Public architecture ruleset shared by Alice.",
                version = "1.0.0",
                scriptIds = new[] { "ino-router" },
            },
            ct);

        // 2. Friend @handle handshake: Alice -> friends.send-request(bob) -> Bob -> friends.accept-request -> Alice -> friends.share-experience.
        await PostActAsync(aliceClient, aliceBrainId, "friends", ".", "friends.send-request", new { handle = bobHandle, note = "Sharing our SWE pack!" }, ct);

        string incomingRequestId;
        using (host.StampPerson(bobHandle, bobAccountId, bobBrainId))
        {
            var bobFriends = SiloNeurons.Get<IFriends>(host.Services, FriendsDefaults.Id(bobBrainId));
            var incoming = await bobFriends.IncomingRequests();
            incomingRequestId = Assert.Single(incoming, r => string.Equals(r.FromHandle, aliceHandle, StringComparison.OrdinalIgnoreCase)).RequestId;
        }

        await PostActAsync(bobClient, bobBrainId, "friends", ".", "friends.accept-request", new { requestId = incomingRequestId }, ct);
        await PostActAsync(
            aliceClient,
            aliceBrainId,
            "friends",
            ".",
            "friends.share-experience",
            new { account = bobAccountId, experienceId = SoftwareEngineeringExperience.Id },
            ct);

        // Locate the shared E2EE DM thread in Bob's shelf before Bob clicks into it in Chromium.
        var bobDmEntryId = await WaitForSharedDmEntryAsync(bobHandle, bobAccountId, bobBrainId, ct);

        // 3. Sign into Chromium as Bob (via /identity/login cookie on Origin) and load Bob's E2EE DM in apps/ino/view!
        await using var bobContext = await host.NewBrowserContextAsync(ViewportWidth, ViewportHeight, ct);
        var loginResp = await bobContext.APIRequest.PostAsync(
            $"{host.Origin}/identity/login",
            new()
            {
                DataObject = new { principalId = bobHandle, password },
            }).WaitAsync(ct);
        Assert.Equal(200, loginResp.Status);

        var page = await bobContext.NewPageAsync();
        var errors = TrackBrowserErrors(page);

        try
        {
            await page.GotoAsync(host.CookieShellFor("apps/ino/view"), new() { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(ct);
            await WaitForSemanticsHostAsync(page, ct);
            await page.ClickButtonAsync($"session-room-{bobDmEntryId}", ct);

            // Verify "End-to-end encrypted" badge AND shared Experience card ("Not installed" + "Install Experience" CTA)!
            await WaitForSemanticsTextContainsAsync(page, "End-to-end encrypted", ct);
            await WaitForSemanticsTextContainsAsync(page, "Software Engineering", ct);
            await WaitForSemanticsTextContainsAsync(page, "Not installed", ct);
            await WaitForSemanticsTextContainsAsync(page, "Install Experience", ct);

            // 4. Follow CTA to Bob's apps/marketplace/view with SHA-256 consent sheet open, approve & install!
            var sweBundle = SoftwareEngineeringExperience.ToExperienceBundle();
            await PostActAsync(
                bobClient,
                bobBrainId,
                "marketplace",
                ".",
                "marketplace.open-experience-consent",
                new { experienceId = SoftwareEngineeringExperience.Id, expectedSha256 = sweBundle.Sha256 },
                ct);

            await page.GotoAsync(host.CookieShellFor("apps/marketplace/view"), new() { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(ct);
            await WaitForSemanticsHostAsync(page, ct);
            await WaitForSemanticsTextContainsAsync(page, "Consent & SHA-256 Lock", ct);
            await WaitForSemanticsTextContainsAsync(page, SoftwareEngineeringExperience.Id, ct);

            await page.ClickButtonAsync("marketplace:consent-confirm-exp", ct);
            await WaitForSemanticsTextContainsAsync(page, $"Installed '{SoftwareEngineeringExperience.Id}'", ct);

            // 5. Verify all 5 SWE behavior scripts are Running in Bob's IBehaviorHost!
            using (host.StampPerson(bobHandle, bobAccountId, bobBrainId))
            {
                var bobBehaviorHost = SiloNeurons.Get<IBehaviorHost>(host.Services, new NeuronId(new BrainId(bobBrainId), "behavior.host", IBehaviorHost.DefaultKey));
                var mounted = await bobBehaviorHost.ListMounted(ct);
                foreach (var expectedScript in SoftwareEngineeringExperience.Scripts)
                {
                    var match = Assert.Single(mounted, m => string.Equals(m.ScriptId, expectedScript.ScriptId, StringComparison.Ordinal));
                    Assert.Equal(BehaviorMountStatus.Running, match.Status);
                    Assert.Null(match.LastError);
                }
            }

            // 6. Reload Bob's apps/ino/view and verify InoArcSidebar renders the "Software Engineering" Experience Hub
            //    (Team Board, @architect, @scrum-master, @developer, @qa) AND the DM card now shows "Installed"!
            await page.GotoAsync(host.CookieShellFor("apps/ino/view"), new() { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(ct);
            await WaitForSemanticsHostAsync(page, ct);

            await WaitForSemanticsTextContainsAsync(page, "Software Engineering", ct);
            await WaitForSemanticsTextContainsAsync(page, "Team Board", ct);
            await WaitForSemanticsTextContainsAsync(page, "@architect", ct);
            await WaitForSemanticsTextContainsAsync(page, "@scrum-master", ct);
            await WaitForSemanticsTextContainsAsync(page, "@developer", ct);
            await WaitForSemanticsTextContainsAsync(page, "@qa", ct);
            await page.ClickButtonAsync($"session-room-{bobDmEntryId}", ct);
            await WaitForSemanticsTextContainsAsync(page, "Installed", ct);

            // 7. Hit anonymous HTTP GET /@alice-* (unauthenticated client) and verify HTTP 200 public profile with 0 private data leaked!
            using var anonClient = host.CreateKernelClient(authenticated: false);
            using var htmlResp = await anonClient.GetAsync($"/@{aliceHandle}", ct);
            Assert.Equal(HttpStatusCode.OK, htmlResp.StatusCode);
            var html = await htmlResp.Content.ReadAsStringAsync(ct);
            Assert.Contains("Alice Architect", html, StringComparison.Ordinal);
            Assert.Contains($"@{aliceHandle}", html, StringComparison.Ordinal);
            Assert.DoesNotContain(privateAliceSecret, html, StringComparison.Ordinal);
            Assert.DoesNotContain(aliceBrainId, html, StringComparison.Ordinal);

            using var jsonResp = await anonClient.GetAsync($"/@{aliceHandle}?format=json", ct);
            Assert.Equal(HttpStatusCode.OK, jsonResp.StatusCode);
            var json = await jsonResp.Content.ReadAsStringAsync(ct);
            Assert.Contains("Alice Architect", json, StringComparison.Ordinal);
            Assert.DoesNotContain(privateAliceSecret, json, StringComparison.Ordinal);
            Assert.DoesNotContain(aliceBrainId, json, StringComparison.Ordinal);
        }
        catch (Exception ex)
        {
            throw await BuildDiagnosticFailureAsync("Journey 4 (Friend @handle, E2EE DM Share, SWE Install & Public Profile)", page, errors, ex, ct);
        }

        Assert.True(errors.Count == 0, string.Join("\n", errors));
    }

    [Fact]
    public async Task McpSurfaceSmoke_AgentMcpAndOwnerPersonMcp_ExecuteCleanlyOverHttpJsonRpc()
    {
        var ct = TestContext.Current.CancellationToken;
        using var kernel = host.CreateKernelClient();

        // 1. Initialize & verify /mcp tools/list (must expose screen_* and neurons_*, and NEVER confirmations_*).
        using var initResp = await SendMcpJsonRpcAsync(
            kernel,
            "/mcp",
            id: 1,
            method: "initialize",
            @params: new
            {
                protocolVersion = "2025-03-26",
                capabilities = new { },
                clientInfo = new { name = "adversarial-gauntlet", version = "1.0.0" },
            },
            ct);
        Assert.Equal(HttpStatusCode.OK, initResp.StatusCode);

        var toolsJson = await CallMcpMethodTextAsync(kernel, "/mcp", id: 2, method: "tools/list", @params: new { }, ct);
        Assert.Contains("\"screen_list\"", toolsJson, StringComparison.Ordinal);
        Assert.Contains("\"screen_read\"", toolsJson, StringComparison.Ordinal);
        Assert.Contains("\"screen_act\"", toolsJson, StringComparison.Ordinal);
        Assert.Contains("\"neurons_list\"", toolsJson, StringComparison.Ordinal);
        Assert.Contains("\"neurons_call\"", toolsJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"confirmations_list\"", toolsJson, StringComparison.Ordinal);

        // 2. Exercise screen_list, screen_read, and screen_act on /mcp.
        var screenListText = await CallMcpToolTextAsync(kernel, "/mcp", id: 3, "screen_list", new { }, ct);
        Assert.Contains("settings", screenListText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("marketplace", screenListText, StringComparison.OrdinalIgnoreCase);

        var screenReadText = await CallMcpToolTextAsync(kernel, "/mcp", id: 4, "screen_read", new { appId = "marketplace" }, ct);
        Assert.Contains("Marketplace", screenReadText, StringComparison.Ordinal);

        var screenActText = await CallMcpToolTextAsync(
            kernel,
            "/mcp",
            id: 5,
            "screen_act",
            new { appId = "marketplace", key = "marketplace:tab:experiences" },
            ct);
        Assert.Contains("Experiences", screenActText, StringComparison.Ordinal);

        // 3. Exercise neurons_list and neurons_call on /mcp.
        var neuronsListText = await CallMcpToolTextAsync(kernel, "/mcp", id: 6, "neurons_list", new { }, ct);
        Assert.False(string.IsNullOrWhiteSpace(neuronsListText));

        var neuronsCallText = await CallMcpToolTextAsync(
            kernel,
            "/mcp",
            id: 7,
            "neurons_call",
            new
            {
                contract = typeof(IMemory).FullName!,
                key = $"{host.Scope}/{IMemory.DefaultKey}",
                method = nameof(IMemory.ListRules),
                arguments = "{}",
            },
            ct);
        Assert.StartsWith("[", neuronsCallText.Trim(), StringComparison.Ordinal);

        // 4. Exercise confirmations_list on /mcp/owner-person over direct loopback HTTP JSON-RPC!
        var ownerToolsJson = await CallMcpMethodTextAsync(kernel, "/mcp/owner-person", id: 8, method: "tools/list", @params: new { }, ct);
        Assert.Contains("\"confirmations_list\"", ownerToolsJson, StringComparison.Ordinal);
        Assert.Contains("\"confirmations_decide\"", ownerToolsJson, StringComparison.Ordinal);

        var confirmationsText = await CallMcpToolTextAsync(kernel, "/mcp/owner-person", id: 9, "confirmations_list", new { }, ct);
        Assert.Contains("pending", confirmationsText, StringComparison.OrdinalIgnoreCase);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────────────────────

    private async Task<(HttpClient Client, string AccountId, string BrainId)> RegisterUserClientAsync(
        string handle,
        string displayName,
        string password,
        CancellationToken ct)
    {
        var handler = new HttpClientHandler { UseCookies = true, CookieContainer = new CookieContainer() };
        var client = new HttpClient(handler) { BaseAddress = new Uri(host.KernelOrigin) };

        using var resp = await client.PostAsJsonAsync(
            "/identity/register",
            new { principalId = handle, password, displayName },
            ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        Assert.True(resp.IsSuccessStatusCode, $"Failed to register '{handle}': {(int)resp.StatusCode} — {body}");

        using var doc = JsonDocument.Parse(body);
        var accountId = doc.RootElement.GetProperty("accountId").GetString()!;
        var brainId = doc.RootElement.GetProperty("brainId").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(accountId));
        Assert.False(string.IsNullOrWhiteSpace(brainId));
        return (client, accountId, brainId);
    }

    private async Task<string> WaitForSharedDmEntryAsync(string principalId, string accountId, string brainId, CancellationToken ct)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(15))
        {
            using (host.StampPerson(principalId, accountId, brainId))
            {
                var threads = SiloNeurons.Get<IThreadDirectory>(host.Services, new NeuronId(new BrainId(brainId), Threads.Type, IThreadDirectory.DefaultKey));
                var shelf = await threads.Shelf();
                var dm = shelf.Entries.FirstOrDefault(static e => e.Kind == ThreadKind.DirectPerson && e.TrustPosture == ThreadTrustPosture.CrossBrainShared);
                if (dm is not null)
                {
                    return dm.Id;
                }
            }

            await Task.Delay(75, ct);
        }

        throw new Xunit.Sdk.XunitException($"Timed out waiting for shared DirectPerson DM entry in brain '{brainId}'.");
    }

    private async Task WaitForIssueCommentAsync(BrainId brainId, string issueKey, string expectedFragment, CancellationToken ct)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(15))
        {
            using (host.StampOwner())
            {
                var issue = SiloNeurons.Get<IGitHubIssue>(host.Services, new NeuronId(brainId, "github.issue", issueKey));
                var state = await issue.State(ct);
                if (state.Comments.Any(c => c.Body.Contains(expectedFragment, StringComparison.Ordinal)))
                {
                    return;
                }
            }

            await Task.Delay(75, ct);
        }

        using (host.StampOwner())
        {
            var finalState = await SiloNeurons.Get<IGitHubIssue>(host.Services, new NeuronId(brainId, "github.issue", issueKey)).State(ct);
            Assert.Contains(finalState.Comments, c => c.Body.Contains(expectedFragment, StringComparison.Ordinal));
        }
    }

    private async Task<MemoryNote> WaitForMemoryRuleAsync(BrainId brainId, string expectedBody, CancellationToken ct)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(15))
        {
            using (host.StampOwner())
            {
                var memory = SiloNeurons.Get<IMemory>(host.Services, new NeuronId(brainId, "ai.memory", IMemory.DefaultKey));
                var rules = await memory.ListRules(ct: ct);
                if (rules.FirstOrDefault(r => r.Body.Contains(expectedBody, StringComparison.OrdinalIgnoreCase)) is { } match)
                {
                    return match;
                }
            }

            await Task.Delay(75, ct);
        }

        throw new Xunit.Sdk.XunitException($"Timed out waiting for standing rule '{expectedBody}' in IMemory.");
    }

    private async Task<(int X, int Y)> WaitForMarkdrawElementMovedAsync(
        BrainId brainId,
        string elementId,
        int originalX,
        int originalY,
        CancellationToken ct)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(15))
        {
            using (host.StampOwner())
            {
                var markdrawScreen = SiloNeurons.Get<IScreen>(host.Services, new NeuronId(brainId, "app.markdraw", "default"));
                if (await markdrawScreen.ReadChild(MarkdrawApp.CanvasChildKey) is { } canvasPublished
                    && canvasPublished.View.Deserialize<View>(RuntimeProtocol.OptionsFor(typeof(View)))?.Root is CanvasView canvasView
                    && canvasView.Elements.FirstOrDefault(e => e.Id == elementId) is { } el)
                {
                    var x = (int)Math.Round(el.X);
                    var y = (int)Math.Round(el.Y);
                    if (x != originalX || y != originalY)
                    {
                        return (x, y);
                    }
                }
            }

            await Task.Delay(75, ct);
        }

        throw new Xunit.Sdk.XunitException($"Timed out waiting for canvas element '{elementId}' to move from ({originalX},{originalY}).");
    }

    private static async Task PostActAsync(
        HttpClient client,
        string scope,
        string appName,
        string target,
        string signal,
        object args,
        CancellationToken ct)
    {
        using var response = await client.PostAsJsonAsync(
            $"/brains/{scope}/act",
            new
            {
                neuron = $"{scope}/apps/{appName}",
                target,
                signal,
                args,
            },
            ct);

        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync(ct);
        Assert.Fail($"{signal} on {scope}/apps/{appName} ({target}) failed: {(int)response.StatusCode} — {body}");
    }

    private static async Task<HttpResponseMessage> SendMcpJsonRpcAsync(
        HttpClient client,
        string path,
        int id,
        string method,
        object @params,
        CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id,
            method,
            @params,
        });
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        return await client.SendAsync(request, ct);
    }

    private static async Task<string> CallMcpMethodTextAsync(
        HttpClient client,
        string path,
        int id,
        string method,
        object @params,
        CancellationToken ct)
    {
        using var response = await SendMcpJsonRpcAsync(client, path, id, method, @params, ct);
        var raw = await response.Content.ReadAsStringAsync(ct);
        Assert.True(response.IsSuccessStatusCode, $"MCP {method} on {path} failed ({(int)response.StatusCode}): {raw}");
        return ExtractJsonRpcPayload(raw);
    }

    private static async Task<string> CallMcpToolTextAsync(
        HttpClient client,
        string path,
        int id,
        string toolName,
        object arguments,
        CancellationToken ct)
    {
        var payloadJson = await CallMcpMethodTextAsync(
            client,
            path,
            id,
            "tools/call",
            new { name = toolName, arguments },
            ct);

        using var doc = JsonDocument.Parse(payloadJson);
        Assert.False(doc.RootElement.TryGetProperty("error", out var rpcErr), $"MCP JSON-RPC error calling '{toolName}': {payloadJson}");
        var result = doc.RootElement.GetProperty("result");
        if (result.TryGetProperty("isError", out var isError) && isError.ValueKind == JsonValueKind.True)
        {
            Assert.Fail($"MCP tool '{toolName}' returned isError=true: {payloadJson}");
        }

        if (result.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array && content.GetArrayLength() > 0)
        {
            var sb = new StringBuilder();
            foreach (var item in content.EnumerateArray())
            {
                if (item.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
                {
                    sb.AppendLine(textProp.GetString());
                }
            }
            return sb.ToString();
        }

        return result.GetRawText();
    }

    private static string ExtractJsonRpcPayload(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.StartsWith('{'))
        {
            return trimmed;
        }

        // Streamable HTTP MCP transport may frame responses as SSE (`data: {...}`).
        foreach (var line in trimmed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                var candidate = line["data:".Length..].Trim();
                if (candidate.StartsWith('{'))
                {
                    return candidate;
                }
            }
        }

        return trimmed;
    }

    private static Task WaitForSemanticsHostAsync(IPage page, CancellationToken ct)
        => page.Locator("flt-semantics-host").First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60_000 }).WaitAsync(ct);

    private static List<string> TrackBrowserErrors(IPage page)
    {
        var errors = new List<string>();
        page.Response += (_, response) =>
        {
            if (response.Status >= 400)
            {
                errors.Add($"HTTP {response.Status} {new Uri(response.Url).PathAndQuery}");
            }
        };
        page.PageError += (_, error) => errors.Add($"pageerror: {error}");
        page.Console += (_, msg) =>
        {
            if (string.Equals(msg.Type, "error", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"console.error: {msg.Text}");
            }
        };
        return errors;
    }

    private static async Task<string> ReadAllSemanticsTextAsync(IPage page, CancellationToken ct)
        => await page.EvaluateAsync<string>(
            """
            () => {
                const host = document.querySelector('flt-semantics-host');
                if (!host) return '';
                const parts = [];
                if (host.innerText) parts.push(host.innerText);
                for (const el of host.querySelectorAll('[aria-label]')) {
                    const label = el.getAttribute('aria-label');
                    if (label) parts.push(label);
                }
                return parts.join('\n');
            }
            """).WaitAsync(ct);

    private static async Task WaitForSemanticsTextContainsAsync(IPage page, string expectedSubstring, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(45);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var text = await ReadAllSemanticsTextAsync(page, ct);
            if (text.Contains(expectedSubstring, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            await page.WaitForTimeoutAsync(150).WaitAsync(ct);
        }

        var finalText = await ReadAllSemanticsTextAsync(page, ct);
        Assert.Contains(expectedSubstring, finalText, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<Xunit.Sdk.XunitException> BuildDiagnosticFailureAsync(
        string journeyName,
        IPage page,
        List<string> errors,
        Exception ex,
        CancellationToken ct)
    {
        var visible = string.Empty;
        string[] ids = [];
        try
        {
            visible = await ReadAllSemanticsTextAsync(page, ct);
            ids = [.. await page.ReadSemanticsIdentifiersAsync(ct)];
        }
        catch
        {
            // Best-effort diagnostics when browser is closing.
        }

        return new Xunit.Sdk.XunitException(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{journeyName} failed: {ex.Message}\nBrowser errors: [{string.Join(", ", errors)}]\nIdentifiers: [{string.Join(", ", ids.Take(100))}]\nVisible text:\n{visible[..Math.Min(2500, visible.Length)]}"),
            ex);
    }
}
