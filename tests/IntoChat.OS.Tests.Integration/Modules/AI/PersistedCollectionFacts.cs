using System.Text.Json;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Inference;
using Xunit;

namespace IntoChat.OS.Modules.AI.Tests.Integration;

public sealed class PersistedCollectionFacts
{
    [Fact]
    public void AgentDefinitionCollectionsAndNullableOptionsRoundTripThroughJson()
    {
        var definition = new AgentDefinition
        {
            Contexts = ["research/agents/main/context"],
            ToolSources = ["owner/connection/mcp/sql"],
            MemoryScopeKey = "memory/bots/researcher",
            Options = new(ProviderOptions: new Dictionary<string, string>() { ["mode"] = "precise" }),
        };
        var restored = JsonSerializer.Deserialize<AgentDefinition>(JsonSerializer.Serialize(definition))!;
        Assert.Equal(definition.Contexts, restored.Contexts);
        Assert.Equal(definition.ToolSources, restored.ToolSources);
        Assert.Equal(definition.MemoryScopeKey, restored.MemoryScopeKey);
        Assert.Equal("precise", restored.Options!.ProviderOptions!["mode"]);
        Assert.Null(JsonSerializer.Deserialize<InferenceOptions>("{}")!.ProviderOptions);
        Assert.Null(JsonSerializer.Deserialize<InferenceOptions>("{\"ProviderOptions\":null}")!.ProviderOptions);
        Assert.Empty(JsonSerializer.Deserialize<InferenceOptions>("{\"ProviderOptions\":{}}")!.ProviderOptions!);
    }

    [Fact]
    public void LegacyPersistedAgentDefinitionWithRemovedCapabilityArraysStillLoadsWithoutLosingRetainedFields()
    {
        // Old conversation/agent state written before the capability shadows were deleted still loads into the new shape:
        // the removed arrays (Contracts, PreferredContracts, Capabilities, RoutingExamples, OperationApps) are ignored, never
        // wiped or throwing, and the retained persona, contexts, tool sources, handle and memory scope stay intact (D-011).
        const string legacy = """
            {
              "DisplayName": "Analyst",
              "Description": "Analyses",
              "Instructions": "You are the analyst.",
              "Model": { "Model": "gpt-5.4" },
              "Contracts": ["IntoChat.OS.Modules.Apps.IFiles", "IntoChat.OS.Modules.AI.Memory.IMemory"],
              "PreferredContracts": ["IntoChat.OS.Modules.Apps.IFiles"],
              "Capabilities": ["research"],
              "RoutingExamples": ["find evidence"],
              "Contexts": ["context/user.profile"],
              "IncludeComponentOperations": true,
              "OperationApps": ["files"],
              "ToolSources": ["owner/connection/mcp/sql"],
              "MemoryScopeKey": "memory/bots/analyst",
              "Handle": "@analyst"
            }
            """;

        var restored = JsonSerializer.Deserialize<AgentDefinition>(legacy)!;

        Assert.Equal("Analyst", restored.DisplayName);
        Assert.Equal("Analyses", restored.Description);
        Assert.Equal("You are the analyst.", restored.Instructions);
        Assert.Equal("gpt-5.4", restored.Model?.Model);
        Assert.Equal(["context/user.profile"], restored.Contexts);
        Assert.Equal(["owner/connection/mcp/sql"], restored.ToolSources!);
        Assert.Equal("memory/bots/analyst", restored.MemoryScopeKey);
        Assert.Equal("@analyst", restored.Handle);
        Assert.True(restored.IncludeComponentOperations);
        Assert.Null(typeof(AgentDefinition).GetProperty("Contracts"));
        Assert.Null(typeof(AgentDefinition).GetProperty("PreferredContracts"));
    }
}
