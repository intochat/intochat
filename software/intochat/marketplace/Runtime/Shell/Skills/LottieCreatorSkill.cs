using IntoChat.Software.Marketplace.Contracts.Skills;
using IntoChat.Sdk.Sandbox.Marketplace;
using System.Text;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Resonance;

namespace IntoChat.Software.Marketplace.Runtime.Shell.Skills;

internal static class LottieCreatorSkill
{
    public const string SkillId = "intochat/lottie-creator";
    public const string ScriptId = "lottie-creator/animator";
    public const string ScriptFileName = "lottie-creator.cs";
    public const string FeatureFileName = "lottie-creator.feature";

    public static readonly IReadOnlyDictionary<string, (int Width, int Height)> ArchetypeCanvasSizes =
        new Dictionary<string, (int Width, int Height)>(StringComparer.OrdinalIgnoreCase)
        {
            ["icon"] = (64, 64),
            ["loader"] = (128, 128),
            ["micro-interaction"] = (128, 128),
            ["illustration"] = (800, 600),
            ["mascot"] = (700, 700),
            ["logo-sting"] = (1080, 1080),
        };

    public static DeclarativeSkill Definition { get; } = new(
        SkillId: SkillId,
        Version: "2.0.0",
        Title: "Lottie Creator",
        Domain: "creative.lottie",
        Archetypes: ["icon", "loader", "micro-interaction", "illustration", "mascot", "logo-sting"],
        DefaultArchetype: "icon",
        Steps:
        [
            new SkillStep("open", "effectcraft.open", """{"app":"effectcraft"}"""),
            new SkillStep("new_comp", "effectcraft.new_comp", """{"command":"comp.new","width":"{{width}}","height":"{{height}}","fps":60,"name":"{{archetype}}-lottie"}"""),
            new SkillStep("batch", "effectcraft.batch", """{"archetype":"{{archetype}}","brief":"{{brief}}","commands":[]}""", RetryWithLlm: 1),
            new SkillStep("export_lottie", "effectcraft.export_lottie", """{"command":"file.exportLottie","format":"lottie"}"""),
            new SkillStep("render_frame", "effectcraft.render_frame", """{"frame":0,"background":"#0D1117","format":"png"}"""),
        ],
        Rules:
        [
            "Select the canvas preset matching the requested archetype: icon (64x64), loader (128x128), micro-interaction (128x128), illustration (800x600), mascot (700x700), or logo-sting (1080x1080).",
            "Author animations at 60fps using real EffectCraft MCP tools (open_project, command_run comp.new, batch, command_run file.exportLottie, render_frame).",
            "Verify every exported .lottie animation with EffectCraft render_frame PNG QA over #0D1117 dark-mode canvas before delivery.",
        ]);

    private static readonly Lazy<SoftwareSkillPackage> Cached = new(Build);

    public static SoftwareSkillPackage Bundle => Cached.Value;

    private static SoftwareSkillPackage Build()
    {
        SoftwareBehaviorScript[] scripts =
        [
            new(ScriptId, ReadEmbeddedResource(ScriptFileName), string.Empty),
        ];

        SoftwareFeatureFile[] features =
        [
            new(FeatureFileName, ReadEmbeddedResource(FeatureFileName)),
        ];

        GiExportedZettel[] zettels =
        [
            new(
                "zettel:lottie-creator-universal-archetypes",
                "Author universal 60fps .lottie animations across archetypes: icon (64x64), loader (128x128), micro-interaction (128x128), illustration (800x600), mascot (700x700), and logo-sting (1080x1080) using EffectCraft open_project, comp.new, batch, and file.exportLottie.",
                KnotModality.StablePattern,
                "skill:intochat/lottie-creator",
                ["knot:lottie", "knot:universal-archetypes", "knot:effectcraft", "knot:vectorcraft", "contract:artcraft.studio"],
                1.25f),
            new(
                "zettel:lottie-creator-dark-mode-qa",
                "Verify every exported .lottie animation with EffectCraft render_frame PNG QA over #0D1117 dark-mode canvas before posting the final deliverable.",
                KnotModality.StablePattern,
                "skill:intochat/lottie-creator",
                ["knot:lottie", "knot:dark-mode-qa", "knot:render-frame", "contract:artcraft.studio"],
                1.25f),
        ];

        SoftwareOwnerRule[] ownerRules =
        [
            new(
                "Universal Lottie Creator Production Spec",
                "Support icon (64x64), loader (128x128), micro-interaction (128x128), illustration (800x600), mascot (700x700), and logo-sting (1080x1080) @ 60fps .lottie animations via EffectCraft MCP tools (open_project, comp.new, batch, file.exportLottie, render_frame) with dark-mode #0D1117 PNG QA.",
                10),
        ];

        return ShippedSkillBuilder.FinalizeSignedBundle(
            skillId: SkillId,
            title: "Lottie Creator",
            summary: "Universal 60fps .lottie animation creator for icons (64x64), loaders (128x128), micro-interactions (128x128), illustrations (800x600), mascots (700x700), and logo stings (1080x1080) using EffectCraft and dark-mode #0D1117 PNG QA.",
            icon: "sparkles",
            category: "Creative",
            requiredEntityContracts: ["ai.llm", "artcraft.studio"],
            zettels: zettels,
            rules: [],
            scripts: scripts,
            featureFiles: features,
            heldOutPassAt1: 0.0,
            baselinePassAt1: 0.0,
            offloadRatio: 0.0,
            screenAppKeys: ["app.effectcraft", "app.vectorcraft"],
            ownerRules: ownerRules);
    }

    private static string ReadEmbeddedResource(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        var assembly = typeof(LottieCreatorSkill).Assembly;
        var suffix = "." + fileName.Trim().Replace('/', '.');
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException($"Embedded Lottie Creator resource '{fileName}' was not found.", fileName);

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new FileNotFoundException($"Embedded Lottie Creator stream '{resourceName}' could not be opened.", fileName);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}