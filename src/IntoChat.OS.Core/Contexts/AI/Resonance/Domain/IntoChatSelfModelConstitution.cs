using DigitalBrain;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

/// <summary>
/// Content-addressed Constitutional Self-Model of IntoChat OS &amp; DigitalBrain (<c>12 STE-100 Zettel-Knots</c>).
/// Seeded idempotently into <see cref="BrainMindAggregate"/> on hydration so every personal brain is born knowing
/// IntoChat's two-scale QFT ontology (Matter=<c>Neuron</c>/<c>IScreen</c>, Photons=<c>Signal</c>, Universal Field=<c>Graph B</c>,
/// Motor Circuits=<c>ISkill</c>/<c>RuleExpression</c>), direct UI/neuron manipulation, Native AOT boundaries, and DDD ratchets
/// without bloating static system prompts on unrelated turns.
/// </summary>
internal static class IntoChatSelfModelConstitution
{
    public const string ConstitutionMarkerKnotId = "cas:intochat-constitution-v1";

    private static readonly KnotObservation[] ConstitutionalZettels =
    [
        new(
            PrimaryKnotId: "zettel:arch-qft-two-scale-ontology",
            Modality: KnotModality.StablePattern,
            ContentCasSha256: "intochat-constitution-v1-01",
            EnvironmentAnchor: "architecture/ontology",
            TiedKnotIds:
            [
                "knot:neuron", "knot:knot", "knot:signal", "knot:photon", "knot:synapse", "knot:ontology", "knot:orleans", "knot:field",
                "ref:framework/src/DigitalBrain/Graph/NodeOntology.cs",
                "ref:framework/src/DigitalBrain/Graph/ResonanceEngine.cs",
                "ref:docs/concepts.md",
            ],
            OutcomeScore: 1.15f,
            Summary: "Two-scale QFT architecture: Neurons are coarse Orleans grains (matter/state); Signals are massless quanta (photons, E=hv); IKnot and SynapticEdge are 32B/16B CSR structs in ResonanceFieldNeuron (Universal Expertise Field); ISkill and RuleExpression are 0-token standing-wave motor circuits."),

        new(
            PrimaryKnotId: "zettel:arch-ui-is-neurons",
            Modality: KnotModality.StablePattern,
            ContentCasSha256: "intochat-constitution-v1-02",
            EnvironmentAnchor: "architecture/ui",
            TiedKnotIds:
            [
                "knot:ui", "knot:screen", "knot:flutter", "knot:replace", "knot:app", "knot:view", "knot:composer",
                "tool:ui_screens_list", "tool:ui_screens_read", "tool:ui_screens_act", "tool:apps_app2_replace", "tool:apps_installed_list",
                "ref:src/Modules/Workspace/Contracts/Shell/Screens/IScreenDirectory.cs",
                "ref:src/Modules/Workspace/Contracts/Catalog/Apps/IApp.cs",
                "ref:src/Modules/Workspace/Contracts/Catalog/System/IUserSettings.cs",
            ],
            OutcomeScore: 1.15f,
            Summary: "Every application UI screen is a C# Neuron ([Neuron(\"app.<id>\")] : AggregateScreen<TState>) emitting declarative IntoChat.OS.UI.Kit View trees rendered by Flutter. Inspect or drive screens via ui_screens_* and hot-replace app bundles via apps_app2_replace instead of hardcoding Dart flags."),

        new(
            PrimaryKnotId: "zettel:arch-skills-and-sandbox",
            Modality: KnotModality.StablePattern,
            ContentCasSha256: "intochat-constitution-v1-03",
            EnvironmentAnchor: "architecture/skills",
            TiedKnotIds:
            [
                "knot:skill", "knot:iskill", "knot:sandbox", "knot:bdd", "knot:gherkin", "knot:testos", "knot:behavior",
                "tool:workspace_skill_read", "tool:workspace_skill_evolve", "tool:ai_resonance_synthesize_and_mount_reactive_skill", "tool:ai_resonance_sync_mounted_skills",
                "ref:src/Modules/Workspace/Contracts/Behaviors/ISkill.cs",
                "ref:docs/sandbox-and-live-behaviors.md",
            ],
            OutcomeScore: 1.15f,
            Summary: "Reactive C# skills (ISkill) absorb Signals via Brain.On<TSignal>() and actuate Neurons via Brain.Get<TNeuron>(). IntoChat.OS.Sandbox compiles skills out-of-process, PeMetadataSafetyVerifier checks the 1 MiB PE allow-list, and TestOS verifies Gherkin .feature BDD specs before hot-mount."),

        new(
            PrimaryKnotId: "zettel:arch-native-aot-boundary",
            Modality: KnotModality.StablePattern,
            ContentCasSha256: "intochat-constitution-v1-04",
            EnvironmentAnchor: "architecture/aot",
            TiedKnotIds:
            [
                "knot:aot", "knot:desktop", "knot:bootstrap", "knot:kernel", "knot:machinekeyfile", "knot:custody",
                "ref:src/IntoChat.OS.Bootstrap/IntoChat.OS.Bootstrap.csproj",
                "ref:src/IntoChat.OS.Desktop/IntoChat.OS.Desktop.csproj",
                "ref:framework/src/DigitalBrain.Identity.Local/Custody/MachineKeyFile.cs",
            ],
            OutcomeScore: 1.15f,
            Summary: "IntoChat.OS.Kernel, IntoChat.OS.Desktop, and IntoChat.OS.Bootstrap enforce zero-Roslyn, zero-JIT Native AOT boundaries. IntoChat.OS.Desktop references IntoChat.OS.Bootstrap and DigitalBrain.Identity.Local.Custody directly with zero Orleans dependencies and zero cross-project Compile links."),

        new(
            PrimaryKnotId: "zettel:arch-expertise-vs-archive",
            Modality: KnotModality.StablePattern,
            ContentCasSha256: "intochat-constitution-v1-05",
            EnvironmentAnchor: "architecture/memory",
            TiedKnotIds:
            [
                "knot:expertise", "knot:memory", "knot:resonance", "knot:archive", "knot:zettel", "knot:inhibit", "knot:observe",
                "tool:ai_resonance_observe", "tool:ai_resonance_inhibit", "tool:ai_resonance_consolidate", "tool:ai_brain_memory_search_memory",
                "ref:src/Modules/AI/Contracts/Resonance/IResonanceField.cs",
                "ref:src/Modules/AI/Contracts/Memory/IBrainMemory.cs",
            ],
            OutcomeScore: 1.15f,
            Summary: "IResonanceField (ai.resonance) is the single-writer Orleans grain hosting executable Expertise (Graph B wave propagation, STE-100 Zettel-Knots, +1.0f Observe, -1.0f Inhibit, 32-foil RuleExpression promotion). IBrainMemory (ai.brain-memory) stores autobiographical episodes, meetings, and archives."),

        new(
            PrimaryKnotId: "zettel:arch-durable-work-and-reactive-waits",
            Modality: KnotModality.StablePattern,
            ContentCasSha256: "intochat-constitution-v1-06",
            EnvironmentAnchor: "architecture/work",
            TiedKnotIds:
            [
                "knot:iwork", "knot:work", "knot:reactive", "knot:signalwatch", "knot:mcp", "knot:yarp", "knot:await",
                "tool:ai_work_begin", "tool:ai_work_list", "tool:ino_workbench_start_command_work", "tool:ino_workbench_read_command_work_result",
                "ref:src/Modules/AI/Contracts/Memory/IWork.cs",
                "ref:src/IntoChat.OS.Kernel/Mcp/Tools/ReactiveWaitTools.cs",
            ],
            OutcomeScore: 1.15f,
            Summary: "Track all multi-step jobs, builds, ingestions, and agent turns through IWork (ai.work, key 'default'). Await completion reactively via ISignalWatch (work_await, chat_wait_turn, chat_ask_and_wait) with zero polling; YARP FrontActivityTimeout is 30 minutes."),

        new(
            PrimaryKnotId: "zettel:arch-workbench-worktree-discipline",
            Modality: KnotModality.StablePattern,
            ContentCasSha256: "intochat-constitution-v1-07",
            EnvironmentAnchor: "architecture/workbench",
            TiedKnotIds:
            [
                "knot:workbench", "knot:worktree", "knot:roslyn", "knot:devbox", "knot:refactor", "knot:git",
                "tool:ino_workbench_prepare_worktree", "tool:ino_workbench_roslyn_diagnostics", "tool:ino_workbench_roslyn_search_symbols", "tool:ino_workbench_start_command_work",
                "ref:src/Modules/Workspace/Contracts/DevBox/IInoWorkbench.cs",
                "ref:src/Modules/Workspace/DevBox/InoWorkbenchNeuron.cs",
            ],
            OutcomeScore: 1.15f,
            Summary: "Isolate code edits inside an ino/<goal> git worktree via ino_workbench_prepare_worktree. Orient with Graph B and Roslyn symbol/diagnostics tools first, run builds via RunCommand or StartCommandWork, and emit DevBoxWorkspaceMutated and DevBoxGitChanged signals for closed-loop Graph B learning."),

        new(
            PrimaryKnotId: "zettel:arch-slnx-and-contracts-ratchets",
            Modality: KnotModality.StablePattern,
            ContentCasSha256: "intochat-constitution-v1-08",
            EnvironmentAnchor: "architecture/ratchets",
            TiedKnotIds:
            [
                "knot:slnx", "knot:contractabi", "knot:contracts", "knot:architecture", "knot:ddd", "knot:layout",
                "ref:Intochat.OS.slnx",
                "ref:tests/IntoChat.OS.Architecture.Tests.Unit/BoundaryFacts.cs",
                "ref:framework/src/DigitalBrain.Simulation/RuntimeSynapses/Compile/ContractAbi.cs",
            ],
            OutcomeScore: 1.15f,
            Summary: "RepositoryLayoutFacts requires every project in Intochat.OS.slnx to mirror its physical directory folder. A synapse build carries the contract ABI fingerprint it compiled against (ContractAbi); source is the durable artifact, compiled PE is a rebuildable cache, and a stale build is marked contract-abi-changed and rebuilt from source instead of loaded."),

        new(
            PrimaryKnotId: "zettel:arch-neuron-turn-safety-db0050",
            Modality: KnotModality.StablePattern,
            ContentCasSha256: "intochat-constitution-v1-09",
            EnvironmentAnchor: "architecture/analyzers",
            TiedKnotIds:
            [
                "knot:db0050", "knot:configureawait", "knot:turn", "knot:analyzer", "knot:interleaves", "knot:readonlycall",
                "ref:framework/docs/neurons-and-synapses.md",
            ],
            OutcomeScore: 1.15f,
            Summary: "Inside [Neuron] and [TurnBound] classes, every await must stay on the grain turn scheduler (bare await or ConfigureAwait(true)); analyzer DB0050 forbids ConfigureAwait(false). Mark pure concurrent queries [ReadOnlyCall, Interleaves] and extract background Task.Run helpers outside Neuron classes."),

        new(
            PrimaryKnotId: "zettel:arch-markdraw-co-drawing",
            Modality: KnotModality.StablePattern,
            ContentCasSha256: "intochat-constitution-v1-10",
            EnvironmentAnchor: "architecture/markdraw",
            TiedKnotIds:
            [
                "knot:markdraw", "knot:diagram", "knot:canvas", "knot:excalidraw", "knot:dsl",
                "tool:markdraw_open", "tool:markdraw_sync_scene", "tool:markdraw_patch_elements", "tool:markdraw_save",
                "ref:src/IntoChat.OS.Apps/Markdraw/Screens/MarkdrawApp.cs",
            ],
            OutcomeScore: 1.15f,
            Summary: "Markdraw (app.markdraw) co-draws architecture canvases under /work/*. Unlock markdraw_* tools via tools_search or Graph B PreferredTools; write fenced ```markdraw blocks with 'frame|rect|ellipse|diamond|note \"Label\" id=x at X,Y size WxH' and 'arrow a -> b \"label\"', then sync and save."),

        new(
            PrimaryKnotId: "zettel:arch-figcraft-ui-kit",
            Modality: KnotModality.StablePattern,
            ContentCasSha256: "intochat-constitution-v1-11",
            EnvironmentAnchor: "architecture/design",
            TiedKnotIds:
            [
                "knot:figcraft", "knot:uikit", "knot:design", "knot:statuschip", "knot:button",
                "tool:artcraft_studio_run_tool",
                "ref:src/IntoChat.OS.UI/Kit.cs",
            ],
            OutcomeScore: 1.15f,
            Summary: "UI Kit rules: use figcraft studio (intochat-ui-kit.figcraft) for design inspection, PrimaryButton for one primary CTA, SoftButton for secondary actions, InlineSaveField for single-field edit+save, StatusChip with icon+words (never color-only dots), and .Tabular() Inter typography."),

        new(
            PrimaryKnotId: "zettel:arch-experience-bundles-and-xray",
            Modality: KnotModality.StablePattern,
            ContentCasSha256: "intochat-constitution-v1-12",
            EnvironmentAnchor: "architecture/experiences",
            TiedKnotIds:
            [
                "knot:skill", "knot:experience", "knot:bundle", "knot:marketplace", "knot:xray", "knot:onboarding", "knot:project",
                "tool:ai_resonance_start_project_x_ray", "tool:ai_resonance_export_experience_expertise",
                "ref:src/Modules/Workspace/Contracts/Catalog/Marketplace/SkillBundleContracts.cs",
                "ref:src/IntoChat.OS.Core/Contexts/Workspace/Marketplace/AppInstaller.cs",
            ],
            OutcomeScore: 1.15f,
            Summary: "SkillBundle unifies calibrated Venn micro-models, UI ScreenAppKeys, BDD-verified C# ISkill scripts, OwnerRules, and generalized Graph B Zettel-Knots into one SHA-256-verified Marketplace unit. On unfamiliar repos, call ai_resonance_start_project_x_ray for a <5s architectural skeleton plus async IWork distillation."),
    ];

    /// <summary>
    /// Seeds all 12 constitutional Zettel-Knots directly into <paramref name="arena"/> and <paramref name="registerZettel"/>
    /// in memory (&lt; 2 ms, zero network I/O) whenever the constitution marker Knot is not yet present.
    /// </summary>
    public static int SeedInMemoryIfMissing(
        ResonanceArena arena,
        long nowUnixMs,
        Action<ZettelKnotRecord, float[]> registerZettel)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(registerZettel);

        if (arena.TryGetKnotSlot(ConstitutionMarkerKnotId, out _))
        {
            return 0;
        }

        _ = arena.EnsureKnot(
            ConstitutionMarkerKnotId,
            KnotKind.Sensory,
            timestampUnixMs: nowUnixMs,
            modality: "constitution",
            anchor: "intochat-self-model-v1");

        var seeded = 0;
        foreach (var obs in ConstitutionalZettels)
        {
            var primaryId = obs.PrimaryKnotId;
            _ = arena.EnsureKnot(
                primaryId,
                KnotKind.Sensory,
                hierarchyLevel: 1,
                timestampUnixMs: nowUnixMs,
                modality: obs.Modality.ToString(),
                anchor: obs.EnvironmentAnchor);

            var tieWeight = Math.Clamp(0.68f * obs.OutcomeScore, 0.20f, 0.96f);
            foreach (var tied in obs.TiedKnotIds)
            {
                arena.UpsertSynapse(tied, primaryId, tieWeight, bidirectional: true);
            }

            var ctxRay = new ContextKnot($"ctx:const:{primaryId}", nowUnixMs, "constitution", obs.EnvironmentAnchor);
            _ = arena.BindContextRay(ctxRay, obs.TiedKnotIds.Append(primaryId), rayWeight: 0.72f);

            var summary = obs.Summary ?? primaryId;
            var zettel = new ZettelKnotRecord(
                primaryId,
                summary,
                obs.Modality,
                obs.ContentCasSha256,
                obs.EnvironmentAnchor,
                obs.TiedKnotIds,
                obs.OutcomeScore);
            var vec = HybridMemoryEmbedder.LocalDeterministicEmbed($"{primaryId} {obs.EnvironmentAnchor} {string.Join(' ', obs.TiedKnotIds)} {summary}");
            registerZettel(zettel, vec);
            seeded++;
        }

        return seeded;
    }
}
