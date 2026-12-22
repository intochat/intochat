using System.Reflection;
using DigitalBrain;
using IntoChat.Neurons;
using IntoChat.Testing;
using IntoChat.Host.Configuration;
using IntoChat.Host.Modules;
using IntoChat.Kernel;
using IntoChat.Modules.Apps.Debugger;
using IntoChat.Modules.Apps.Trace;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.Apps.Tests.Unit;

// The debugger reads and the trace reader left the catalog as they were: the same two stateless neuron types under the same
// contracts, hosted wherever the catalog (`apps`) is hosted.
public sealed class DiagnosticsModuleOnTestOS
{
    private static readonly BrainId Owner = new("owner");

    [Fact]
    public void TheNeuronsKeepTheirTypeIdsAndKeys()
    {
        var neurons = typeof(WorkspaceModule).Assembly.GetTypes()
            .Select(type => (Type: type, Neuron: type.GetCustomAttribute<NeuronAttribute>(false)))
            .Where(pair => pair.Neuron is not null)
            .Select(pair => $"{pair.Neuron!.Type}|{pair.Type.IsDefined(typeof(StatelessNeuronAttribute), false)}|{pair.Type.FullName}")
            .Order(StringComparer.Ordinal).ToArray();

        Assert.Contains("creator.reads|True|IntoChat.Modules.Apps.Debugger.DebuggerReadsNeuron", neurons);
        Assert.Contains("trace.reader|True|IntoChat.Modules.Apps.Trace.TraceReaderNeuron", neurons);
        Assert.Equal("owner/creator.reads/creator/reads", IDebuggerReads.Key("owner").ToString());
        Assert.Equal("IntoChat.Modules.Apps.Debugger.IDebuggerReads", typeof(IDebuggerReads).FullName);
        // Stored in agent definitions by this full name.
        Assert.Equal("IntoChat.Modules.Apps.Trace.ITraceReader", typeof(ITraceReader).FullName);
        foreach (var contract in (Type[])[typeof(IDebuggerReads), typeof(ITraceReader), typeof(TraceEntry), typeof(TracePage), typeof(BrainTopology), typeof(ICompiledApps)])
        {
            Assert.Equal("IntoChat.Modules.Workspace.Contracts", contract.Assembly.GetName().Name);
        }
        Assert.Equal("unit", BrainTopologyNode.UnitRole);
        Assert.Equal("app", BrainTopologyNode.AppRole);
    }

    [Fact]
    public void TheModuleIsOnWhereverTheCatalogIs()
    {
        var workspace = Assert.Single(OperatingSystemModules.Modules, module => module.Id.ToString() == "workspace");

        Assert.Equal(typeof(WorkspaceModule), workspace.ModuleType);
        Assert.True(workspace.OwnsId("diagnostics"));
        Assert.True(workspace.OwnsId("apps"));
        Assert.True(OperatingSystemModules.DeclaresModule(workspace.ModuleType.Assembly));
        Assert.Contains(OperatingSystemModules.InProcessModules, module => module.ModuleType == typeof(WorkspaceModule));
        foreach (var topology in (string[])[IntoChatOSNames.TopologyLocal, IntoChatOSNames.TopologyLocalCloud, IntoChatOSNames.TopologyCloud])
        {
            Assert.DoesNotContain(LocalRunDefaults.EnabledKey("diagnostics"), LocalRunDefaults.For(topology).Keys);
            Assert.DoesNotContain(LocalRunDefaults.EnabledKey("apps"), LocalRunDefaults.For(topology).Keys);
        }
    }

    // The topology lists the compiled apps the catalog offers through ICompiledApps: those of the registered assemblies and of
    // the catalog's own, by key, title and role, without the OS services.
    [Fact]
    public async Task TheTopologyListsTheCompiledAppsTheCatalogOffers()
    {
        var inventory = new ModuleInventory([IntoChat.Apps.ShellModule.Descriptor]);
        ICompiledApps offered = new CompiledAppsList(inventory);
        var expected = inventory.ModuleAssemblies().Append(typeof(WorkspaceModule).Assembly).Distinct()
            .SelectMany(CompiledApps.Of)
            .Where(compiled => !ShippedApps.Services.Contains(compiled.Bundle.Name))
            .Select(compiled => new BrainTopologyNode(
                IntoChat.Host.Primitives.AppRef.Of(Owner, compiled.Bundle.Name).Key,
                compiled.Bundle.Manifest.Title is { Length: > 0 } title ? title : compiled.Bundle.Name,
                "app"))
            .ToArray();
        Assert.NotEmpty(expected);

        using var person = IntoChat.Tests.TestEdge.Authority.Enter(IntoChat.Tests.TestEdge.Authority.Person("owner", "owner", Owner));
        await using var os = TestHost.Local(options => options.Services = new ServiceCollection().AddSingleton(offered).BuildServiceProvider())
            .RegisterCatalog();
        var topology = await os.Get<IDebuggerReads>(IDebuggerReads.Key(Owner.Value)).Topology();

        Assert.Equal(expected, topology.Nodes.Where(node => node.Role == BrainTopologyNode.AppRole).ToArray());

        // A host without the catalog's services lists no compiled app.
        await using var bare = TestHost.Local().RegisterCatalog();
        Assert.DoesNotContain((await bare.Get<IDebuggerReads>(IDebuggerReads.Key(Owner.Value)).Topology()).Nodes, node => node.Role == BrainTopologyNode.AppRole);
    }

    [Fact]
    public void TraceReaderRedactsBearerAndApiKeysInPayloads()
    {
        var raw = """{"auth":"Bearer eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9","openai":"sk-proj-1234567890abcdef","github":"ghp_9876543210abcdef","safe":"hello"}""";
        var redacted = TraceReaderNeuron.Redact(raw);
        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-proj-1234567890abcdef", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("ghp_9876543210abcdef", redacted, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", redacted, StringComparison.Ordinal);
        Assert.Contains("\"safe\":\"hello\"", redacted, StringComparison.Ordinal);
    }
}
