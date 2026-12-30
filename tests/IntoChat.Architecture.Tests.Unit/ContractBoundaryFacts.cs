using System.Reflection;
using IntoChat.Sdk.Sandbox;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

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

    private static readonly Lazy<MetadataReference[]> TrustedPlatformReferences = new(static () =>
    {
        var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
        if (string.IsNullOrWhiteSpace(tpa))
        {
            return [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)];
        }

        return tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(static path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray();
    });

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
    public void PeAssemblyVerifierEnforcesRestrictedContractsAndNamespaceIsolation()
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

        // Benign in-memory compiled assembly must pass verification.
        var benignPe = CompileInMemory(
            "BenignFixture",
            """
            namespace Benign.Fixture;
            public sealed class Calculator
            {
                public int Add(int a, int b) => a + b;
            }
            """);
        Assert.Empty(PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(benignPe));
    }

    [Theory]
    [InlineData("System.AppDomain", "public object Probe() => System.AppDomain.CurrentDomain;")]
    [InlineData("System.Reflection.Assembly", "public object Probe() => System.Reflection.Assembly.GetExecutingAssembly();")]
    [InlineData("System.Runtime.CompilerServices.Unsafe", "public int Probe() => System.Runtime.CompilerServices.Unsafe.SizeOf<int>();")]
    [InlineData("System.Runtime.InteropServices.Marshal", "public int Probe() => System.Runtime.InteropServices.Marshal.SizeOf<int>();")]
    [InlineData("System.Runtime.InteropServices.GCHandle", "public object Probe(object o) => System.Runtime.InteropServices.GCHandle.Alloc(o);")]
    [InlineData("System.Runtime.InteropServices.NativeLibrary", "public bool Probe() => System.Runtime.InteropServices.NativeLibrary.TryLoad(\"nonexistent\", out _);")]
    [InlineData("System.Runtime.Loader.AssemblyLoadContext", "public object Probe() => System.Runtime.Loader.AssemblyLoadContext.Default;")]
    [InlineData("System.Diagnostics.Process", "public object Probe() => System.Diagnostics.Process.GetCurrentProcess();")]
    [InlineData("System.Net.Http.HttpClient", "public object Probe() => new System.Net.Http.HttpClient();")]
    public void PeAssemblyVerifierRejectsForbiddenCoreTypesBehaviorally(string forbiddenType, string memberBody)
    {
        var source = $$"""
            namespace Sandbox.ForbiddenProbe;
            public sealed class ProbeType
            {
                {{memberBody}}
            }
            """;

        var peBytes = CompileInMemory("ForbiddenProbe_" + forbiddenType.Replace('.', '_'), source);
        var errors = PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(peBytes);

        Assert.Contains(errors, error => error.Contains(forbiddenType, StringComparison.Ordinal));
    }

    [Fact]
    public void PeAssemblyVerifierRejectsAssembliesMarkedWithRestrictedContractAttributeBehaviorally()
    {
        var tempDir = Directory.CreateTempSubdirectory("intochat-pe-verifier-");
        try
        {
            var sandboxRef = MetadataReference.CreateFromFile(typeof(IntoChatOSRestrictedContractAttribute).Assembly.Location);

            var admittedPe = CompileInMemory(
                "Fixture.Admitted.Contracts",
                """
                using System.Reflection;
                [assembly: AssemblyMetadata("IntoChat.ContractsHost", "true")]
                namespace Fixture.Admitted;
                public interface IAdmittedMarker;
                """,
                sandboxRef);
            File.WriteAllBytes(Path.Combine(tempDir.FullName, "Fixture.Admitted.Contracts.dll"), admittedPe);
            Assert.True(PeAssemblyVerifier.IsTrustedAdmittedContractAssembly("Fixture.Admitted.Contracts", tempDir.FullName));

            var restrictedPe = CompileInMemory(
                "Fixture.Restricted.Contracts",
                """
                using System.Reflection;
                using IntoChat.Sdk.Sandbox;
                [assembly: AssemblyMetadata("IntoChat.ContractsHost", "true")]
                [assembly: IntoChatOSRestrictedContract("test-only restriction")]
                namespace Fixture.Restricted;
                public interface IRestrictedMarker;
                """,
                sandboxRef);
            File.WriteAllBytes(Path.Combine(tempDir.FullName, "Fixture.Restricted.Contracts.dll"), restrictedPe);
            Assert.False(PeAssemblyVerifier.IsTrustedAdmittedContractAssembly("Fixture.Restricted.Contracts", tempDir.FullName));
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private static byte[] CompileInMemory(string assemblyName, string source, params MetadataReference[] extraReferences)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(source);
        var compilation = CSharpCompilation.Create(
            assemblyName,
            [syntaxTree],
            TrustedPlatformReferences.Value.Concat(extraReferences),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));

        using var ms = new MemoryStream();
        var emitResult = compilation.Emit(ms);
        Assert.True(
            emitResult.Success,
            $"In-memory Roslyn compilation failed for {assemblyName}:\n"
            + string.Join('\n', emitResult.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error)));
        return ms.ToArray();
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
