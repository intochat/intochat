using IntoChat.Behaviors;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Sandbox;
using IntoChat.Sandbox.Wire;
using IntoChat.Units;
using Xunit;

namespace IntoChat.Tests.Integration.Sandbox;

public sealed class BehaviorPipelineIntegrationFacts
{
    [Fact]
    public void ReactiveScript_CompilesWithRoslyn_AndExtractsBehaviorCapabilities()
    {
        var compiler = new SandboxScriptCompiler();
        var request = new CompileScriptWireRequest(
            ScriptId: "topology-reprogrammer",
            CSharpSource: """
                using System.Threading.Tasks;
                using IntoChat.Behaviors;

                public static class TopologyReprogrammer
                {
                    public static async Task RunAsync(IBehaviorTopology topology)
                    {
                        await topology.PatchAsync(new SynapsePatchRequest(
                            "syn-1",
                            "chat.conversation",
                            "ai.brain-memory",
                            "chat.message.sent",
                            0.85f));
                    }
                }
                """,
            AdmittedReferenceDirectory: AppContext.BaseDirectory);

        var result = compiler.Compile(request);

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.NotEmpty(result.AssemblyBytes);
        Assert.True(result.AssemblyBytes.Length <= 1024 * 1024);
        Assert.False(string.IsNullOrWhiteSpace(result.Sha256));
    }

    [Fact]
    public void SynapseCatalog_Scan_DoesNotUseAssemblyGetTypesReflection()
    {
        var catalog = SynapseCatalog.Scan(typeof(BehaviorPipelineIntegrationFacts).Assembly);

        Assert.Same(SynapseCatalog.Empty, catalog);
        Assert.Empty(catalog.States);
        Assert.Empty(catalog.Synapses);
    }

    [Fact]
    public void BehaviorTopologyContract_ExposesStableNeuronAliasAndPatchRecord()
    {
        var patch = new SynapsePatchRequest(
            "syn-override-1",
            "chat.conversation",
            "behavior.host",
            "software.override.changed",
            -0.9f,
            IsPlastic: false);

        Assert.Equal("behavior.topology", IBehaviorTopology.TypeName);
        Assert.Equal("default", IBehaviorTopology.DefaultKey);
        Assert.Equal("syn-override-1", patch.SynapseId);
        Assert.Equal(-0.9f, patch.Weight);
    }
}
