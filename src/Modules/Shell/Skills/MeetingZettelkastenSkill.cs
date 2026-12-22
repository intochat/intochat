using IntoChat.OS.Graph;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Apps.Skills;

internal static class MeetingZettelkastenSkill
{
    public const string SkillId = "intochat/meeting-zettelkasten";
    public const string Domain = "meeting.zettel-classifier";

    private static readonly Lazy<SkillBundle> Cached = new(Build);

    public static SkillBundle Bundle => Cached.Value;

    private static SkillBundle Build()
    {
        var head = ShippedSkillBuilder.TrainAligned384Head("meeting-zettelkasten:classifier:v1", Domain, BuildTrainingSamples(), 0.35f);
        return ShippedSkillBuilder.CreateDecisionSkill(new DecisionSkillSpec(
            SkillId,
            "Meeting Zettelkasten",
            "Quote-verified verbatim-timestamp 8-type memory extractor and Graph B Zettel mini-graph promoter.",
            "notebook-pen",
            "Productivity",
            [],
            [head],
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

    private static ExperienceBehaviorScript[] BuildScripts() =>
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
        using IntoChat.OS.Graph;
        using IntoChat.OS.Modules.AI.Orchestration;
        using IntoChat.OS.Modules.AI.Resonance;
        using IntoChat.OS.Modules.Flutter.Conversations;

        await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
        {
            var req = ev.Signal;
            var target = req.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
            if (target is not ("meeting-zettelkasten" or "intochat/meeting-zettelkasten" or "call-summary" or "codebase-onboarding")) { continue; }

            var text = string.IsNullOrWhiteSpace(req.Text) ? "Distill session knowledge" : req.Text.Trim();
            var runId = OrchestrationId.From("meeting.distiller", $"{target}:{req.EntryId.Value}");
            var orch = Brain.Get<IOrchestrator>(runId);
            await orch.Start("meeting.distiller", $"{target}:{req.EntryId.Value}", $"Distill {target}", req.Id.Value, [new OrchestrationTaskSpec(IOrchestrator.MainTaskId, $"Distill {target}", TotalSteps: 2)], ct: ct);
            var field = Brain.Get<IResonanceField>();

            if (target == "codebase-onboarding")
            {
                var xray = await field.StartProjectXRay(text, "Codebase onboarding knowledge pack", 256, queueTeacherDistillation: false, ct);
                await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Completed, DoneSteps: 2), ct);
                await Brain.Get<IConversation>(IConversation.KeyOf(req.Id)).PostReply(
                    "ino",
                    $"Codebase onboarding X-Ray indexed {xray.SkeletonFilesIndexed} files into '{xray.ProjectKnotId}' in Graph B.",
                    ct: ct);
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
            await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Completed, DoneSteps: 2), ct);
            await Brain.Get<IConversation>(IConversation.KeyOf(req.Id)).PostReply(
                "ino",
                $"Call summary Zettel '{zettelId}' promoted into Resonance Field (Graph B).",
                ct: ct);
        }
        """;

    private static ExperienceFeatureFile[] BuildFeatures() =>
    [
        new("meeting-zettelkasten.feature", """
            Feature: Meeting Zettelkasten 8-Type Verbatim Extractor
              Extracts quote-verified verbatim-timestamp segments into 8 memory types and promotes Zettel mini-graphs.

              Scenario: Classify verbatim meeting quote and promote Zettel knot
                Then script is valid
                And script subscribes to "DecisionStimulus"
            """),
    ];

    private static List<(string Action, string Prompt)> BuildTrainingSamples()
    {
        var templates = new (string Action, string[] Prompts)[]
        {
            ("Decision", ["[00:12:04] We agreed and decided to ship Sovereign OS release candidate on Friday #{0}", "[00:24:11] Final decision locked: adopt Ed25519 signing for skill bundles #{0}"]),
            ("ActionItem", ["[00:18:45] Action item assigned to engineering lead to benchmark cold boot latency by Thursday #{0}", "[00:31:09] Follow-up task owner will open pull request for telemetry exporter tomorrow #{0}"]),
            ("Preference", ["[00:05:30] Team prefers concise bullet summaries without boilerplate preamble #{0}", "[00:09:15] Engineering preference is dark theme and compact grid layout #{0}"]),
            ("Constraint", ["[00:14:00] Hard constraint: bundle payload must stay strictly under 20 MiB and zero external network #{0}", "[00:22:50] Compliance constraint forbids storing raw secrets in environment variables #{0}"]),
            ("Risk", ["[00:27:19] Key risk flagged: unindexed grain scan could cause tail latency spike under load #{0}", "[00:41:02] Schedule risk if upstream hardware attestation driver slips two weeks #{0}"]),
            ("ArchitectureFact", ["[00:16:33] Architecture fact: MarketplaceGrain keeps only manifest pointers while blobs live in CAS #{0}", "[00:35:40] System invariant: Framework assembly DigitalBrain has zero IntoChat references #{0}"]),
            ("OwnerRule", ["[00:08:12] Standing owner rule: never delete user custody keys or wipe persisted brain state #{0}", "[00:19:55] Owner rule: always require human approval digest before mounting new skills #{0}"]),
            ("OpenQuestion", ["[00:44:10] Open question unresolved: which regional CDN edge tier handles EU sovereign tenants? #{0}", "[00:49:00] Need clarification on whether hardware TPM2 PCR7 policy includes secure boot updates? #{0}"]),
        };

        var list = new List<(string Action, string Prompt)>(128);
        for (var i = 0; i < 16; i++)
        {
            foreach (var (action, prompts) in templates)
            {
                list.Add((action, string.Format(prompts[i % prompts.Length], i)));
            }
        }

        return list;
    }
}
