using IntoChat.Sdk.AI;

namespace IntoChat.Architecture.Tests.Unit;

public sealed class AiSdkConsolidationRatchetFacts
{
    private static readonly string[] RetiredDuplicateTypes =
    [
        "ModelTier",
        "IAiModels",
        "IModelCatalog",
        "ILLM",
        "IModelInference",
        "IModelProvider",
        "ITierModel",
        "IAiAudio",
        "IDevice",
        "IDeviceInstallReports",
        "ILightModel",
        "IMediumModel",
        "IHardModel",
        "IVisionModel",
        "IHearModel",
        "ISpeakModel",
        "ITalkModel",
        "IEmbedModel",
        "IImageGeneration",
        "IImageGenerator",
        "IEmbeddingModel",
    ];

    [Fact]
    public void ExactlyOneModelRoleEnumAndZeroLegacyDuplicatesOrMeaiLeaksExist()
    {
        var modelRoleEnums = ProductionArchitecture.Types
            .Where(static t => t.IsEnum && string.Equals(t.Name, "ModelRole", StringComparison.Ordinal))
            .ToArray();

        Assert.Single(modelRoleEnums);
        Assert.Equal(typeof(ModelRole), modelRoleEnums[0]);

        var expectedRoles = new[] { "Light", "Medium", "Hard", "Vision", "Hear", "Speak", "Talk", "Embed" };
        Assert.Equal(expectedRoles, Enum.GetNames<ModelRole>());

        var sdkAiAssembly = typeof(ModelRole).Assembly;
        Assert.Null(sdkAiAssembly.GetType("IntoChat.Sdk.AI.Tier"));

        var retiredFound = ProductionArchitecture.Types
            .Where(static t => RetiredDuplicateTypes.Contains(t.Name, StringComparer.Ordinal))
            .Select(static t => $"{t.Assembly.GetName().Name}: {t.FullName}")
            .ToArray();
        Assert.True(retiredFound.Length == 0, "Retired duplicate AI types still exist:\n" + string.Join('\n', retiredFound));

        var sdkRefs = sdkAiAssembly.GetReferencedAssemblies().Select(static r => r.Name ?? string.Empty).ToArray();
        Assert.DoesNotContain(sdkRefs, static r => r.StartsWith("Microsoft.Extensions.AI", StringComparison.OrdinalIgnoreCase));

        Assert.NotNull(sdkAiAssembly.GetType(typeof(IModelFabric).FullName!));
    }

    [Fact]
    public void ZeroModelRoleUsingAliasHacksExistAcrossRepository()
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        var hits = ArchitectureSourceScanner.FindPatternHits(
            root,
            ["sdk", "os", "software", "tools", "tests"],
            static text => text.Contains("using ModelRole =", StringComparison.Ordinal));

        Assert.True(hits.Count == 0, "Forbidden 'using ModelRole =' alias hacks found:\n" + string.Join('\n', hits));
    }
}
