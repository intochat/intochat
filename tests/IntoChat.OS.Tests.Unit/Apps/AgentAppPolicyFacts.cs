using IntoChat.OS.Modules.Apps.Agents;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using MemoryScope = IntoChat.OS.Modules.AI.Memory.MemoryScope;

namespace IntoChat.OS.Tests.Unit.Apps;

public sealed class AgentAppPolicyFacts
{
    [Fact]
    public void ConversationOfIsDisjointFromInoSessionIds()
    {
        var convId = AgentAppPolicy.ConversationOf("treg");
        Assert.Equal("agent-treg", convId.Value);
        Assert.False(Threads.IsLocalId(convId.Value));
        Assert.Equal("agent-treg", AgentAppPolicy.AgentIdOf("treg"));
        Assert.True(AgentAppPolicy.TryAppIdOf("agent-treg", out var appId));
        Assert.Equal("treg", appId);
        Assert.False(AgentAppPolicy.TryAppIdOf("conversations/treg", out _));
    }

    [Fact]
    public void DefinitionDerivesToolSourcesFromEveryBoundDeclaredSlotAndExplicitSources()
    {
        var manifest = new AppManifest(
            Title: "Treg",
            Description: "Track tasks",
            Operations: [],
            Settings: [],
            Slots:
            [
                new AppSlot("treg", Connector: "mcp", Required: true),
                new AppSlot("extra", Connector: "mcp", Required: false),
                new AppSlot("unbound", Connector: "mcp", Required: false),
            ],
            Agent: new AppAgent(
                Instructions: "Help with treg.",
                Model: new ModelSelection("gpt-5.4"),
                ToolSources: ["b1/connection/mcp/direct"]));

        var bound = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["treg"] = "b1/connection/mcp/treg-main",
            ["extra"] = "b1/connection/mcp/other",
            ["undeclared"] = "b1/connection/mcp/rogue",
            ["unbound"] = "b1/connection/mcp/unbound",
            ["direct"] = "b1/connection/mcp/direct",
        };

        var def = AgentAppPolicy.Definition(manifest, bound);

        Assert.Equal("Treg", def.DisplayName);
        Assert.Equal("Track tasks", def.Description);
        Assert.StartsWith("Help with treg.", def.Instructions, StringComparison.Ordinal);
        Assert.Contains(UniversalAgentCapabilities.ToolGuide.Trim(), def.Instructions, StringComparison.Ordinal);
        Assert.Equal(new ModelSelection(Model: "gpt-5.4"), def.Model);
        Assert.True(def.IncludeComponentOperations);
        Assert.NotNull(def.ToolSources);
        Assert.Equal(
            [
                "b1/connection/mcp/treg-main",
                "b1/connection/mcp/other",
                "b1/connection/mcp/unbound",
                "b1/connection/mcp/direct",
            ],
            def.ToolSources);
    }

    [Fact]
    public void DefinitionConfinementFailsClosedForBoundSlotFromAnotherBrain()
    {
        var manifest = new AppManifest(
            Title: "Treg",
            Description: "Track tasks",
            Operations: [],
            Settings: [],
            Slots: [new AppSlot("treg", Connector: "mcp", Required: true)],
            Agent: new AppAgent("Help with treg."));

        var bound = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["treg"] = "other-brain/connection/mcp/treg-main",
        };

        Assert.Throws<UnauthorizedAccessException>(() =>
            AgentAppPolicy.Definition(manifest, bound, "treg", brainId: "b1"));
    }

    [Fact]
    public void SameSeatDetectsChangesInInstructionsModelAndToolSources()
    {
        var a = new AgentDefinition
        {
            DisplayName = "Treg",
            Description = "d",
            Instructions = "i1",
            Model = new ModelSelection("gpt-5.4"),
            IncludeComponentOperations = false,
            ToolSources = ["b1/connection/mcp/a"],
        };

        Assert.False(AgentAppPolicy.SameSeat(null, a));
        Assert.True(AgentAppPolicy.SameSeat(a, a with { ToolSources = ["b1/connection/mcp/a"] }));
        Assert.False(AgentAppPolicy.SameSeat(a, a with { Instructions = "i2" }));
        Assert.False(AgentAppPolicy.SameSeat(a, a with { Model = new ModelSelection("claude-3.7") }));
        Assert.False(AgentAppPolicy.SameSeat(a, a with { ToolSources = ["b1/connection/mcp/b"] }));
        Assert.False(AgentAppPolicy.SameSeat(a, a with { IncludeComponentOperations = true }));
        Assert.False(AgentAppPolicy.SameSeat(a, a with { MemoryScopeKey = "memory/bots/treg" }));
    }

    [Theory]
    [InlineData("reviewer", "@reviewer")]
    [InlineData("@Reviewer", "@reviewer")]
    [InlineData("  @sql-analyst  ", "@sql-analyst")]
    [InlineData("planner2", "@planner2")]
    public void HandleNormalizationAcceptsValidHandles(string input, string expected)
    {
        Assert.Equal(expected, AgentAppPolicy.NormalizeHandle(input));
        Assert.True(AgentAppPolicy.TryNormalizeHandle(input, out var normalized, out var error));
        Assert.Equal(expected, normalized);
        Assert.Null(error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("@")]
    [InlineData("@a")]
    [InlineData("@1bot")]
    [InlineData("@bad handle")]
    [InlineData("@bot-")]
    [InlineData("@bad--bot")]
    [InlineData("@../escape")]
    [InlineData("@ino")]
    [InlineData("ino")]
    [InlineData("@INO")]
    public void HandleNormalizationRejectsInvalidAndReservedInoHandles(string? input)
    {
        Assert.Throws<InvalidDataException>(() => AgentAppPolicy.NormalizeHandle(input));
        Assert.False(AgentAppPolicy.TryNormalizeHandle(input, out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void AgentDefinitionHasNoStoredContractOrCapabilitySurface()
    {
        // The callable contract surface is derived per turn from the live catalog through the kernel access oracle for the
        // stamped caller; a definition never carries a contract table, contract preferences or capability arrays.
        foreach (var name in new[] { "Contracts", "PreferredContracts", "Capabilities", "RoutingExamples", "OperationApps" })
        {
            Assert.Null(typeof(AgentDefinition).GetProperty(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance));
        }
    }

    [Fact]
    public void IsolatedBotScopeConfinesPathsAndEnforcesCrossBotIsolation()
    {
        Assert.Equal("memory/bots/reviewer", MemoryScope.Agent("reviewer").ToString());
        Assert.Equal("memory/apps/reviewer", MemoryScope.App("reviewer").ToString());
        Assert.Equal("memory/squads/room-1", MemoryScope.Squad("room-1").ToString());
        Assert.Equal("memory", MemoryScope.Brain.ToString());
        Assert.True(MemoryScope.Agent("reviewer").IsAgentAssignable);
        Assert.True(MemoryScope.App("reviewer").IsAgentAssignable);
        Assert.False(MemoryScope.Brain.IsAgentAssignable);
        Assert.False(MemoryScope.Squad("room-1").IsAgentAssignable);

        // Cross-bot and host memory are strictly outside an agent overlay's read lattice; the baseline reads nothing down.
        Assert.True(MemoryScope.Agent("reviewer").MayRead(MemoryScope.Agent("reviewer")));
        Assert.True(MemoryScope.Agent("reviewer").MayRead(MemoryScope.Brain));
        Assert.False(MemoryScope.Agent("reviewer").MayRead(MemoryScope.Agent("planner")));
        Assert.False(MemoryScope.Brain.MayRead(MemoryScope.Agent("reviewer")));
        Assert.False(MemoryScope.App("reviewer").MayRead(MemoryScope.Brain));

        // Traversal, host paths and malformed keys never parse into an agent-assignable scope.
        Assert.False(MemoryScope.TryParseKey("memory/bots/../planner", out _));
        Assert.False(MemoryScope.TryParseKey("secrets/master-key", out _));
        Assert.False(MemoryScope.TryParseKey("memory/bots/reviewer/notes/pr-42.md", out _));
        Assert.False(MemoryScope.TryParseKey(null, out _));
        Assert.Throws<ArgumentException>(() => MemoryScope.Agent("../planner"));
        Assert.Throws<ArgumentException>(() => MemoryScope.Agent("reviewer/notes"));
        Assert.Throws<ArgumentException>(() => MemoryScope.Agent("Reviewer!"));
    }

    [Fact]
    public void DefinitionProjectsIsolatedBotScopeAndDirectToolSources()
    {
        var manifest = new AppManifest(
            Title: "SQL Analyst",
            Description: "Queries datasets",
            Operations: [],
            Settings: [],
            Slots: [],
            Agent: new AppAgent(
                Instructions: "Analyze SQL.",
                Handle: "@sql-analyst",
                ToolSources: ["b1/connection/mcp/sql"],
                MemoryScope: IntoChat.OS.Modules.Apps.MemoryScope.IsolatedBotScope)).Validated();

        var def = AgentAppPolicy.Definition(manifest, null, "sql-analyst", brainId: "b1");

        Assert.Equal(["b1/connection/mcp/sql"], def.ToolSources ?? []);
        Assert.Equal("memory/bots/sql-analyst", def.MemoryScopeKey);
        Assert.Equal(UniversalAgentCapabilities.SpecialistContexts("sql-analyst"), def.Contexts);
        var recall = Assert.Single(def.Contexts, static key => key.EndsWith("/context/memory.recall", StringComparison.Ordinal));
        Assert.Equal(
            "b1/context/bots/sql-analyst/context/memory.recall",
            IntoChat.OS.Modules.AI.Agents.AgentTurnLoop.Absolute("b1", recall));
        Assert.DoesNotContain("context/memory.recall", def.Contexts);
        Assert.True(def.IncludeComponentOperations);

        // Cross-brain tool source is denied fail-closed.
        Assert.Throws<UnauthorizedAccessException>(() => AgentAppPolicy.Definition(manifest, null, "sql-analyst", brainId: "other-brain"));
    }

    [Fact]
    public async Task ToolSourceToolsForKeysEnforcesSameBrainConfinementFailClosed()
    {
        var calledKeys = new List<string>();
        var tools = await IntoChat.OS.Modules.AI.Agents.Tools.ToolSourceTools.ForKeys(
            call: (_, key, _, _, _) =>
            {
                calledKeys.Add(key);
                return Task.FromResult<System.Text.Json.JsonElement?>(null);
            },
            sources:
            [
                ("IntoChat.OS.Modules.Mcp.IMcpConnection", "brain-a/connection/mcp/allowed"),
                ("IntoChat.OS.Modules.Mcp.IMcpConnection", "brain-b/connection/mcp/cross-brain-secret"),
            ],
            edge: null,
            conversation: "brain-a/conversations/agent-reviewer",
            ct: TestContext.Current.CancellationToken);

        Assert.Empty(tools);
        Assert.Equal(["brain-a/connection/mcp/allowed"], calledKeys);
        Assert.DoesNotContain("brain-b/connection/mcp/cross-brain-secret", calledKeys);
    }

    [Fact]
    public void SpecialistAuthoringFailsClosedWithActionableErrorsOnInvalidInputs()
    {
        var reserved = SpecialistAuthoring.PrepareCreate(
            new SpecialistDraft("Ino Clone", "@ino", "Be ino."),
            brainId: "b1");
        Assert.False(reserved.Succeeded);
        Assert.Contains("reserved", reserved.Error, StringComparison.OrdinalIgnoreCase);

        var crossBrainTool = SpecialistAuthoring.PrepareCreate(
            new SpecialistDraft("Cross Brain Bot", "@xbrain", "Use other brain tools.", ToolSources: ["other-brain/connection/mcp/secret"]),
            brainId: "b1");
        Assert.False(crossBrainTool.Succeeded);
        Assert.Contains("belongs to brain", crossBrainTool.Error, StringComparison.OrdinalIgnoreCase);

        var malformedSkill = SpecialistAuthoring.PrepareSkillImport(
            "bad/SKILL.md",
            "---\nname: broken\nno closing fence",
            brainId: "b1");
        Assert.False(malformedSkill.Succeeded);
        Assert.Contains("closing '---'", malformedSkill.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SpecialistAuthoringPreparesValidSpecialistWithToolSourcesAndMemoryScope()
    {
        var result = SpecialistAuthoring.PrepareCreate(
            new SpecialistDraft("Data Analyst", "@data-analyst", "Analyze data.", ToolSources: ["b1/connection/mcp/sql"], MemoryScope: "isolated"),
            brainId: "b1");

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("data-analyst", result.AppId);
        Assert.Equal("@data-analyst", result.Handle);
        Assert.NotNull(result.Manifest?.Agent);
        Assert.Equal(["b1/connection/mcp/sql"], result.Manifest!.Agent!.ToolSources ?? []);
        Assert.Equal(IntoChat.OS.Modules.Apps.MemoryScope.IsolatedBotScope, result.Manifest.Agent.MemoryScope);
    }
}
