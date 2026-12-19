using System.Text.Json;
using IntoChat.OS.Modules.AI.Agents.Tools;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Tests.Unit.Agents;

public sealed class ToolPreSurfacingFacts
{
    [Fact]
    public void ReverseEngineerDllPromptPreSurfacesReaManagedToolsForLocalModel()
    {
        var pool = new List<AIFunction>();
        for (var i = 0; i < 10; i++)
        {
            pool.Add(CreateCoreFunction($"core_tool_{i}", $"Core OS tool {i}"));
        }

        for (var i = 0; i < 40; i++)
        {
            pool.Add(CreateExternalTool($"rea_other_tool_{i}", $"Unrelated reverse tool {i}"));
        }

        pool.Add(CreateExternalTool("rea_inspect_managed_artifact", "Inspect a .NET managed assembly artifact and its types."));
        pool.Add(CreateExternalTool("rea_inspect_managed_members", "Inspect members, fields, and methods of a .NET managed type."));
        pool.Add(CreateExternalTool("rea_disassemble_native_function", "Disassemble a native binary function."));

        const string prompt = @"reverse engineer E:\projects\IntoTeamwork\WinFormsCalc\bin\Debug\net11.0-windows\WinFormsCalc.dll and list every component on Form1";
        var selected = AgentToolSet.SelectInitial(
            pool,
            prompt,
            fastPath: null,
            hasMetaDiscovery: true,
            preferredToolNames: null,
            maxActiveTools: AgentToolSet.LocalModelMaxActiveTools);

        var names = selected.Select(static t => t.Name).ToArray();
        Assert.True(selected.Count <= AgentToolSet.LocalModelMaxActiveTools);
        Assert.Contains("rea_inspect_managed_artifact", names);
        Assert.Contains("rea_inspect_managed_members", names);
    }

    [Fact]
    public void CapForLocalModelPreservesPinnedAndPreSurfacedExternalTools()
    {
        var active = new List<AITool>
        {
            CreateExternalTool("rea_inspect_managed_artifact", "Inspect a .NET managed assembly artifact."),
            CreateExternalTool("rea_inspect_managed_members", "Inspect members of a .NET managed type."),
            CreateCoreFunction(AgentToolSet.ScreenComposeName, "Compose a screen."),
            CreateCoreFunction(AgentToolSet.ToolsSearchName, "Search deferred tools."),
        };

        for (var i = 0; i < 12; i++)
        {
            active.Add(CreateCoreFunction($"core_tool_{i}", $"Core tool {i}"));
        }

        AgentToolSet.CapForLocalModel(active, fastPath: null);

        var names = active.OfType<AIFunction>().Select(static f => f.Name).ToArray();
        Assert.Equal(AgentToolSet.LocalModelMaxActiveTools, active.Count);
        Assert.Contains(AgentToolSet.ScreenComposeName, names);
        Assert.Contains(AgentToolSet.ToolsSearchName, names);
        Assert.Contains("rea_inspect_managed_artifact", names);
        Assert.Contains("rea_inspect_managed_members", names);
    }

    private static ToolSourceFunction CreateExternalTool(string name, string description)
        => new(
            "IntoChat.OS.Modules.Mcp.IMcpToolConnection",
            "owner/connection/mcp/rea",
            name,
            name,
            description,
            AgentToolSet.EmptyObjectSchema,
            edge: null,
            conversation: "conv-1",
            call: static (_, _, _, _, _) => Task.FromResult<JsonElement?>(null));

    private static AIFunction CreateCoreFunction(string name, string description)
        => AIFunctionFactory.Create(
            static () => "ok",
            new AIFunctionFactoryOptions
            {
                Name = name,
                Description = description,
                AdditionalProperties = AgentToolSet.CoreToolProperties,
            });
}
