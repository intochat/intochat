using System.Reflection;
using IntoChat.Sandbox.Wire;
using Xunit;

namespace IntoChat.Tests.Unit.Contracts;

public sealed class ContractsBoundaryFacts
{
    private static readonly string[] ContractAssemblyNames =
    [
        "IntoChat.Relate.Contracts",
        "IntoChat.Memory.Contracts",
        "IntoChat.Knowledge.Contracts",
        "IntoChat.Chat.Contracts",
        "IntoChat.Behaviors.Contracts",
        "IntoChat.Assistant.Contracts",
    ];

    [Fact]
    public void SdkWire_exposes_sandbox_wire_json_context_for_cloud_parity()
    {
        Assert.NotNull(SandboxWireJsonContext.Default.DeployAppRequest);
        Assert.NotNull(SandboxWireJsonContext.Default.DispatchAppRequest);
        Assert.NotNull(SandboxWireJsonContext.Default.UnloadAppRequest);
        Assert.NotNull(SandboxWireJsonContext.Default.CompileScriptWireRequest);
        Assert.NotNull(SandboxWireJsonContext.Default.EvaluateRuleWireRequest);
        Assert.NotNull(SandboxWireJsonContext.Default.VerifySkillWireRequest);
    }

    [Fact]
    public void Contract_assemblies_declare_contracts_host_metadata_and_avoid_grain_leakage()
    {
        foreach (var name in ContractAssemblyNames)
        {
            var path = Path.Combine(AppContext.BaseDirectory, name + ".dll");
            if (!File.Exists(path))
            {
                continue;
            }

            var asm = Assembly.LoadFrom(path);
            var isContractsHost = asm.GetCustomAttributes<AssemblyMetadataAttribute>()
                .Any(a => string.Equals(a.Key, "IntoChat.ContractsHost", StringComparison.Ordinal)
                    && string.Equals(a.Value, "true", StringComparison.OrdinalIgnoreCase));
            Assert.True(isContractsHost, $"{name} must declare [AssemblyMetadata(\"IntoChat.ContractsHost\", \"true\")].");

            var refs = asm.GetReferencedAssemblies().Select(r => r.Name).ToArray();
            Assert.DoesNotContain("DigitalBrain.Runtime.Orleans", refs, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain("IntoChat.OS", refs, StringComparer.OrdinalIgnoreCase);
        }
    }
}
