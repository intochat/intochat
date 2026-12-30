using Microsoft.Agents.AI;

namespace IntoChat.Architecture.Tests.Unit;

public sealed class AiPerceptionAndToolBeltRatchetFacts
{
    [Fact]
    public void CapabilityBeltAndUnfilteredOsCapabilityContextProviderAreDeleted()
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        Assert.False(File.Exists(Path.Combine(root, "software", "intochat", "assistant", "Internal", "Tools", "CapabilityBelt.cs")));
        Assert.False(File.Exists(Path.Combine(root, "software", "intochat", "assistant", "Internal", "Tools", "OsCapabilityContextProvider.cs")));

        Assert.DoesNotContain(
            ProductionArchitecture.Types,
            static t => string.Equals(t.Name, "CapabilityBelt", StringComparison.Ordinal)
                || string.Equals(t.Name, "OsCapabilityContextProvider", StringComparison.Ordinal));

        var provider = ProductionArchitecture.Types.FirstOrDefault(static t =>
            string.Equals(t.Name, "CapabilityRoutingContextProvider", StringComparison.Ordinal));
        Assert.NotNull(provider);
        Assert.True(typeof(AIContextProvider).IsAssignableFrom(provider));
    }

    [Fact]
    public void PerceptionSoftwareHasZeroPeerSoftwareReferencesZeroCudaAndZeroGplEspeak()
    {
        var perceptionAsm = ProductionArchitecture.Assemblies.FirstOrDefault(static a =>
            string.Equals(a.GetName().Name, "IntoChat.Software.Perception", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(perceptionAsm);

        var refs = perceptionAsm!.GetReferencedAssemblies().Select(static r => r.Name ?? string.Empty).ToArray();
        Assert.DoesNotContain(refs, static r => r.Contains(".Software.", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, static r => string.Equals(r, "IntoChat.OS", StringComparison.OrdinalIgnoreCase));

        var root = ArchitectureSourceScanner.FindRepoRoot();
        var perceptionDir = Path.Combine(root, "software", "intochat", "perception");
        foreach (var file in Directory.EnumerateFiles(perceptionDir, "*.cs", SearchOption.AllDirectories))
        {
            if (ArchitectureSourceScanner.IsIgnoredPath(file))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            Assert.DoesNotContain("AppendExecutionProvider_CUDA", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("espeak-ng", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void MascotLottieAssetsHaveZeroLegacyPerMoodJsonFilesAndRespect50KbBudget()
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        var mascotsDir = Path.Combine(root, "ui", "assets", "lottie", "mascots");
        Assert.True(Directory.Exists(mascotsDir));

        var legacyJsonFiles = Directory.EnumerateFiles(mascotsDir, "*_*.json", SearchOption.AllDirectories).ToArray();
        Assert.Empty(legacyJsonFiles);

        var lottieFiles = Directory.EnumerateFiles(mascotsDir, "*.lottie", SearchOption.AllDirectories).ToArray();
        Assert.True(lottieFiles.Length >= 10, $"Expected at least 10 mascot .lottie bundles, found {lottieFiles.Length}.");
        foreach (var file in lottieFiles)
        {
            var size = new FileInfo(file).Length;
            Assert.True(size <= 51_200, $"{Path.GetFileName(file)} is {size} bytes, exceeding the 50 KB budget.");
        }
    }
}
