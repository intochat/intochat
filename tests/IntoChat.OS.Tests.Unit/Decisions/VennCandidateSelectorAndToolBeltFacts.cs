using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Decisions;
using Microsoft.Extensions.AI;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Decisions;

public sealed class VennCandidateSelectorAndToolBeltFacts
{
    [Fact]
    public void SelectTopK_TripleIntersectionOutranksHighSingleSetNoise()
    {
        var input = new VennSelectionInput(
            ResonanceScores: new Dictionary<string, float>(StringComparer.Ordinal)
            {
                ["noisy_single"] = 1.0f,
                ["corroborated_triple"] = 0.55f,
            },
            DecisionConfidences: new Dictionary<string, double>(StringComparer.Ordinal)
            {
                ["corroborated_triple"] = 0.60,
            },
            ContextMembers: new HashSet<string>(StringComparer.Ordinal)
            {
                "corroborated_triple",
            });

        var ranked = VennCandidateSelector.SelectTopK(input, maxCandidates: 5);

        Assert.Equal(2, ranked.Length);
        Assert.Equal("corroborated_triple", ranked[0].Id);
        Assert.Equal(VennRegion.TripleIntersection, ranked[0].Region);
        Assert.Equal(3, ranked[0].SetCount);
        Assert.Equal("noisy_single", ranked[1].Id);
        Assert.Equal(VennRegion.Resonance, ranked[1].Region);
        Assert.Equal(1, ranked[1].SetCount);
    }

    [Fact]
    public void SelectTopK_DoubleIntersectionsOutrankIsolatedCandidates()
    {
        var input = new VennSelectionInput(
            ResonanceScores: new Dictionary<string, float>(StringComparer.Ordinal)
            {
                ["rd_pair"] = 0.50f,
                ["rm_pair"] = 0.50f,
                ["r_only"] = 0.99f,
            },
            DecisionConfidences: new Dictionary<string, double>(StringComparer.Ordinal)
            {
                ["rd_pair"] = 0.50,
                ["dm_pair"] = 0.50,
                ["d_only"] = 0.99,
            },
            ContextMembers: new HashSet<string>(StringComparer.Ordinal)
            {
                "rm_pair",
                "dm_pair",
                "m_only",
            });

        var ranked = VennCandidateSelector.SelectTopK(input, maxCandidates: 6);

        Assert.Equal(6, ranked.Length);
        Assert.All(ranked[..3], static c => Assert.Equal(2, c.SetCount));
        Assert.All(ranked[3..], static c => Assert.Equal(1, c.SetCount));
    }

    [Fact]
    public void SelectTopK_EmptySetsAndDeterministicTieBreaking()
    {
        Assert.Empty(VennCandidateSelector.SelectTopK(new VennSelectionInput(), maxCandidates: 5));
        Assert.Empty(VennCandidateSelector.SelectTopK(new VennSelectionInput(ContextMembers: new HashSet<string> { "a" }), maxCandidates: 0));

        var tied = new VennSelectionInput(
            ContextMembers: new HashSet<string>(StringComparer.Ordinal) { "zeta", "alpha", "mu" });
        var ranked = VennCandidateSelector.SelectTopK(tied, maxCandidates: 2);

        Assert.Equal(["alpha", "mu"], ranked.Select(static r => r.Id).ToArray());
    }

    [Fact]
    public void ToolBelt_RecordUsedReadSticky_AndEnforceCapPreservesMetaAndVennWinners()
    {
        var convKey = $"conv/venn-{Guid.NewGuid():N}";
        ToolBelt.RecordUsed(convKey, "tool_sticky_shared");
        ToolBelt.RecordUsed(convKey, AgentToolSet.ToolsSearchName);

        var sticky = ToolBelt.ReadSticky(convKey);
        Assert.Equal(["tool_sticky_shared"], sticky);

        var tools = new List<AITool>
        {
            CreateTool(AgentToolSet.ToolsSearchName),
            CreateTool(AgentToolSet.ScreenComposeName),
            CreateTool("tool_sticky_shared"),
        };
        for (var i = 0; i < 20; i++)
        {
            tools.Add(CreateTool($"tool_filler_{i:D2}"));
        }

        ToolBelt.EnforceCap(
            tools,
            convKey,
            fastPath: new SystemOneHint("tool_sticky_shared", 0.92),
            preferredToolNames: ["tool_filler_19", "tool_sticky_shared"],
            maxTools: ToolBelt.DefaultMaxActiveTools);

        var names = tools.OfType<AIFunction>().Select(static f => f.Name).ToArray();
        Assert.Equal(ToolBelt.DefaultMaxActiveTools, names.Length);
        Assert.Equal(AgentToolSet.ToolsSearchName, names[0]);
        Assert.Equal(AgentToolSet.ScreenComposeName, names[1]);
        Assert.Equal("tool_sticky_shared", names[2]);
        Assert.Contains("tool_filler_19", names);
    }

    private static AIFunction CreateTool(string name)
        => AIFunctionFactory.Create(static () => "ok", name, "test tool");
}
