using System.Security.Cryptography;
using System.Text;
using IntoChat.CreativeStudio.Screens;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.CreativeStudio;

/// <summary>Declared C# Behavior Script metadata inside the <c>into-chat/creative-studio</c> Experience Pack.</summary>
public sealed record CreativeStudioBehaviorScript(
    string ScriptId,
    string FileName,
    string Handle,
    string Role,
    string Description)
{
    public string ReadSource() => CreativeStudioExperience.ReadEmbeddedResource(FileName);

    public string ComputeSha256()
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ReadSource())));
}

/// <summary>Canonical descriptor for the <c>Creative Studio Experience</c> Pack (<c>into-chat/creative-studio</c>).</summary>
public sealed record CreativeStudioExperienceDescriptor(
    string Id,
    string Title,
    string Version,
    string Description,
    Type AppScreenType,
    string FeatureFileName,
    IReadOnlyList<CreativeStudioBehaviorScript> Scripts)
{
    public AppBundle AppBundle => CreativeStudioApp.Bundle;

    public string ReadFeatureSpec() => CreativeStudioExperience.ReadEmbeddedResource(FeatureFileName);

    public AppPackage ToAppPackage()
    {
        var files = new List<AppSourceFile>(Scripts.Count + 1);
        foreach (var script in Scripts)
        {
            files.Add(new AppSourceFile($"Scripts/{script.FileName}", script.ReadSource()));
        }

        files.Add(new AppSourceFile(FeatureFileName, ReadFeatureSpec()));

        var sources = files.ToArray();
        var digest = AppPackage.ComputeDigest(Id, Version, sources);
        var needs = new AppPackageNeeds(
            Slots: [],
            Signals: ["conversation.experience-routed", "conversation.assistant-reply-posted"],
            Schedules: [],
            Commands:
            [
                .. AppBundle.Manifest.Operations.Select(static op => new AppCommandSpec(op.Name, op.Description)),
            ]);

        return new AppPackage(
            Key: Id,
            Version: Version,
            Title: Title,
            Summary: Description,
            Icon: AppBundle.Manifest.Icon ?? "artcraft:artcraft",
            Category: "Experience",
            Author: "into-chat",
            SourceFiles: sources,
            Needs: needs,
            DefaultSettingsJson: "{}",
            Digest: digest);
    }

    public ExperienceBundle ToExperienceBundle()
    {
        var scripts = Scripts
            .Select(static s => new ExperienceBehaviorScript(s.ScriptId, s.ReadSource(), s.ComputeSha256()))
            .ToArray();
        string[] screens = [CreativeStudioApp.AppName];
        ExperienceFeatureFile[] features = [new(FeatureFileName, ReadFeatureSpec())];
        string[] requiredContracts = ["chat", "apps.artcraft-engine", "ui.workspace-files", "control.markdraw-canvas"];
        ExperienceOwnerRule[] rules =
        [
            new(
                "Creative Studio Routing",
                "Route multi-channel creative briefs through @creative-director and specialized ArtCraft studios.",
                9),
        ];

        var manifest = new ExperienceManifest(
            ExperienceId: Id,
            Publisher: "into-chat",
            Version: Version,
            Title: Title,
            Summary: Description,
            Icon: AppBundle.Manifest.Icon ?? "artcraft:artcraft",
            Category: "Experience",
            ScreenAppKeys: screens,
            RequiredContracts: requiredContracts,
            Sha256: string.Empty,
            ScriptCount: scripts.Length,
            FeatureCount: features.Length,
            OwnerRuleCount: rules.Length,
            IsPublic: true);

        return new ExperienceBundle(manifest, scripts, screens, features, requiredContracts, rules, string.Empty)
            .WithComputedDigest();
    }
}

/// <summary>Canonical <c>into-chat/creative-studio</c> Experience Pack entrypoint and embedded resource loader.</summary>
public static class CreativeStudioExperience
{
    public const string Id = "into-chat/creative-studio";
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

    public static CreativeStudioExperienceDescriptor Descriptor { get; } = new(
        Id,
        Title,
        Version,
        "On-demand Creative Studio Experience Pack pairing unified ArtCraft studio multiplexing with 4 coordinated creative agent behaviors.",
        typeof(CreativeStudioApp),
        FeatureFileName,
        Scripts);

    public static ExperienceBundle ToExperienceBundle() => Descriptor.ToExperienceBundle();

    public static string ReadEmbeddedResource(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        var assembly = typeof(CreativeStudioExperience).Assembly;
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
