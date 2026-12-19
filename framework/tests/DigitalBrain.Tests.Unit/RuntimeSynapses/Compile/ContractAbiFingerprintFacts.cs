using DigitalBrain.Runtime.Synapses;
using DigitalBrain.Units;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DigitalBrain.Runtime.Synapses.Tests.Unit.Compile;

public sealed class ContractAbiFingerprintFacts
{
    [Fact]
    public void ChangedContractAbiProducesANewBuildHashAndUnchangedAbiReusesTheCache()
    {
        var references = ReferenceSet.FromDefaultContext();
        var source = new SynapseSource("Me.Abifact", new Dictionary<string, string> { ["Budget.cs"] = SynapseCompilerFacts.Budget }, null);

        var baseline = new SynapseCompiler(references).Compile(source);
        Assert.True(baseline.Success, string.Join("\n", baseline.Diagnostics));
        Assert.Equal(64, baseline.ContractAbiHash.Length);

        var v1Path = ContractAssembly("public interface IThing { string Name(); }");
        var v2Path = ContractAssembly("public interface IThing { int Size(); }");
        try
        {
            var first = AssertContractV1Hash(references, source, baseline, v1Path);
            AssertContractV2ChangesHash(references, source, v1Path, v2Path, first);
        }
        finally
        {
            File.Delete(v1Path);
            File.Delete(v2Path);
        }
    }

    private static SynapseBuild AssertContractV1Hash(ReferenceSet references, SynapseSource source, SynapseBuild baseline, string v1Path)
    {
        var v1 = new SynapseCompiler(WithContract(references, v1Path));
        var first = v1.Compile(source);
        Assert.True(first.Success, string.Join("\n", first.Diagnostics));
        Assert.Same(first, v1.Compile(source));
        Assert.Equal(1, v1.Emits);
        Assert.NotEqual(baseline.ContractAbiHash, v1.ContractAbiHash);
        Assert.NotEqual(baseline.Hash, first.Hash);
        Assert.EndsWith(first.Hash[..8], first.AssemblyName, StringComparison.Ordinal);
        return first;
    }

    private static void AssertContractV2ChangesHash(ReferenceSet references, SynapseSource source, string v1Path, string v2Path, SynapseBuild first)
    {
        var v2 = new SynapseCompiler(WithContract(references, v2Path));
        var changed = v2.Compile(source);
        Assert.True(changed.Success, string.Join("\n", changed.Diagnostics));
        Assert.NotEqual(first.ContractAbiHash, v2.ContractAbiHash);
        Assert.NotEqual(first.Hash, changed.Hash);
        Assert.Equal(first.Hash, new SynapseCompiler(WithContract(references, v1Path)).Compile(source).Hash);
    }

    [Fact]
    public void AFreshBuildRequiresNoRebuildReasonAndTheCurrentAbiAndALegacyImageIsStale()
    {
        var image = new BuildImage(new BuildRef("Me.Test", "h1"), "TestAsm", [1], [2], "abi-1");
        var build = new StoredBuild(image, new Dictionary<string, string>(), null, [], new Dictionary<string, string>());

        Assert.True(build.IsFreshFor("abi-1"));
        Assert.Null(build.StaleAgainst("abi-1"));
        Assert.False(build.IsFreshFor("abi-2"));
        Assert.Equal(StoredBuild.ContractAbiChanged, build.StaleAgainst("abi-2"));

        var refused = build with { RebuildReason = "banned api" };
        Assert.False(refused.IsFreshFor("abi-1"));
        Assert.Equal("banned api", refused.StaleAgainst("abi-1"));

        var legacy = build with { Image = image with { ContractAbiHash = null } };
        Assert.False(legacy.IsFreshFor("abi-1"));
        Assert.Equal(StoredBuild.ContractAbiChanged, legacy.StaleAgainst("abi-1"));
    }

    [Fact]
    public void MarkingStaleSetsTheContractAbiReasonOnceOnTheLiveBuild()
    {
        var image = new BuildImage(new BuildRef("Me.Test", "h1"), "TestAsm", [1], [2], "abi-1");
        var build = new StoredBuild(image, new Dictionary<string, string>(), null, [], new Dictionary<string, string>());
        var state = new DeploymentState(Live: build, Staged: null, At: DateTimeOffset.UtcNow);

        var marked = state.MarkStale("abi-2");
        Assert.NotNull(marked);
        Assert.Equal(StoredBuild.ContractAbiChanged, marked.Value.Reason);
        Assert.Equal(StoredBuild.ContractAbiChanged, marked.Value.State.Live!.RebuildReason);

        var again = marked.Value.State.MarkStale("abi-2");
        Assert.NotNull(again);
        Assert.Equal(StoredBuild.ContractAbiChanged, again.Value.Reason);
        Assert.Same(marked.Value.State, again.Value.State);

        Assert.Null(new DeploymentState(Live: build, Staged: null, At: DateTimeOffset.UtcNow).MarkStale("abi-1"));
        Assert.Null(new DeploymentState().MarkStale("abi-2"));
    }

    private static ReferenceSet WithContract(ReferenceSet references, string path) =>
        new([.. references.References, MetadataReference.CreateFromFile(path)]);

    private static string ContractAssembly(string source)
    {
        var path = Path.Combine(Path.GetTempPath(), $"Contoso.Test.Contracts.{Guid.NewGuid():N}.dll");
        var compilation = CSharpCompilation.Create(
            "Contoso.Test.Contracts",
            [CSharpSyntaxTree.ParseText("namespace Contoso.Test.Contracts;\n\n" + source)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true));
        var emitted = compilation.Emit(path);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));
        return path;
    }
}
