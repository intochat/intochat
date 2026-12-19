using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Apps.Skills;

internal static class SmartRemoveBackgroundSkill
{
    public const string SkillId = "intochat/smart-remove-background";
    public const string Domain = "photocraft.remove-bg.strategy";

    private static readonly Lazy<SkillBundle> Cached = new(Build);

    public static SkillBundle Bundle => Cached.Value;

    private static SkillBundle Build()
    {
        var head = ShippedSkillBuilder.TrainImageSpectral64Head("smart-remove-background:spectral:v1", Domain, BuildSamples(), 0.42f);
        return ShippedSkillBuilder.CreateDecisionSkill(new DecisionSkillSpec(
            SkillId,
            "Smart Remove Background",
            "Zero-token image-spectral-64 Venn head + IRasterCanvasEntity white-backdrop vs chroma-key vs neural-matting router.",
            "wand-2",
            "Creative",
            ["entity.canvas.raster"],
            [head],
            BuildZettels(),
            BuildScripts(),
            BuildFeatures(),
            0.95,
            0.45,
            0.94));
    }

    private static List<(string Action, byte R, byte G, byte B, byte A, byte CenterR, byte CenterG, byte CenterB, bool NoisyBorder)> BuildSamples()
    {
        var samples = new List<(string Action, byte R, byte G, byte B, byte A, byte CenterR, byte CenterG, byte CenterB, bool NoisyBorder)>(96);
        for (var i = 0; i < 32; i++)
        {
            samples.Add(("fast-white-mask", 248, 248, 248, 255, 30, 70, 180, false));
            samples.Add(("chroma-key-fast", 22, 235, 32, 255, 200, 80, 45, false));
            samples.Add(("neural-matting", 48, 56, 82, 255, 190, 140, 110, true));
        }

        return samples;
    }

    private static GiExportedZettel[] BuildZettels() =>
    [
        new("zettel:rmbg-white-backdrop-fastpath", "When image-spectral-64 reports high border uniformity (>=0.85) and bright neutral luminance (>=0.85), route directly to fast-white-mask with 0 LLM tokens.", KnotModality.StablePattern, "skill:intochat/smart-remove-background", ["knot:image-spectral-64", "knot:fast-white-mask", "entity:canvas.raster", "head:photocraft.remove-bg.strategy"], 1.24f),
        new("zettel:rmbg-chroma-and-neural-matting", "Route green-screen studio borders to chroma-key-fast and complex textured or low-contrast hair/shadow borders to neural-matting via IRasterCanvasEntity.", KnotModality.StablePattern, "skill:intochat/smart-remove-background", ["knot:chroma-key-fast", "knot:neural-matting", "entity:canvas.raster", "knot:laplacian"], 1.22f),
    ];

    private static ExperienceBehaviorScript[] BuildScripts() =>
    [
        new("rmbg/spectral-router", DecisionGateBehaviorTemplate.Render(new DecisionGateScriptSpec(
            "rmbg/spectral-router",
            Domain,
            ["fast-white-mask", "chroma-key-fast", "neural-matting"],
            "(perception.FastBackdropCandidate ? \"fast-white-mask\" : \"neural-matting\")",
            "skill:intochat/smart-remove-background",
            "skill:smart-remove-background",
            "RemoveBg",
            ModalityExpr: "KnotModality.Image",
            ExtraUsings: "using IntoChat.OS.Modules.AI.Perception;\nusing IntoChat.OS.Modules.Workspace.Entities;",
            Preamble: "var perception = await Brain.Get<IEntityPerception>().InspectImageAsync(contextText, ct);\nstimulus = stimulus with { FeatureVector = perception.Vector, VectorRepresentation = perception.Representation };",
            ExtraTiedKnotExpr: "\"entity:canvas.raster\""))),
    ];

    private static ExperienceFeatureFile[] BuildFeatures() =>
    [
        new("smart-remove-background.feature", """
            Feature: Smart Remove Background Spectral Router
              Routes studio white, chroma-green, and complex scenes via image-spectral-64
              Venn head and IRasterCanvasEntity with zero LLM tokens.

              Scenario: Route uniform white backdrop to fast-white-mask and complex scenes to neural-matting
                Then script is valid
                And script subscribes to "DecisionStimulus"
            """),
    ];
}
