using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Flutter.Workspace;
using IntoChat.OS.UI;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace IntoChat.OS.Tests.Unit.UI;

[Signal("test.phase3.retry")]
public sealed record Phase3RetrySignal : Signal;

[Signal("test.phase3.seal")]
public sealed record Phase3SealSignal : Signal;

public sealed class Phase3UiAndWorkspaceRegressionFacts
{
    private const string Scope = "owner";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class StubProxies(IWorkspace workspace) : INeuronProxies
    {
        public T Get<T>(NeuronId target) where T : class
        {
            if (typeof(T) == typeof(IWorkspace))
            {
                return (T)workspace;
            }
            throw new InvalidOperationException($"Unexpected neuron proxy request: {typeof(T).Name} ({target})");
        }
    }

    private sealed class StubWorkspace(Func<string, Task<WorkspaceState>> handler) : IWorkspace
    {
        public Task<WorkspaceState> Apply(WorkspaceUpdate next, string operationId, long expectedRevision) => handler("apply");
        public Task<WorkspaceState> Show(string app, string operationId, long expectedRevision) => handler("show");
        public Task<WorkspaceState> Back(string operationId, long expectedRevision) => handler("back");
        public Task<WorkspaceState> Home(string operationId, long expectedRevision) => handler("home");
        public Task<WorkspaceState> Close(string app, string operationId, long expectedRevision) => handler("close");
        public Task<WorkspaceState> OpenWindow(string appId) => handler("open");
        public Task<WorkspaceState> FocusWindow(string windowId) => handler("focus");
        public Task<WorkspaceState> CloseWindow(string target) => handler("close-win");
        public Task<WorkspaceState> SelectTab(string windowId, int tabIndex) => handler("tab");
        public Task<WorkspaceState> NewTab(string? windowId = null, string appId = "ino") => handler("newtab");
        public Task<WorkspaceState> SetPinned(string appId, bool pinned) => handler("pin");
        public Task<WorkspaceState> ToggleFavourite(string windowId) => handler("fav");
        public Task<WorkspaceState> Read() => handler("read");
    }

    private sealed class TestOsProxies(TestOS os) : INeuronProxies
    {
        public T Get<T>(NeuronId target) where T : class => os.Get<T>(target);
    }

    private static async Task<(int Status, JsonElement Body, string Raw)> InvokeCommand(
        WorkspaceCommandRequest request,
        IWorkspace workspace)
    {
        var brainId = new BrainId(Scope);
        var caller = IntoChat.OS.Tests.TestEdge.Authority.Person(Scope, Scope, brainId);
        var result = await AppUiEndpoints.ExecuteWorkspaceCommand(
            request,
            new StubProxies(workspace),
            Scope,
            Ct,
            caller);
        var status = Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode ?? StatusCodes.Status200OK;
        var value = Assert.IsAssignableFrom<IValueHttpResult>(result).Value;
        var raw = JsonSerializer.Serialize(value, AppUiEndpoints.ViewJson);
        return (status, JsonDocument.Parse(raw).RootElement, raw);
    }

    [Fact]
    public async Task ExecuteWorkspaceCommand_Retries_RevisionConflict_Up_To_Three_Times_And_Recovers()
    {
        var attempts = 0;
        var ws = new StubWorkspace(_ =>
        {
            attempts++;
            if (attempts < 3)
            {
                throw new RevisionConflictException($"Conflict #{attempts}", attempts);
            }
            return Task.FromResult(new WorkspaceState(Revision: 3, Path: [Scope], Open: [$"{Scope}/apps/ino"]));
        });

        var (status, body, raw) = await InvokeCommand(new WorkspaceCommandRequest("desktop.open", AppId: "ino"), ws);

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(3, attempts);
        Assert.Equal(3, body.GetProperty("revision").GetInt64());
        Assert.DoesNotContain("An unexpected server error occurred", raw, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("revision-exhausted", StatusCodes.Status409Conflict, "RevisionConflict")]
    [InlineData("invalid-op", StatusCodes.Status409Conflict, "InvalidWorkspaceOperation")]
    [InlineData("timeout", StatusCodes.Status503ServiceUnavailable, "TransientUnavailable")]
    public async Task ExecuteWorkspaceCommand_Maps_Conflicts_And_Timeouts_To_Structured_Json_Never_500(
        string mode,
        int expectedStatus,
        string expectedReason)
    {
        var attempts = 0;
        var ws = new StubWorkspace(_ =>
        {
            attempts++;
            throw mode switch
            {
                "revision-exhausted" => new RevisionConflictException("Revision conflict persisted.", 9),
                "invalid-op" => new InvalidOperationException("Window state rejected operation."),
                "timeout" => new TimeoutException("Workspace grain timed out."),
                _ => throw new ArgumentOutOfRangeException(nameof(mode)),
            };
        });

        var (status, body, raw) = await InvokeCommand(new WorkspaceCommandRequest("desktop.focus", WindowId: "w-1"), ws);

        Assert.Equal(expectedStatus, status);
        Assert.Equal(expectedReason, body.GetProperty("reason").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("error").GetString()));
        Assert.DoesNotContain("An unexpected server error occurred", raw, StringComparison.Ordinal);
        if (mode == "revision-exhausted")
        {
            Assert.Equal(3, attempts);
        }
        else
        {
            Assert.Equal(1, attempts);
        }
    }

    [Fact]
    public async Task WorkspaceNeuron_OpenClosePinFocus_Are_Idempotent_For_Missing_And_Stale_Targets()
    {
        await using var os = TestOS.Local().Register(typeof(FlutterModule).Assembly);
        var brainId = new BrainId(Scope);
        var caller = os.Edge.Person(Scope, Scope, brainId);
        using var _ = os.Edge.Enter(caller);
        var ws = os.Get<IWorkspace>(new NeuronId(brainId, IWorkspace.Type, IWorkspace.DefaultKey));

        // 1. OpenWindow with blank/unsafe/non-app keys does not bump revision.
        var initial = await ws.Read();
        Assert.Equal(initial.Revision, (await ws.OpenWindow("")).Revision);
        Assert.Equal(initial.Revision, (await ws.OpenWindow("   ")).Revision);
        Assert.Equal(initial.Revision, (await ws.OpenWindow("../escape")).Revision);

        // 2. Open a valid app window, then verify FocusWindow on missing/blank targets is idempotent.
        var afterOpen = await ws.OpenWindow("calculator");
        Assert.True(afterOpen.Revision > initial.Revision);
        Assert.Equal(afterOpen.Revision, (await ws.FocusWindow("")).Revision);
        Assert.Equal(afterOpen.Revision, (await ws.FocusWindow("missing-window-99")).Revision);

        // 3. SetPinned twice (pin -> pin) and (unpin -> unpin) plus blank appId are idempotent.
        var pinnedOnce = await ws.SetPinned("calculator", true);
        Assert.True(pinnedOnce.Revision > afterOpen.Revision);
        Assert.Equal(pinnedOnce.Revision, (await ws.SetPinned("calculator", true)).Revision);
        Assert.Equal(pinnedOnce.Revision, (await ws.SetPinned("   ", true)).Revision);

        var unpinnedOnce = await ws.SetPinned("calculator", false);
        Assert.True(unpinnedOnce.Revision > pinnedOnce.Revision);
        Assert.Equal(unpinnedOnce.Revision, (await ws.SetPinned("calculator", false)).Revision);

        // 4. CloseWindow for missing/stale window or out-of-range tab does not bump revision.
        Assert.Equal(unpinnedOnce.Revision, (await ws.CloseWindow("")).Revision);
        Assert.Equal(unpinnedOnce.Revision, (await ws.CloseWindow("stale-window-id")).Revision);
        Assert.Equal(unpinnedOnce.Revision, (await ws.CloseWindow("w-1/99")).Revision);

        // 5. Close the opened window twice via AppUiEndpoints: 2nd close is idempotent.
        var proxies = new TestOsProxies(os);
        var openWinId = unpinnedOnce.Windows?.FirstOrDefault(w => w.Tabs.Any(t => t.App.EndsWith("/calculator", StringComparison.Ordinal)))?.Id;
        Assert.False(string.IsNullOrWhiteSpace(openWinId));
        var close1 = await AppUiEndpoints.ExecuteWorkspaceCommand(new WorkspaceCommandRequest("desktop.close", WindowId: openWinId), proxies, Scope, Ct, caller);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(close1).StatusCode);
        var revAfterClose1 = (await ws.Read()).Revision;

        var close2 = await AppUiEndpoints.ExecuteWorkspaceCommand(new WorkspaceCommandRequest("desktop.close", WindowId: openWinId), proxies, Scope, Ct, caller);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(close2).StatusCode);
        Assert.Equal(revAfterClose1, (await ws.Read()).Revision);
    }

    [Fact]
    public void Navigation_And_TransitionContracts_Expose_HeroMorph_TransitionSpec_And_Signals()
    {
        Assert.Equal("hero-morph", ViewTransition.HeroMorph);
        Assert.True(ViewTransition.IsValid(ViewTransition.HeroMorph));
        Assert.Equal(ViewTransition.HeroMorph, ViewTransition.Normalize(" hero-morph "));

        var defaultSpec = new TransitionSpec();
        Assert.Equal(ViewTransition.FadeThrough, defaultSpec.Kind);
        Assert.Equal(220, defaultSpec.DurationMs);
        Assert.Equal("ease-out-cubic", defaultSpec.Curve);
        Assert.Null(defaultSpec.SharedElementKey);

        var morph = new WindowMorphSignal("skill-card:pdf", "w-1", "w-2", new TransitionSpec(ViewTransition.HeroMorph, 260, "spring", "skill-card:pdf"));
        Assert.Equal("os.transition.morph", WindowMorphSignal.SignalAlias);
        Assert.Equal("skill-card:pdf", morph.Spec?.SharedElementKey);

        Assert.Equal("os.nav.to", NavigateToSignal.SignalAlias);
        Assert.Equal("os.nav.back", NavigateBackSignal.SignalAlias);
        Assert.Equal("os.nav.split", OpenInSplitSignal.SignalAlias);
        Assert.Equal("os.nav.focus", FocusWindowSignal.SignalAlias);
        Assert.Equal("os.nav.deeplink", DeepLinkRequestedSignal.SignalAlias);

        var navMethods = typeof(INavigation).GetMethods().Select(m => m.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains(nameof(INavigation.NavigateToAsync), navMethods);
        Assert.Contains(nameof(INavigation.NavigateBackAsync), navMethods);
        Assert.Contains(nameof(INavigation.OpenInSplitAsync), navMethods);
        Assert.Contains(nameof(INavigation.FocusWindowAsync), navMethods);
    }

    [Fact]
    public void Kit_V2_Builders_Produce_Valid_Wire_Nodes_And_RoundTrip_Json()
    {
        var options = RuntimeProtocol.OptionsFor(typeof(Node));

        var actionRow = Kit.OverflowSafeActionRow(
            [
                Kit.PrimaryButton("Install").Key("install").ToNode(),
                Kit.Button("Inspect").Key("inspect").ToNode(),
                Kit.DangerButton("Uninstall").Key("uninstall").ToNode(),
            ],
            maxVisible: 2,
            overflowLabel: "More",
            gap: "sm",
            alignment: "start",
            automationName: "Skill actions");

        var toolbar = Kit.AdaptiveToolbar(
            "Skills",
            subtitle: "Verified capabilities",
            actions: [Kit.PrimaryButton("Install").Key("tb-install").ToNode()],
            maxVisibleActions: 2);

        var errorBoundary = Kit.ErrorBoundaryCard(
            "Could not load",
            "The component did not respond.",
            detail: "HTTP 503",
            retryLabel: "Retry",
            retryCommand: Kit.Sends(new Phase3RetrySignal()),
            automationName: "Error card");

        var codeBlock = Kit.CodeFeatureBlock(
            "skill.feature",
            "Feature: Demo\n  Scenario: Verify\n    Given ready\n    Then pass",
            language: "gherkin");

        var masteryBadge = Kit.MasteryBadge(
            "Mastered",
            passRate: 0.96,
            ece: 0.03,
            state: "mastered",
            bddPassed: 12,
            bddTotal: 12);

        var vaultPrompt = Kit.VaultCustodyPrompt(
            "Seal OpenAI key",
            "Encrypted in your personal PIN vault.",
            secretName: "OPENAI_API_KEY",
            isUnlocked: false,
            sealCommand: Kit.Sends(new Phase3SealSignal()));

        var lottie = Kit.Lottie(
            MotionAssets.InoThinking,
            width: 48,
            height: 48,
            loop: true,
            autoplay: true,
            speed: 1.0,
            fallbackIcon: Icons.Sparkles,
            automationName: "Ino thinking");

        Node[] nodes = [actionRow, toolbar, errorBoundary, codeBlock, masteryBadge, vaultPrompt, lottie];
        foreach (var node in nodes)
        {
            var json = JsonSerializer.Serialize(node, options);
            var roundTripped = JsonSerializer.Deserialize<Node>(json, options);
            Assert.NotNull(roundTripped);
            Assert.False(string.IsNullOrWhiteSpace(json));
        }

        Assert.Equal("actionRow", JsonDocument.Parse(JsonSerializer.Serialize<Node>(actionRow, options)).RootElement.GetProperty("kind").GetString());
        Assert.Equal("errorBoundary", JsonDocument.Parse(JsonSerializer.Serialize<Node>(errorBoundary, options)).RootElement.GetProperty("kind").GetString());
        Assert.Equal("codeBlock", JsonDocument.Parse(JsonSerializer.Serialize<Node>(codeBlock, options)).RootElement.GetProperty("kind").GetString());
        Assert.Equal("masteryBadge", JsonDocument.Parse(JsonSerializer.Serialize<Node>(masteryBadge, options)).RootElement.GetProperty("kind").GetString());
        Assert.Equal("lottie", JsonDocument.Parse(JsonSerializer.Serialize<Node>(lottie, options)).RootElement.GetProperty("kind").GetString());
        var vaultWire = JsonSerializer.Serialize<Node>(vaultPrompt, options);
        var roundTrippedVault = JsonSerializer.Deserialize<Node>(vaultWire, options);
        var vaultCard = Assert.IsType<Card>(roundTrippedVault);
        Assert.Equal("Seal OpenAI key", vaultCard.Title);
        Assert.Contains(
            vaultCard.Children.OfType<DigitalBrain.UI.Row>().SelectMany(r => r.Children).OfType<DigitalBrain.UI.Text>(),
            t => t.Value == "secret://••••••••");
    }
}
