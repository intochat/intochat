using System.Reflection;
using DigitalBrain.Modules;
using IntoChat.OS.Kernel;

namespace IntoChat.OS.Architecture.Tests.Unit;

// D-014/A7A: MCP is an additional transport, never a replacement for the neuron contracts and signals scripts
// call. The MCP module is itself a Plugins module (`McpModule`, id "mcp"); the script-facing contracts stay in
// the *.Contracts projects. With the MCP module left out of the kernel composition, the script-facing contract
// assemblies and their neurons are still present, and the MCP module declares only connector/tool needs.
public sealed class McpAdditiveFacts
{
    private const string McpModuleId = "mcp";

    private static readonly Assembly Plugins = Assembly.Load("IntoChat.OS.Core");

    [Fact]
    public void TheMcpModuleIsComposedFromThePluginsModuleNotAContractProject()
    {
        var mcp = Plugins.GetTypes().Single(static type => type.GetCustomAttribute<ModuleAttribute>()?.Id == McpModuleId);
        Assert.Same(Plugins, mcp.Assembly);
        Assert.Equal(McpModuleId, mcp.GetCustomAttribute<ModuleAttribute>()!.Id);

        // The MCP module lives in the implementation assembly; none of the script-facing contract projects carries
        // the module's connector/tool contracts as a separate parallel implementation.
        var contracts = ProductionArchitecture.Assemblies
            .Select(static assembly => assembly.GetName().Name!)
            .Where(static name => name.EndsWith(".Contracts", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain(Plugins.GetName().Name!, contracts);
        Assert.Contains("IntoChat.OS.Modules.Plugins.Contracts", contracts);
    }

    [Fact]
    public void ScriptContractsBindWithTheMcpModuleLeftOutOfTheComposition()
    {
        // The portable kernel composition without the MCP module: the script-facing contracts still exist and
        // the GitHub/Linear/Relate/Tasks contracts remain reachable by their contract assemblies.
        var modules = OperatingSystemModules.InProcessModules
            .Where(static module => !string.Equals(module.Id.Value, McpModuleId, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.NotEmpty(modules);
        Assert.DoesNotContain(modules, static module => string.Equals(module.Id.Value, McpModuleId, StringComparison.OrdinalIgnoreCase));

        var contractAssemblies = modules.Select(static module => module.Contracts).OfType<Assembly>().ToHashSet();
        Assert.Contains(typeof(IntoChat.OS.Modules.Microsoft.GitHub.IGitHubRepo).Assembly, contractAssemblies);
        Assert.Contains(typeof(IntoChat.OS.Modules.Linear.ILinearIssue).Assembly, contractAssemblies);
        Assert.Contains(typeof(IntoChat.OS.Modules.Apps.Tasks.ITasks).Assembly, contractAssemblies);
        Assert.Contains(typeof(IntoChat.OS.Modules.RelateDb.IRelateGraph).Assembly, contractAssemblies);
        Assert.Contains(typeof(IntoChat.OS.Modules.AI.Agents.IAgentAsk).Assembly, contractAssemblies);
    }

    [Fact]
    public void TheMcpModuleDeclaresOnlyConnectorAndToolNeeds()
    {
        var mcp = Plugins.GetTypes().Single(static type => type.GetCustomAttribute<ModuleAttribute>()?.Id == McpModuleId);
        var manifest = ModuleManifest.Of(mcp);
        Assert.DoesNotContain(manifest.Needs, static need => need.Kind is NeedKind.Reminders or NeedKind.State or NeedKind.Sandbox or NeedKind.Model);
        Assert.Contains(manifest.Needs, static need => need.Kind == NeedKind.Http && need.Name == "mcp");
    }

    [Fact]
    public void NoMcpModuleAssemblyIsReferencedByAScriptFacingContractProject()
    {
        foreach (var project in Repository.Projects.Values.Where(static p => p.Name.EndsWith(".Contracts", StringComparison.Ordinal)))
        {
            var references = Repository.References(project.Path).ToArray();
            Assert.DoesNotContain(references, static reference => reference.Contains("Mcp", StringComparison.OrdinalIgnoreCase)
                && !reference.EndsWith(".Contracts", StringComparison.Ordinal));
        }
    }
}
