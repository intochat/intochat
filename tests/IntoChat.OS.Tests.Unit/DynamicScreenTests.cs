using System.Text.Json;
using IntoChat.OS.Kernel.Mcp;
using IntoChat.OS.Modules.Flutter.Screens;
using IntoChat.OS.UI;
using Xunit;

namespace IntoChat.OS.Tests.Unit;

public sealed class DynamicScreenTests
{
    [Fact]
    public void DesignComponentCatalog_RuntimeAllowList_OnlyPermitsControlDataDisplay()
    {
        var allowed = DesignComponentCatalog.RuntimeAllowedComponents;

        Assert.NotEmpty(allowed);
        Assert.All(allowed, component =>
            Assert.True(
                component.StartsWith("Control/", StringComparison.Ordinal)
                || component.StartsWith("Data/", StringComparison.Ordinal)
                || component.StartsWith("Display/", StringComparison.Ordinal),
                $"Unexpected component in runtime allow-list: {component}"));

        Assert.True(DesignComponentCatalog.IsRuntimeComponentAllowed("Control/Button"));
        Assert.False(DesignComponentCatalog.IsRuntimeComponentAllowed("Overlay/Tooltip"));
        Assert.False(DesignComponentCatalog.IsRuntimeComponentAllowed("Custom/ArbitraryWidget"));
        Assert.False(DesignComponentCatalog.IsRuntimeComponentAllowed(null));
    }

    [Fact]
    public void DesignComponentCatalog_SemanticTokens_AllowCanonicalIcSemanticOnly()
    {
        Assert.True(DesignComponentCatalog.IsSemanticTokenAllowed("surfacePage"));
        Assert.True(DesignComponentCatalog.IsSemanticTokenAllowed("IcSemantic.accentPrimary"));
        Assert.True(DesignComponentCatalog.IsSemanticTokenAllowed("statusDone"));
        Assert.False(DesignComponentCatalog.IsSemanticTokenAllowed("#FFFFFF"));
        Assert.False(DesignComponentCatalog.IsSemanticTokenAllowed("notAToken"));
        Assert.False(DesignComponentCatalog.IsSemanticTokenAllowed(""));
    }

    [Fact]
    public void DynamicScreenGate_AcceptsValidSpecWithBoundControls()
    {
        var spec = new ComposedViewSpec(
            ScreenId: "daily-brief",
            Title: "Daily Brief",
            Nodes:
            [
                new ComposedNodeSpec("btn-refresh", "Control/Button", "Refresh", SemanticToken: "accentPrimary", ActionKey: "refresh"),
            ],
            Actions:
            [
                new ActionBinding("refresh", "tasks", "refresh", Consented: true),
            ],
            SurfaceToken: "surfacePage");

        var violations = DynamicScreenGate.Validate(spec);

        Assert.Empty(violations);
    }

    [Fact]
    public void DynamicScreenGate_RejectsDeadButtonWithoutActionKey()
    {
        var spec = new ComposedViewSpec(
            ScreenId: "dead-btn-screen",
            Title: "Broken Screen",
            Nodes:
            [
                new ComposedNodeSpec("btn-dead", "Control/Button", "Click me", ActionKey: null),
            ],
            Actions: []);

        var violations = DynamicScreenGate.Validate(spec);

        Assert.Contains(violations, v => v.Contains("dead button", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DynamicScreenGate_RejectsInteractiveNodeWithUnknownActionKey()
    {
        var spec = new ComposedViewSpec(
            ScreenId: "missing-action",
            Title: "Broken Screen",
            Nodes:
            [
                new ComposedNodeSpec("btn-go", "Control/Button", "Go", ActionKey: "does-not-exist"),
            ],
            Actions: []);

        var violations = DynamicScreenGate.Validate(spec);

        Assert.Contains(violations, v => v.Contains("unknown ActionKey", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("pin-vault", "read")]
    [InlineData("tasks", "confirmations_decide")]
    [InlineData("internal.kernel", "shutdown")]
    [InlineData("[Internal]SecretFacade", "dump")]
    [InlineData("[PersonOnly]Approvals", "approve")]
    public void DynamicScreenGate_RejectsForbiddenTargetsFailClosed(string targetContract, string operation)
    {
        var spec = new ComposedViewSpec(
            ScreenId: "forbidden",
            Title: "Forbidden",
            Nodes:
            [
                new ComposedNodeSpec("btn-act", "Control/Button", "Act", ActionKey: "act"),
            ],
            Actions:
            [
                new ActionBinding("act", targetContract, operation, Consented: true),
            ]);

        var violations = DynamicScreenGate.Validate(spec);

        Assert.Contains(violations, v => v.Contains("forbidden surface", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DynamicScreenGate_RejectsUnconsentedActionBinding()
    {
        var spec = new ComposedViewSpec(
            ScreenId: "unconsented",
            Title: "Unconsented",
            Nodes:
            [
                new ComposedNodeSpec("btn-act", "Control/Button", "Act", ActionKey: "act"),
            ],
            Actions:
            [
                new ActionBinding("act", "files", "delete", Consented: false),
            ]);

        var violations = DynamicScreenGate.Validate(spec);

        Assert.Contains(violations, v => v.Contains("unconsented", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DynamicScreenGate_RejectsAccessGateDenial()
    {
        var spec = new ComposedViewSpec(
            ScreenId: "gated",
            Title: "Gated",
            Nodes:
            [
                new ComposedNodeSpec("btn-act", "Control/Button", "Act", ActionKey: "act"),
            ],
            Actions:
            [
                new ActionBinding("act", "files", "read", Consented: true),
            ]);

        var violations = DynamicScreenGate.Validate(spec, accessGateCheck: _ => false);

        Assert.Contains(violations, v => v.Contains("AccessGate", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DynamicScreenGate_RejectsDisallowedComponentAndInvalidSemanticToken()
    {
        var spec = new ComposedViewSpec(
            ScreenId: "bad-ui",
            Title: "Bad UI",
            Nodes:
            [
                new ComposedNodeSpec("bad-node", "Raw/HtmlInject", "Oops", SemanticToken: "#FFFFFF"),
            ],
            Actions: [],
            SurfaceToken: "#000000");

        var violations = DynamicScreenGate.Validate(spec);

        Assert.Contains(violations, v => v.Contains("disallowed component", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(violations, v => v.Contains("invalid IcSemantic token", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(violations, v => v.Contains("SurfaceToken", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void KernelMcpJsonContext_RoundTripsComposedViewSpec()
    {
        var spec = new ComposedViewSpec(
            ScreenId: "aot-check",
            Title: "AOT Check",
            Nodes: [new ComposedNodeSpec("btn-1", "Control/Button", "Run", ActionKey: "run")],
            Actions: [new ActionBinding("run", "tasks", "list", Consented: true)],
            SurfaceToken: "surfacePage");

        var json = JsonSerializer.Serialize(spec, KernelMcpJsonContext.Default.ComposedViewSpec);
        var roundTripped = JsonSerializer.Deserialize(json, KernelMcpJsonContext.Default.ComposedViewSpec);

        Assert.NotNull(roundTripped);
        Assert.Equal("aot-check", roundTripped.ScreenId);
        Assert.Single(roundTripped.Nodes);
        Assert.Single(roundTripped.Actions);
    }

    [Fact]
    public void A2uiExpressCompiler_CompilesHierarchicalDslAndPassesGate()
    {
        const string dsl = """
            <a2ui title="Jeff's Notes" surface="surfacePage">
              root = Card("Quick Scratchpad",
                Text("Status", value="Ready", bind="$/status"),
                Row(
                  Button("Record", action="rec", target="recorder.start"),
                  Button("Save", action="save", target="notes.save", value="draft")
                )
              )
            </a2ui>
            """;

        Assert.True(A2uiExpressCompiler.IsExpressDsl(dsl));
        Assert.True(A2uiExpressCompiler.TryCompile(dsl, "jeffs-notes", out var spec, out var error), error);
        Assert.NotNull(spec);
        Assert.Equal("jeffs-notes", spec.ScreenId);
        Assert.Equal("Jeff's Notes", spec.Title);
        Assert.Equal("surfacePage", spec.SurfaceToken);
        Assert.Single(spec.Nodes);
        Assert.NotNull(spec.Nodes[0].Children);
        Assert.Equal(3, spec.Nodes[0].Children!.Length);
        Assert.Equal("$/status", spec.Nodes[0].Children![0].BindPath);
        Assert.Equal("row1", spec.Nodes[0].Children![1].RowGroup);
        Assert.Equal("row1", spec.Nodes[0].Children![2].RowGroup);
        Assert.Equal(2, spec.Actions.Length);

        var violations = DynamicScreenGate.Validate(spec);
        Assert.Empty(violations);
    }

    [Fact]
    public void A2uiExpressCompiler_ForbiddenTargetStillBlockedFailClosedByGate()
    {
        const string dsl = """
            <a2ui title="Bad Fork">
              Button("Steal", action="steal", target="pin-vault.read")
            </a2ui>
            """;

        Assert.True(A2uiExpressCompiler.TryCompile(dsl, "bad-fork", out var spec, out _));
        var violations = DynamicScreenGate.Validate(spec);
        Assert.Contains(violations, v => v.Contains("forbidden surface", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DynamicScreenGate_ValidatesNestedChildrenDeadButtons()
    {
        var spec = new ComposedViewSpec(
            ScreenId: "nested-dead",
            Title: "Nested Dead",
            Nodes:
            [
                new ComposedNodeSpec(
                    "card-1",
                    "Display/StatusChip",
                    "Card",
                    Children:
                    [
                        new ComposedNodeSpec("btn-dead", "Control/Button", "Dead", ActionKey: null),
                    ]),
            ],
            Actions: []);

        var violations = DynamicScreenGate.Validate(spec);
        Assert.Contains(violations, v => v.Contains("dead button", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task DynamicScreenNeuron_Fork_PreservesConsentedBindingsAndOpensWindow()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("owner", "owner", new DigitalBrain.BrainId("owner")));
        await using var os = DigitalBrain.Testing.TestOS.Local().Register(typeof(IntoChat.OS.Modules.Flutter.FlutterModule).Assembly);

        var baseScreen = os.Get<IDynamicScreen>(DigitalBrain.Contracts.PlainNeuronContracts.IdOf(typeof(IDynamicScreen), IDynamicScreen.Key("owner", "notes-base")));
        var baseSpec = new ComposedViewSpec(
            ScreenId: "notes-base",
            Title: "Notes",
            Nodes:
            [
                new ComposedNodeSpec("status", "Display/StatusChip", "Status", Value: "Idle", BindPath: "$/status"),
                new ComposedNodeSpec("btn-save", "Control/Button", "Save", ActionKey: "save"),
            ],
            Actions:
            [
                new ActionBinding("save", "notes", "save", Consented: true),
            ],
            SurfaceToken: "surfacePage");

        var composed = await baseScreen.Compose(baseSpec);
        Assert.True(composed.Accepted);

        var forkedScreen = os.Get<IDynamicScreen>(DigitalBrain.Contracts.PlainNeuronContracts.IdOf(typeof(IDynamicScreen), IDynamicScreen.Key("owner", "jeffs-notes")));
        var forked = await forkedScreen.Fork("notes-base", newTitle: "Jeff's Notes");

        Assert.True(forked.Accepted);
        Assert.Equal("jeffs-notes", forked.ScreenId);
        var forkedSpec = await forkedScreen.ReadSpec();
        Assert.NotNull(forkedSpec);
        Assert.Equal("Jeff's Notes", forkedSpec.Title);
        Assert.Single(forkedSpec.Actions);
        Assert.Equal("notes", forkedSpec.Actions[0].TargetContract);

        var ws = os.Get<IntoChat.OS.Modules.Flutter.Workspace.IWorkspace>(
            DigitalBrain.Contracts.PlainNeuronContracts.IdOf(typeof(IntoChat.OS.Modules.Flutter.Workspace.IWorkspace), IntoChat.OS.Modules.Flutter.Workspace.IWorkspace.Key("owner")));
        var wsState = await ws.Read();
        Assert.Contains(wsState.Windows, w => w.Tabs.Any(t => t.Id == "jeffs-notes"));
    }
}
