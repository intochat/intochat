using System.Reflection;
using System.Xml.Linq;
using IntoChat.Contracts;
using IntoChat.Sandbox;

namespace IntoChat.Architecture.Tests.Unit;

public sealed class ContractBoundaryFacts
{
    private const string SolutionFile = "IntoChat.slnx";

    private static readonly string[] BoundedContextImplementations =
    [
        "IntoChat.Chat",
        "IntoChat.Memory",
        "IntoChat.Knowledge",
        "IntoChat.Ino",
    ];

    [Fact]
    public void EveryContractsAssemblyDeclaresContractsHostAndHasZeroForbiddenReferences()
    {
        var root = FindRepoRoot();
        var contractsCsprojs = Directory.EnumerateFiles(Path.Combine(root, "software"), "*.Contracts.csproj", SearchOption.AllDirectories)
            .Where(static p => !IsBuildArtifact(p))
            .ToList();

        Assert.NotEmpty(contractsCsprojs);

        foreach (var csproj in contractsCsprojs)
        {
            var doc = XDocument.Load(csproj);
            var hasContractsHost = doc.Descendants("IntoChatOSContractsHost")
                .Any(static e => string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase));
            Assert.True(hasContractsHost, $"{Path.GetRelativePath(root, csproj)} must declare <IntoChatOSContractsHost>true</IntoChatOSContractsHost>.");
        }

        var contractAssemblies = ProductionArchitecture.Assemblies
            .Where(static a => a.GetName().Name?.EndsWith(".Contracts", StringComparison.Ordinal) == true)
            .ToList();

        Assert.NotEmpty(contractAssemblies);

        string[] forbiddenRefs =
        [
            "DigitalBrain.Runtime.Orleans",
            "Npgsql",
            "Microsoft.EntityFrameworkCore",
            "Ambystech.Relate",
            "IntoChat.OS",
            "IntoChat.Kernel",
            "IntoChat.Orleans",
            "IntoChat.Software",
            "IntoChat.Postgres",
            "IntoChat.Relate",
            "IntoChat.Chat",
            "IntoChat.Memory",
            "IntoChat.Marketplace",
            "IntoChat.UI.Host",
            "IntoChat.Knowledge",
            "IntoChat.Ino",
        ];

        foreach (var asm in contractAssemblies)
        {
            var asmName = asm.GetName().Name!;
            var metadata = asm.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(static m => string.Equals(m.Key, "IntoChat.ContractsHost", StringComparison.Ordinal));
            Assert.Equal("true", metadata?.Value);

            var refs = asm.GetReferencedAssemblies().Select(static r => r.Name ?? string.Empty).ToList();
            foreach (var bad in forbiddenRefs)
            {
                Assert.DoesNotContain(refs, r => r.Equals(bad, StringComparison.OrdinalIgnoreCase));
            }

            foreach (var type in asm.GetExportedTypes())
            {
                Assert.DoesNotContain(
                    type.GetInterfaces(),
                    static iface => string.Equals(iface.Name, "IGrainWithStringKey", StringComparison.Ordinal));
            }
        }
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

        // Path traversal must be rejected.
        Assert.False(PeAssemblyVerifier.IsTrustedAdmittedContractAssembly("..\\IntoChat.Chat.Contracts", AppContext.BaseDirectory));

        // Non-restricted admitted contract in trusted directory must be allowed.
        Assert.True(PeAssemblyVerifier.IsTrustedAdmittedContractAssembly("IntoChat.Chat.Contracts", AppContext.BaseDirectory));

        // Verify PeAssemblyVerifier source retains forbidden core type / member blocking.
        var root = FindRepoRoot();
        var verifierSource = File.ReadAllText(Path.Combine(root, "os", "IntoChat.OS", "Sandbox", "PeAssemblyVerifier.cs"));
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
