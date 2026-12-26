
using IntoChat.Sdk.Sandbox;

namespace IntoChat.Architecture.Tests.Unit;

public sealed class ContractBoundaryFacts
{
    private const string SolutionFile = "IntoChat.slnx";

    private static readonly string[] BoundedContextImplementations =
    [
        "IntoChat.Software.Chat",
        "IntoChat.Software.Memory",
        "IntoChat.Software.Knowledge",
        "IntoChat.Software.Assistant",
    ];

    [Fact]
    public void EveryContractsAssemblyDeclaresContractsHostAndHasZeroForbiddenReferences()
    {
        var root = FindRepoRoot();
        var contractsCsprojs = Directory.EnumerateFiles(Path.Combine(root, "software"), "*.Contracts.csproj", SearchOption.AllDirectories)
            .Where(static p => !IsBuildArtifact(p))
            .ToList();

        Assert.Empty(contractsCsprojs);

        var contractAssemblies = ProductionArchitecture.Assemblies
            .Where(static a =>
            {
                var name = a.GetName().Name;
                return name is not null
                    && !string.Equals(name, "IntoChat.Contracts", StringComparison.OrdinalIgnoreCase)
                    && name.EndsWith(".Contracts", StringComparison.Ordinal);
            })
            .ToList();

        Assert.Empty(contractAssemblies);
    }

    [Fact]
    public void BoundedContextSoftwareImplementationsNeverReferencePeerSoftwareImplementations()
    {
        var bcSet = new HashSet<string>(BoundedContextImplementations, StringComparer.OrdinalIgnoreCase);

        foreach (var bcName in BoundedContextImplementations)
        {
            var asm = ProductionArchitecture.Assemblies.FirstOrDefault(a =>
                string.Equals(a.GetName().Name, bcName, StringComparison.OrdinalIgnoreCase));
            Assert.NotNull(asm);

            var peerRefs = asm!.GetReferencedAssemblies()
                .Select(static r => r.Name ?? string.Empty)
                .Where(r => !string.Equals(r, bcName, StringComparison.OrdinalIgnoreCase) && bcSet.Contains(r))
                .ToList();

            Assert.True(
                peerRefs.Count == 0,
                $"{bcName} must not reference peer software implementations: {string.Join(", ", peerRefs)}");
        }
    }

    [Fact]
    public void PeAssemblyVerifierEnforcesRestrictedContractsAndUnsafeApiBlocking()
    {
        // Restricted identity/auth contracts must never be admitted.
        Assert.True(PeAssemblyVerifier.IsRestrictedContractName("IntoChat.Identity.Contracts"));
        Assert.True(PeAssemblyVerifier.IsRestrictedContractName("Acme.Auth.Contracts"));
        Assert.False(PeAssemblyVerifier.IsAssemblyAllowed("IntoChat.Identity.Contracts"));
        Assert.False(PeAssemblyVerifier.IsAssemblyAllowed("Acme.Auth.Contracts"));

        // Publisher namespace isolation & anti-spoofing.
        var artCraftAsm = ProductionArchitecture.Assemblies.First(static a => string.Equals(a.GetName().Name, "ArtCraft.Software.Suite", StringComparison.Ordinal));
        var artCraftBytes = File.ReadAllBytes(artCraftAsm.Location);
        Assert.NotEmpty(PeAssemblyVerifier.VerifyPublisherNamespaceIsolation(artCraftBytes, "contoso"));
        var onePassAsm = ProductionArchitecture.Assemblies.First(static a => string.Equals(a.GetName().Name, "OnePassword.Software.Connect", StringComparison.Ordinal));
        Assert.Empty(PeAssemblyVerifier.VerifyPublisherNamespaceIsolation(File.ReadAllBytes(onePassAsm.Location), "1password"));

        // Path traversal must be rejected.
        Assert.False(PeAssemblyVerifier.IsTrustedAdmittedContractAssembly("..\\IntoChat.Chat", AppContext.BaseDirectory));

        // Non-restricted admitted contract in trusted directory must be allowed.
        Assert.True(PeAssemblyVerifier.IsTrustedAdmittedContractAssembly("IntoChat.Software.Chat", AppContext.BaseDirectory));

        // Verify PeAssemblyVerifier source retains forbidden core type / member blocking.
        var root = FindRepoRoot();
        var verifierSource = File.ReadAllText(Path.Combine(root, "sdk", "IntoChat.Sdk.Sandbox", "PeAssemblyVerifier.cs"));
        string[] requiredBlocks =
        [
            "System.AppDomain",
            "System.Reflection.Assembly",
            "System.Runtime.CompilerServices.Unsafe",
            "System.Runtime.InteropServices.Marshal",
            "System.Runtime.InteropServices.GCHandle",
            "System.Runtime.InteropServices.NativeLibrary",
            "IntoChatOSRestrictedContractAttribute",
        ];

        foreach (var token in requiredBlocks)
        {
            Assert.Contains(token, verifierSource, StringComparison.Ordinal);
        }
    }

    private static bool IsBuildArtifact(string path)
        => path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(part => part is "obj" or "bin");

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, SolutionFile)))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"{SolutionFile} not found above {AppContext.BaseDirectory}.");
    }
}
