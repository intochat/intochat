using IntoChat.OS.Modules.AI.Agents;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

public sealed class AgentDefinitionRulesFacts
{
    [Fact]
    public void ValidateAcceptsDefaultDefinition()
    {
        AgentDefinitionRules.Validate(new AgentDefinition());
    }

    [Fact]
    public void ValidateRejectsOutOfRangeLimits()
    {
        Assert.Throws<ArgumentException>(() => AgentDefinitionRules.Validate(new AgentDefinition { MaxModelCalls = 0 }));
        Assert.Throws<ArgumentException>(() => AgentDefinitionRules.Validate(new AgentDefinition { Timeout = TimeSpan.Zero }));
        Assert.Throws<ArgumentException>(() => AgentDefinitionRules.Validate(new AgentDefinition { Timeout = TimeSpan.FromMinutes(61) }));
        Assert.Throws<ArgumentException>(() => AgentDefinitionRules.Validate(new AgentDefinition { MaxHistoryMessages = 1 }));
        Assert.Throws<ArgumentException>(() => AgentDefinitionRules.Validate(new AgentDefinition { CompactionThreshold = 1 }));
        Assert.Throws<ArgumentException>(() => AgentDefinitionRules.Validate(new AgentDefinition { CompactionRecentWindow = 0 }));
    }

    [Fact]
    public void ValidateRejectsInvalidCollections()
    {
        Assert.Throws<ArgumentException>(() => AgentDefinitionRules.Validate(new AgentDefinition { Contexts = [" "] }));
        Assert.Throws<ArgumentException>(() => AgentDefinitionRules.Validate(new AgentDefinition { ToolSources = ["source-a", "source-a"] }));
        Assert.Throws<ArgumentException>(() => AgentDefinitionRules.Validate(new AgentDefinition { MemoryScopeKey = "memory/squads/room-1" }));
        Assert.Throws<ArgumentException>(() => AgentDefinitionRules.Validate(new AgentDefinition { MemoryScopeKey = "memory/bots/../escape" }));
    }

    [Fact]
    public void NormalizeCopiesArraysDefensivelyAndPreservesEquality()
    {
        string[] contexts = ["context/a"];
        string[] toolSources = ["tool.a"];
        var original = new AgentDefinition
        {
            DisplayName = "Agent",
            Instructions = "Be helpful.",
            Contexts = contexts,
            ToolSources = toolSources,
        };

        var normalized = AgentDefinitionRules.Normalize(original);
        Assert.True(AgentDefinitionRules.AreEqual(original, normalized));

        toolSources[0] = "mutated";
        Assert.Equal(["tool.a"], normalized.ToolSources!);
        Assert.False(AgentDefinitionRules.AreEqual(original, normalized));
    }
}
