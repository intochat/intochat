using System.ComponentModel;
using System.Reflection;
using IntoChat.OS.Kernel.Mcp.Tools;
using IntoChat.OS.Modules.AI.Agents.Tools;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Tests.Unit.Mcp;

public sealed class CanonicalScreenToolsFacts
{
    [Fact]
    public void CanonicalScreenTools_DefinesAllFourScreenToolsWithNonEmptyDescriptions()
    {
        var expectedNames = new[]
        {
            CanonicalScreenTools.ComposeName,
            CanonicalScreenTools.ListName,
            CanonicalScreenTools.ReadName,
            CanonicalScreenTools.ActName,
        };

        Assert.Equal(expectedNames, CanonicalScreenTools.All.Select(static d => d.Name).ToArray());
        Assert.All(CanonicalScreenTools.All, d =>
        {
            Assert.False(string.IsNullOrWhiteSpace(d.Name));
            Assert.False(string.IsNullOrWhiteSpace(d.Description));
        });
    }

    [Fact]
    public void AgentToolSet_And_McpScreenTools_ShareExactCanonicalNamesAndDescriptions()
    {
        var agentTools = AgentToolSet.CreateCoreScreenTools(
            restrictedSurface: null!,
            edge: null,
            conversation: "default/conv");

        var agentMap = agentTools.ToDictionary(static t => t.Name, static t => t.Description, StringComparer.Ordinal);

        var mcpMap = typeof(ScreenTools)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(method => (
                Tool: method.GetCustomAttribute<McpServerToolAttribute>(),
                Description: method.GetCustomAttribute<DescriptionAttribute>()))
            .Where(static entry => entry.Tool is not null)
            .ToDictionary(
                static entry => entry.Tool!.Name!,
                static entry => entry.Description?.Description ?? string.Empty,
                StringComparer.Ordinal);

        Assert.Equal(CanonicalScreenTools.All.Count, agentMap.Count);
        Assert.Equal(CanonicalScreenTools.All.Count, mcpMap.Count);

        foreach (var canonical in CanonicalScreenTools.All)
        {
            Assert.True(agentMap.TryGetValue(canonical.Name, out var agentDescription), $"AgentToolSet missing '{canonical.Name}'.");
            Assert.True(mcpMap.TryGetValue(canonical.Name, out var mcpDescription), $"ScreenTools missing '{canonical.Name}'.");

            Assert.Equal(canonical.Description, agentDescription);
            Assert.Equal(canonical.Description, mcpDescription);
        }
    }
}
