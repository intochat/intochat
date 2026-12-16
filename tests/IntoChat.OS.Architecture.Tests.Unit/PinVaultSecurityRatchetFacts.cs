using System.Reflection;
using ArchUnitNET.Fluent;
using ArchUnitNET.xUnitV3;
using DigitalBrain.Contracts;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Architecture.Tests.Unit;

public sealed class PinVaultSecurityRatchetFacts
{
    private static readonly string[] ForbiddenMcpToolLiterals =
    [
        "pin-vault get",
        "PIN_VAULT_WRAP",
        "--unwrap",
        "--custody-wrap",
        "CustodyEnvelopeWrapper",
        "PinnedSecretReceiverVault",
        "PinVaultCliLauncher",
        "PinVaultReceiverServer",
        "PinVaultReceiverClient",
    ];

    private static readonly string[] ForbiddenContractSecretMemberNames =
    [
        "Value",
        "Secret",
        "Token",
        "Password",
        "Ciphertext",
        "Plaintext",
        "Note",
        "Receiver",
        "ReceiverCommand",
        "Pin",
    ];

    [Fact]
    public void McpToolsNeverReferencePinVaultGetUnwrapOrRawSecretExtraction()
    {
        var toolsDir = Path.Combine(Repository.ProjectNamed("IntoChat.OS.Kernel").Directory, "Mcp", "Tools");
        Assert.True(Directory.Exists(toolsDir), $"Expected Kernel MCP tools directory at {toolsDir}");

        var textOffenders = new List<string>();
        foreach (var file in Repository.SourceFiles(toolsDir, "*.cs"))
        {
            var text = File.ReadAllText(file);
            foreach (var forbidden in ForbiddenMcpToolLiterals)
            {
                if (text.Contains(forbidden, StringComparison.OrdinalIgnoreCase))
                {
                    textOffenders.Add($"{Repository.Relative(file)} contains '{forbidden}'");
                }
            }
        }

        Assert.True(
            textOffenders.Count == 0,
            "MCP tool source files must never reference pin-vault get, --unwrap, or raw PinVault custody/receiver types:\n"
            + string.Join('\n', textOffenders));

        var mcpToolTypes = ProductionArchitecture.Types
            .Where(static t => t.IsDefined(typeof(McpServerToolTypeAttribute), inherit: false)
                || t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Any(static m => m.IsDefined(typeof(McpServerToolAttribute), inherit: false)))
            .ToArray();

        if (mcpToolTypes.Length > 0)
        {
            var architecture = ProductionArchitecture.Graph.Value;
            ArchRuleDefinition.Types().That().Are(mcpToolTypes)
                .Should().NotDependOnAny(ArchRuleDefinition.Types().That().Are(
                    typeof(CustodyEnvelopeWrapper),
                    typeof(PinnedSecretReceiverVault),
                    typeof(PinVaultCliLauncher),
                    typeof(PinVaultReceiverServer),
                    typeof(PinVaultReceiverClient)))
                .Because("MCP tools must never touch PinVault secret extraction or custody wrapping primitives")
                .Check(architecture);
        }
    }

    [Fact]
    public void CoreToolAndPublicContractsNeverExposePinVaultExtractionOrRawSecretValues()
    {
        var coreToolOffenders = new List<string>();
        foreach (var type in ProductionArchitecture.Types)
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (!method.IsDefined(typeof(CoreToolAttribute), inherit: false))
                {
                    continue;
                }

                if (method.Name.Contains("PinVault", StringComparison.OrdinalIgnoreCase)
                    || method.Name.Contains("Unwrap", StringComparison.OrdinalIgnoreCase))
                {
                    coreToolOffenders.Add($"{type.FullName}.{method.Name}");
                }

                foreach (var param in method.GetParameters())
                {
                    if (param.ParameterType.FullName?.Contains("PinVault", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        coreToolOffenders.Add($"{type.FullName}.{method.Name}({param.ParameterType.Name} {param.Name})");
                    }
                }

                if (method.ReturnType.FullName?.Contains("PinVault", StringComparison.OrdinalIgnoreCase) == true)
                {
                    coreToolOffenders.Add($"{type.FullName}.{method.Name} -> {method.ReturnType.Name}");
                }
            }
        }

        Assert.True(
            coreToolOffenders.Count == 0,
            "[CoreTool] contracts must never expose PinVault secret extraction or unwrap operations:\n"
            + string.Join('\n', coreToolOffenders));

        var contractTypes = ProductionArchitecture.Assemblies
            .Where(ContractRing.IsContractAssembly)
            .SelectMany(static a => a.GetTypes())
            .Where(static t => (t.IsPublic || t.IsNestedPublic) && t.Name.Contains("PinVault", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Assert.Contains(typeof(PinVaultEntryMeta), contractTypes);
        Assert.Contains(typeof(PinVaultStatusSnapshot), contractTypes);

        var secretMemberOffenders = new List<string>();
        foreach (var type in contractTypes)
        {
            foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                if (ForbiddenContractSecretMemberNames.Contains(prop.Name, StringComparer.OrdinalIgnoreCase))
                {
                    secretMemberOffenders.Add($"{type.FullName}.{prop.Name}");
                }
            }

            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                if (ForbiddenContractSecretMemberNames.Contains(field.Name, StringComparer.OrdinalIgnoreCase))
                {
                    secretMemberOffenders.Add($"{type.FullName}.{field.Name}");
                }
            }
        }

        Assert.True(
            secretMemberOffenders.Count == 0,
            "Public PinVault contract types must carry zero-secret metadata only:\n"
            + string.Join('\n', secretMemberOffenders));
    }
}
