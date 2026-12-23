using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Agents.Tools;
using Microsoft.Extensions.AI;

namespace IntoChat.Tests.Unit.Decisions;

public sealed class VennCandidateSelectorAndToolBeltFacts
{
    [Fact]
    public void ToolBelt_RecordUsedReadSticky_AndEnforceCapPreservesMetaHintVennAndPreferred()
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
            CreateTool("tool_venn_top"),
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
            maxTools: ToolBelt.DefaultMaxActiveTools,
            vennScores: new Dictionary<string, double>(StringComparer.Ordinal) { ["tool_venn_top"] = 0.88 });

        var names = tools.OfType<AIFunction>().Select(static f => f.Name).ToArray();
        Assert.Equal(ToolBelt.DefaultMaxActiveTools, names.Length);
        Assert.Equal(AgentToolSet.ToolsSearchName, names[0]);
        Assert.Equal(AgentToolSet.ScreenComposeName, names[1]);
        Assert.Equal("tool_sticky_shared", names[2]);
        Assert.Equal("tool_venn_top", names[3]);
        Assert.Contains("tool_filler_19", names);
    }

    private static AIFunction CreateTool(string name)
        => AIFunctionFactory.Create(static () => "ok", name, "test tool");
}
