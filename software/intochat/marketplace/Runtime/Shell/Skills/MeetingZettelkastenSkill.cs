using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Resonance;

namespace IntoChat.Software.Marketplace.Runtime.Shell.Skills;

internal static class MeetingZettelkastenSkill
{
    public const string SkillId = "intochat/meeting-zettelkasten";
    public const string Domain = "meeting.zettel-classifier";

    private static readonly Lazy<SoftwareSkillPackage> Cached = new(Build);

    public static SoftwareSkillPackage Bundle => Cached.Value;

    private static SoftwareSkillPackage Build()
    {
        return ShippedSkillBuilder.CreateDecisionSkill(new DecisionSkillSpec(
            SkillId,
            "Meeting Zettelkasten",
            "Quote-verified verbatim-timestamp 8-type memory extractor and Graph B Zettel mini-graph promoter.",
            "notebook-pen",
            "Productivity",
            [],
            BuildZettels(),
            BuildScripts(),
            BuildFeatures(),
            0.90,
            0.40,
            0.86));
    }

    private static GiExportedZettel[] BuildZettels() =>
    [
        new("zettel:meeting-8type-taxonomy", "Classify verbatim timestamped meeting quotes into 8 Zettel memory types: Decision, ActionItem, Preference, Constraint, Risk, ArchitectureFact, OwnerRule, OpenQuestion.", KnotModality.StablePattern, "skill:intochat/meeting-zettelkasten", ["knot:meeting", "knot:zettel", "knot:verbatim-timestamp", "head:meeting.zettel-classifier"], 1.24f),
        new("zettel:meeting-quote-provenance", "Every promoted meeting Zettel must preserve exact HH:MM:SS speaker timestamp provenance and tie to co-activated project and owner knots in Graph B.", KnotModality.StablePattern, "skill:intochat/meeting-zettelkasten", ["knot:provenance", "knot:timestamp", "knot:graph-b"], 1.20f),
    ];

    private static SoftwareBehaviorScript[] BuildScripts() =>
    [
        new("meeting/zettel-promoter", DecisionGateBehaviorTemplate.Render(new DecisionGateScriptSpec(
            "meeting/zettel-promoter",
            Domain,
            ["Decision", "ActionItem", "Preference", "Constraint", "Risk", "ArchitectureFact", "OwnerRule", "OpenQuestion"],
            "\"Decision\"",
            "skill:intochat/meeting-zettelkasten",
            "skill:meeting-zettelkasten",
            "Meeting Zettel",
            FallbackConfidence: 0.80,
            ExtraTiedKnotExpr: "\"knot:verbatim-quote\""))),
        new("meeting/call-and-onboarding-distiller", BuildCallAndOnboardingDistillerScript()),
    ];

    private static string BuildCallAndOnboardingDistillerScript() => """
        using System;
        using DigitalBrain;
        using IntoChat.Sdk.AI.Agents;
        using IntoChat.Sdk.Tools;
        using IntoChat.Modules.AI.Resonance;

        await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
        {
            var req = ev.Signal;
            var target = req.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
            if (target is not ("meeting-zettelkasten" or "intochat/meeting-zettelkasten" or "call-summary" or "codebase-onboarding")) { continue; }

            var text = string.IsNullOrWhiteSpace(req.Text) ? "Distill session knowledge" : req.Text.Trim();
            var runId = WorkUpdated.IdFor("meeting.distiller", $"{target}:{req.EntryId.Value}");
            var title = $"Distill {target}";
            await Brain.SendAsync(new WorkUpdated(runId, "meeting.distiller", title, WorkStatus.Running, 0, 2), ct);
            var field = Brain.Get<IResonanceField>();

            if (target == "codebase-onboarding")
            {
                var xray = await field.StartProjectXRay(text, "Codebase onboarding knowledge pack", 256, queueTeacherDistillation: false, ct);
                await Brain.SendAsync(new WorkUpdated(runId, "meeting.distiller", title, WorkStatus.Completed, 2, 2), ct);
                await Brain.SendAsync(new PostChatAssistantReply(
                    ChatDefaults.KeyOf(req.Id),
                    "ino",
                    $"Codebase onboarding X-Ray indexed {xray.SkeletonFilesIndexed} files into '{xray.ProjectKnotId}' in Graph B."), ct);
                continue;
            }

            var zettelId = $"zettel:call:{req.EntryId.Value}";
            await field.Observe(
                new KnotObservation(
                    zettelId,
                    KnotModality.StablePattern,
                    null,
                    "skill:intochat/meeting-zettelkasten",
                    ["knot:meeting", "knot:call-summary", "knot:zettel"],
                    null,
                    1.22f,
                    text),
                ct);
            await Brain.SendAsync(new WorkUpdated(runId, "meeting.distiller", title, WorkStatus.Completed, 2, 2), ct);
            await Brain.SendAsync(new PostChatAssistantReply(
                ChatDefaults.KeyOf(req.Id),
                "ino",
                $"Call summary Zettel '{zettelId}' promoted into Resonance Field (Graph B)."), ct);
        }
        """;

    private static SoftwareFeatureFile[] BuildFeatures() =>
    [
        new("meeting-zettelkasten.feature", """
            Feature: Meeting Zettelkasten 8-Type Verbatim Extractor
              Extracts quote-verified verbatim-timestamp segments into 8 memory types and promotes Zettel mini-graphs.

              Scenario: Classify verbatim meeting quote and promote Zettel knot
                Then script is valid
                And script subscribes to "DecisionStimulus"
            """),
    ];
}
