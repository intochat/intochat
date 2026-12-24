using IntoChat.Behaviors;
using IntoChat.Sandbox;
using IntoChat.Sandbox.Wire;
using IntoChat.Software;
using Xunit;

namespace IntoChat.Tests.Integration.Sandbox;

public sealed class ScriptAndMcpHostingIntegrationFacts
{
    [Fact]
    public void DeclarativeManifest_RoundTripsScriptsAndMcpMetadata_WithoutKernelCompileCoupling()
    {
        var manifest = new SoftwareManifest(
            Id: new SoftwareId("artcraft", "figcraft"),
            Version: "1.0.0",
            Title: "FigCraft",
            Description: "Declarative ArtCraft studio manifest with .pe script and MCP hosting.",
            Scripts: [new ScriptDeclaration("fig", "scripts/fig.cs", ["chat.message.sent"])],
            ProvidesNeuronAliases: ["artcraft.fig"]);

        var json = SoftwareManifestCodec.SerializeManifest(manifest);
        var restored = SoftwareManifestCodec.DeserializeManifest(json);

        Assert.NotNull(restored);
        Assert.Equal(manifest.Id, restored.Id);
        Assert.Single(restored.Scripts);
        Assert.Equal("fig", restored.Scripts[0].Name);
        Assert.Contains("artcraft.fig", restored.ProvidesNeuronAliases);
    }

    [Fact]
    public void PeScript_CompilesAndVerifies_ForOutOfProcessSandboxDispatch()
    {
        var compiler = new SandboxScriptCompiler();
        var request = new CompileScriptWireRequest(
            ScriptId: "mcp-bridge-script",
            CSharpSource: """
                using System.Threading.Tasks;
                using IntoChat.Behaviors;

                public static class McpBridgeScript
                {
                    public static Task DispatchAsync(IBehaviorTopology topology)
                        => topology.PatchAsync(new SynapsePatchRequest(
                            "mcp-dispatch-1",
                            "mcp.bridge",
                            "behavior.host",
                            "mcp.tool.invoked",
                            0.95f));
                }
                """,
            AdmittedReferenceDirectory: AppContext.BaseDirectory);

        var result = compiler.Compile(request);

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.NotEmpty(result.AssemblyBytes);
        Assert.False(string.IsNullOrWhiteSpace(result.Sha256));
    }
}
