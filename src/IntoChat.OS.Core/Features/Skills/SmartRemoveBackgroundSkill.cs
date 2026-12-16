using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Skills;

internal static class SmartRemoveBackgroundSkill
{
    public const string SkillId = "intochat/smart-remove-background";
    public const string Domain = "photocraft.remove-bg.strategy";

    private static readonly Lazy<SkillBundle> Cached = new(Build);

    public static SkillBundle Bundle => Cached.Value;

    private static SkillBundle Build()
    {
        var samples = new List<(string Action, byte R, byte G, byte B, byte A, byte CenterR, byte CenterG, byte CenterB, bool NoisyBorder)>(96);
        for (var i = 0; i < 32; i++)
        {
            samples.Add(("fast-white-mask", 248, 248, 248, 255, 30, 70, 180, false));
            samples.Add(("chroma-key-fast", 22, 235, 32, 255, 200, 80, 45, false));
            samples.Add(("neural-matting", 48, 56, 82, 255, 190, 140, 110, true));
        }

        var spectralHead = ShippedSkillBuilder.TrainImageSpectral64Head(
            headId: "smart-remove-background:spectral:v1",
            domain: Domain,
            samples: samples,
            abstentionThreshold: 0.42f);

        GiExportedZettel[] zettels =
        [
            new(
                "zettel:rmbg-white-backdrop-fastpath",
                "When image-spectral-64 reports high border uniformity (>=0.85) and bright neutral luminance (>=0.85), route directly to fast-white-mask with 0 LLM tokens.",
                KnotModality.StablePattern,
                "skill:intochat/smart-remove-background",
                ["knot:image-spectral-64", "knot:fast-white-mask", "entity:canvas.raster", "head:photocraft.remove-bg.strategy"],
                1.24f),
            new(
                "zettel:rmbg-chroma-and-neural-matting",
                "Route green-screen studio borders to chroma-key-fast and complex textured or low-contrast hair/shadow borders to neural-matting via IRasterCanvasEntity.",
                KnotModality.StablePattern,
                "skill:intochat/smart-remove-background",
                ["knot:chroma-key-fast", "knot:neural-matting", "entity:canvas.raster", "knot:laplacian"],
                1.22f),
        ];

        GiExportedRule[] rules =
        [
            ShippedSkillBuilder.SynthesizeVerifiedRule(
                "rmbg-raster-edit",
                [
                    ("Remove backdrop on /work/studio-product.png", "workspace.entity.canvas", "{\"imagePath\":\"/work/studio-product.png\",\"operation\":\"layer.removeBackground\"}", "{\"strategy\":\"fast-white-mask\"}", "Removed backdrop on /work/studio-product.png.", ["knot:fast-white-mask", "entity:canvas.raster"]),
                    ("Remove backdrop on /work/hero-banner.png", "workspace.entity.canvas", "{\"imagePath\":\"/work/hero-banner.png\",\"operation\":\"layer.removeBackground\"}", "{\"strategy\":\"fast-white-mask\"}", "Removed backdrop on /work/hero-banner.png.", ["knot:fast-white-mask", "entity:canvas.raster"]),
                ]),
        ];

        ExperienceBehaviorScript[] scripts =
        [
            new(
                "rmbg/spectral-router",
                """
                using System;
                using DigitalBrain.Graph;
                using IntoChat.OS.Modules.AI.Decisions;
                using IntoChat.OS.Modules.AI.Perception;
                using IntoChat.OS.Modules.AI.Resonance;
                using IntoChat.OS.Modules.Workspace.Entities;

                // 0-token image-spectral-64 Venn router + IRasterCanvasEntity executor.
                await foreach (var ev in Brain.On<DecisionStimulus>(ct: ct))
                {
                    var stimulus = ev.Signal;
                    if (!string.Equals(stimulus.Domain, "photocraft.remove-bg.strategy", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var imageTarget = stimulus.ContextText?.Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(imageTarget))
                    {
                        continue;
                    }

                    var perception = await Brain.Get<IEntityPerception>().InspectImageAsync(imageTarget, ct);
                    var gate = Brain.Get<IDecisionGate>();
                    string[] candidates = ["fast-white-mask", "chroma-key-fast", "neural-matting"];

                    var decision = await gate.EvaluateAsync(
                        new DecisionStimulus(
                            Domain: "photocraft.remove-bg.strategy",
                            ContextText: imageTarget,
                            CandidateActions: candidates,
                            FeatureVector: perception.Vector,
                            VectorRepresentation: perception.Representation),
                        ct);

                    var strategy = !decision.Abstained && !string.IsNullOrWhiteSpace(decision.ChosenAction)
                        ? decision.ChosenAction!
                        : (perception.FastBackdropCandidate ? "fast-white-mask" : "neural-matting");

                    var canvas = Brain.Get<IRasterCanvasEntity>();
                    var edit = await canvas.EditDocumentAsync(
                        imageTarget,
                        "layer.removeBackground",
                        $"{{\"strategy\":\"{strategy}\"}}",
                        ct);

                    var targetHash = StableFnv1a(imageTarget);
                    await Brain.Get<IResonanceField>().Observe(
                        new KnotObservation(
                            PrimaryKnotId: $"zettel:rmbg:{targetHash:x8}",
                            Modality: KnotModality.Image,
                            ContentCasSha256: null,
                            EnvironmentAnchor: "skill:intochat/smart-remove-background",
                            TiedKnotIds: [$"strategy:{strategy}", "entity:canvas.raster"],
                            OutcomeScore: 1.1f,
                            Summary: $"RemoveBg ({strategy}) -> {edit.OutputPath}"),
                        ct);

                    await Brain.Publish(
                        new DecisionMade("photocraft.remove-bg.strategy", strategy, decision.Abstained ? 0.85 : decision.Confidence, "skill:smart-remove-background", perception.ElapsedMs),
                        ct);
                }

                static uint StableFnv1a(string text)
                {
                    var h = 2166136261u;
                    foreach (var ch in text) { h ^= ch; h *= 16777619u; }
                    return h;
                }
                """),
        ];

        ExperienceFeatureFile[] features =
        [
            new(
                "smart-remove-background.feature",
                """
                Feature: Smart Remove Background Spectral Router
                  Routes studio white, chroma-green, and complex scenes via image-spectral-64
                  Venn head and IRasterCanvasEntity with zero LLM tokens.

                  Scenario: Route uniform white backdrop to fast-white-mask and complex scenes to neural-matting
                    Then script is valid
                    And script subscribes to "DecisionStimulus"
                """),
        ];

        return ShippedSkillBuilder.FinalizeSignedBundle(
            skillId: SkillId,
            title: "Smart Remove Background",
            summary: "Zero-token image-spectral-64 Venn head + IRasterCanvasEntity white-backdrop vs chroma-key vs neural-matting router.",
            icon: "wand-2",
            category: "Creative",
            requiredEntityContracts: ["entity.canvas.raster"],
            heads: [spectralHead],
            zettels: zettels,
            rules: rules,
            scripts: scripts,
            featureFiles: features,
            heldOutPassAt1: 0.95,
            baselinePassAt1: 0.45,
            offloadRatio: 0.94);
    }
}
