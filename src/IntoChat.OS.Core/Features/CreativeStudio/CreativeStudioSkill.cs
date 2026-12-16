using System.Security.Cryptography;
using System.Text;
using IntoChat.CreativeStudio.Screens;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;

namespace IntoChat.CreativeStudio;

/// <summary>Declared C# Behavior Script metadata inside the <c>intochat/creative-studio</c> unified Skill pack.</summary>
public sealed record CreativeStudioBehaviorScript(
    string ScriptId,
    string FileName,
    string Handle,
    string Role,
    string Description)
{
    public string ReadSource() => CreativeStudioSkill.ReadEmbeddedResource(FileName);

    public string ComputeSha256()
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ReadSource())));
}

/// <summary>Canonical descriptor for the <c>Creative Studio</c> Skill Pack (<c>intochat/creative-studio</c>).</summary>
public sealed record CreativeStudioSkillDescriptor(
    string Id,
    string Title,
    string Version,
    string Description,
    Type AppScreenType,
    string FeatureFileName,
    IReadOnlyList<CreativeStudioBehaviorScript> Scripts)
{
    public AppBundle AppBundle => CreativeStudioApp.Bundle;

    public string ReadFeatureSpec() => CreativeStudioSkill.ReadEmbeddedResource(FeatureFileName);

    public SkillBundle ToSkillBundle()
    {
        var scripts = Scripts
            .Select(static s => new ExperienceBehaviorScript(s.ScriptId, s.ReadSource(), s.ComputeSha256()))
            .ToArray();
        string[] screens = [CreativeStudioApp.AppName];
        ExperienceFeatureFile[] features = [new(FeatureFileName, ReadFeatureSpec())];
        string[] requiredContracts = ["ai.llm", "conversation", "apps.artcraft-engine", "control.canvas"];
        ExperienceOwnerRule[] rules =
        [
            new(
                "Creative Studio Routing",
                "Route multi-channel creative briefs through @creative-director and specialized ArtCraft studios.",
                9),
        ];

        return ShippedSkillBuilder.FinalizeSignedBundle(
            skillId: Id,
            title: Title,
            summary: Description,
            icon: AppBundle.Manifest.Icon ?? "artcraft:artcraft",
            category: "Experience",
            requiredEntityContracts: requiredContracts,
            heads: [],
            zettels: [],
            rules: [],
            scripts: scripts,
            featureFiles: features,
            heldOutPassAt1: 1.0,
            baselinePassAt1: 0.50,
            offloadRatio: 0.50,
            publisher: "intochat",
            screenAppKeys: screens,
            ownerRules: rules);
    }
}

/// <summary>Canonical <c>intochat/creative-studio</c> unified Skill Pack entrypoint and embedded resource loader.</summary>
public static class CreativeStudioSkill
{
    public const string Id = SkillIdentityMigration.CreativeStudioSkillId;
    public const string Title = "Creative Studio";
    public const string Version = "1.0.0";
    public const string FeatureFileName = "creative-studio.feature";

    public static IReadOnlyList<CreativeStudioBehaviorScript> Scripts { get; } =
    [
        new(
            "creative-studio/director",
            "director.cs",
            "@creative-director",
            "Creative Director",
            "Reacts to creative campaign requests, decomposes briefs into visual/motion/deck deliverables, and coordinates review."),
        new(
            "creative-studio/brand-designer",
            "brand-designer.cs",
            "@brand-designer",
            "Brand Designer",
            "Authors visual identity, vector & raster composition via CreativeStudio and IMarkdrawCanvas moodboards."),
        new(
            "creative-studio/motion-director",
            "motion-director.cs",
            "@motion-director",
            "Motion Director",
            "Directs video cuts, Lumetri grading, audio mastering, and 3D scene cues."),
        new(
            "creative-studio/deck-producer",
            "deck-producer.cs",
            "@deck-producer",
            "Deck Producer",
            "Produces executive presentations, editorial spreads, and print/PDF collateral."),
    ];

    public static CreativeStudioSkillDescriptor Descriptor { get; } = new(
        Id,
        Title,
        Version,
        "On-demand Creative Studio Skill Pack pairing unified ArtCraft studio multiplexing with 4 coordinated creative agent behaviors.",
        typeof(CreativeStudioApp),
        FeatureFileName,
        Scripts);

    private static readonly Lazy<SkillBundle> Cached = new(static () => Descriptor.ToSkillBundle());

    public static SkillBundle Bundle => Cached.Value;

    public static string ReadEmbeddedResource(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        var assembly = typeof(CreativeStudioSkill).Assembly;
        var suffix = "." + fileName.Trim().Replace('/', '.');
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException($"Embedded Creative Studio resource '{fileName}' was not found.", fileName);

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new FileNotFoundException($"Embedded Creative Studio stream '{resourceName}' could not be opened.", fileName);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
