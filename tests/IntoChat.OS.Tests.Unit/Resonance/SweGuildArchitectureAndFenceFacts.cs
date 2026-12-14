using IntoChat.OS.Modules.Workspace.DevBox;
using IntoChat.SoftwareEngineering.Contracts;

namespace IntoChat.OS.Tests.Unit.Resonance;

/// <summary>
/// Zero-mock unit facts for the Autonomous Node-GI Software Engineering Guild (<see cref="ISweGuild"/>):
/// Living Architecture Atlas hotspot scanning, <c>OwnedPaths</c> path-fence enforcement, and
/// <see cref="SweGuildNeuron.EnforceDisjointWaveDependencies"/> parallel wave safety.
/// </summary>
public sealed class SweGuildArchitectureAndFenceFacts
{
    [Theory]
    [InlineData("src/Modules/AI/Memory/MemoryNeuron.cs", "src/Modules/AI/Memory", true)]
    [InlineData("src/Modules/AI/Memory/MemoryNeuron.cs", "src/Modules/AI/Memory/MemoryNeuron.cs", true)]
    [InlineData("src/Modules/AI/Memory/MemoryNeuron.cs", "src/Modules/AI/Resonance", false)]
    [InlineData("tests/IntoChat.OS.Tests.Unit/Memory/RrfFacts.cs", "tests/IntoChat.OS.Tests.Unit/Memory/BatchFacts.cs", false)]
    public void PathsOverlap_DetectsExactAndPrefixOverlapsOnly(string pathA, string pathB, bool expectedOverlap)
    {
        Assert.Equal(expectedOverlap, SweGuildArchitectureAtlas.PathsOverlap([pathA], [pathB]));
    }

    [Fact]
    public void IsPathInsideFence_AllowsOwnedFilesAndBlocksEscapes()
    {
        string[] fence = ["src/Modules/AI/Memory/VectorMemoryIndex.cs", "tests/IntoChat.OS.Tests.Unit/Memory"];

        Assert.True(SweGuildArchitectureAtlas.IsPathInsideFence("src/Modules/AI/Memory/VectorMemoryIndex.cs", fence));
        Assert.True(SweGuildArchitectureAtlas.IsPathInsideFence("tests/IntoChat.OS.Tests.Unit/Memory/RrfFusionFacts.cs", fence));
        Assert.False(SweGuildArchitectureAtlas.IsPathInsideFence("src/Modules/AI/Memory/MemoryNeuron.cs", fence));
        Assert.False(SweGuildArchitectureAtlas.IsPathInsideFence("src/IntoChat.OS.Kernel/Program.cs", fence));
    }

    [Fact]
    public void EnforceDisjointWaveDependencies_SerializesOverlappingSlicesWhileKeepingDisjointSlicesParallel()
    {
        SweGuildSlicePlan[] raw =
        [
            new("slice-1", "Extract RRF policy", "Pure RRF math", ["src/Modules/AI/Memory/VectorMemoryIndex.cs"], [], false, null, []),
            new("slice-2", "Batch writer facts", "Unit tests", ["tests/IntoChat.OS.Tests.Unit/Memory/MemoryBatchWriterFacts.cs"], [], false, null, []),
            new("slice-3", "Follow-up index cleanup", "Touches same index file", ["src/Modules/AI/Memory/VectorMemoryIndex.cs"], [], false, null, []),
        ];

        var scheduled = SweGuildNeuron.EnforceDisjointWaveDependencies(raw);

        Assert.Empty(scheduled[0].DependsOnSliceIds);
        Assert.Empty(scheduled[1].DependsOnSliceIds); // Disjoint from slice-1 -> runs in parallel Wave 1!
        Assert.Contains("slice-1", scheduled[2].DependsOnSliceIds); // Overlaps slice-1 -> automatically serialized to Wave 2!
    }
}
