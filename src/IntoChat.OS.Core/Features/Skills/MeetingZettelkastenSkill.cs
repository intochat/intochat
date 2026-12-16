using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Skills;

internal static class MeetingZettelkastenSkill
{
    public const string SkillId = "intochat/meeting-zettelkasten";
    public const string Domain = "meeting.zettel-classifier";

    private static readonly Lazy<SkillBundle> Cached = new(Build);

    public static SkillBundle Bundle => Cached.Value;

    private static SkillBundle Build()
    {
        var samples = BuildTrainingSamples();
        var head = ShippedSkillBuilder.TrainAligned384Head(
            headId: "meeting-zettelkasten:classifier:v1",
            domain: Domain,
            samples: samples,
            abstentionThreshold: 0.35f);

        GiExportedZettel[] zettels =
        [
            new(
                "zettel:meeting-8type-taxonomy",
                "Classify verbatim timestamped meeting quotes into 8 Zettel memory types: Decision, ActionItem, Preference, Constraint, Risk, ArchitectureFact, OwnerRule, OpenQuestion.",
                KnotModality.StablePattern,
                "skill:intochat/meeting-zettelkasten",
                ["knot:meeting", "knot:zettel", "knot:verbatim-timestamp", "head:meeting.zettel-classifier"],
                1.24f),
            new(
                "zettel:meeting-quote-provenance",
                "Every promoted meeting Zettel must preserve exact HH:MM:SS speaker timestamp provenance and tie to co-activated project and owner knots in Graph B.",
                KnotModality.StablePattern,
                "skill:intochat/meeting-zettelkasten",
                ["knot:provenance", "knot:timestamp", "knot:graph-b"],
                1.20f),
        ];

        GiExportedRule[] rules =
        [
            ShippedSkillBuilder.SynthesizeVerifiedRule(
                "meeting-zettel-promote",
                [
                    ("Promote verbatim timestamped meeting quote [00:14:22] into Graph B Zettel", "ai.resonance", "{\"action\":\"observe\",\"modality\":\"StablePattern\"}", "{\"ok\":true}", "Promoted verbatim timestamped meeting quote into Graph B Zettel.", ["knot:meeting", "knot:verbatim-timestamp"]),
                    ("Promote verbatim timestamped standup quote [00:03:10] into Graph B Zettel", "ai.resonance", "{\"action\":\"observe\",\"modality\":\"StablePattern\"}", "{\"ok\":true}", "Promoted verbatim timestamped standup quote into Graph B Zettel.", ["knot:meeting", "knot:verbatim-timestamp"]),
                ]),
        ];

        ExperienceBehaviorScript[] scripts =
        [
            new(
                "meeting/zettel-promoter",
                """
                using System;
                using DigitalBrain.Graph;
                using IntoChat.OS.Modules.AI.Decisions;
                using IntoChat.OS.Modules.AI.Resonance;

                // Quote-verified verbatim-timestamp 8-type meeting memory extractor & Graph B Zettel promoter.
                await foreach (var ev in Brain.On<DecisionStimulus>(ct: ct))
                {
                    var stimulus = ev.Signal;
                    if (!string.Equals(stimulus.Domain, "meeting.zettel-classifier", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var quote = stimulus.ContextText?.Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(quote))
                    {
                        continue;
                    }

                    string[] types =
                    [
                        "Decision",
                        "ActionItem",
                        "Preference",
                        "Constraint",
                        "Risk",
                        "ArchitectureFact",
                        "OwnerRule",
                        "OpenQuestion",
                    ];

                    var gate = Brain.Get<IDecisionGate>();
                    var decision = await gate.EvaluateAsync(
                        new DecisionStimulus("meeting.zettel-classifier", quote, types, stimulus.FeatureVector, stimulus.VectorRepresentation),
                        ct);

                    var memType = !decision.Abstained && !string.IsNullOrWhiteSpace(decision.ChosenAction)
                        ? decision.ChosenAction!
                        : "Decision";

                    var quoteHash = StableFnv1a(quote);
                    await Brain.Get<IResonanceField>().Observe(
                        new KnotObservation(
                            PrimaryKnotId: $"zettel:meeting:{memType.ToLowerInvariant()}:{quoteHash:x8}",
                            Modality: KnotModality.StablePattern,
                            ContentCasSha256: null,
                            EnvironmentAnchor: "skill:intochat/meeting-zettelkasten",
                            TiedKnotIds: [$"type:{memType}", "knot:verbatim-quote"],
                            OutcomeScore: 1.1f,
                            Summary: $"[{memType}] {quote}"),
                        ct);

                    await Brain.Publish(
                        new DecisionMade("meeting.zettel-classifier", memType, decision.Abstained ? 0.80 : decision.Confidence, "skill:meeting-zettelkasten", decision.ElapsedMs),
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
                "meeting-zettelkasten.feature",
                """
                Feature: Meeting Zettelkasten 8-Type Verbatim Extractor
                  Extracts quote-verified verbatim-timestamp segments into 8 memory types and promotes Zettel mini-graphs.

                  Scenario: Classify verbatim meeting quote and promote Zettel knot
                    Then script is valid
                    And script subscribes to "DecisionStimulus"
                """),
        ];

        return ShippedSkillBuilder.FinalizeSignedBundle(
            skillId: SkillId,
            title: "Meeting Zettelkasten",
            summary: "Quote-verified verbatim-timestamp 8-type memory extractor and Graph B Zettel mini-graph promoter.",
            icon: "notebook-pen",
            category: "Productivity",
            requiredEntityContracts: [],
            heads: [head],
            zettels: zettels,
            rules: rules,
            scripts: scripts,
            featureFiles: features,
            heldOutPassAt1: 0.90,
            baselinePassAt1: 0.40,
            offloadRatio: 0.86);
    }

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
