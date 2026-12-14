using System.Diagnostics;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Graph;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Kernel;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Screens;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

public sealed class SelfHostingExpertiseAndScreenAccessFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly IContractAssemblySource ContractAssemblies = new ModuleInventory(OperatingSystemModules.Modules);

    [Fact]
    public async Task FreshBrainWakesConstitutionalSelfModelKnotsAndUiToolsOnTurnZero()
    {
        var brain = new BrainId("fresh-self-model");
        var coordinator = new BrainResonanceCoordinator();
        await using var sp = new ServiceCollection()
            .AddSingleton(coordinator)
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = brain;
            o.Services = sp;
        });
        os.Register<ResonanceFieldNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        var field = os.Brain.Get<IResonanceField>(IResonanceField.DefaultKey);

        var pack = await field.PrepareTurn(
            "Explain IntoChat QFT two-scale ontology of neurons, photons, signals, UI screens, and how to inspect or replace an app screen neuron.",
            conversationKey: "conversations/main",
            modality: "chat",
            extraCasSeeds: null,
            ct: Ct);

        Assert.False(pack.HitSystemOne);
        Assert.NotNull(pack.ExpertiseInstructionsBlock);
        Assert.Contains("zettel:arch-", pack.ExpertiseInstructionsBlock!, StringComparison.Ordinal);
        Assert.Contains(
            pack.PreferredTools,
            static t => t is "ui_screens_list" or "ui_screens_read" or "ui_screens_act" or "apps_app2_replace" or "neurons_call");
    }

    [Fact]
    public async Task StartProjectXRayIndexesMultiModuleSkeletonUnderFiveSecondsAndWakesOrientation()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "intochat-xray-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(tempDir, "README.md"), "# Acme Distributed Billing\nOrleans & Flutter billing workspace with strict DDD bounded contexts.", Ct);
            await File.WriteAllTextAsync(Path.Combine(tempDir, "Acme.slnx"), "<Solution><Project Path=\"src/Billing/Contracts/Acme.Billing.Contracts.csproj\" /></Solution>", Ct);
            var contractsDir = Path.Combine(tempDir, "src", "Billing", "Contracts");
            Directory.CreateDirectory(contractsDir);
            await File.WriteAllTextAsync(Path.Combine(contractsDir, "Acme.Billing.Contracts.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />", Ct);
            await File.WriteAllTextAsync(Path.Combine(contractsDir, "IInvoiceLedger.cs"), "namespace Acme.Billing.Contracts;\npublic interface IInvoiceLedger { Task IssueInvoice(string invoiceId); }", Ct);
            var uiDir = Path.Combine(tempDir, "ui");
            Directory.CreateDirectory(uiDir);
            await File.WriteAllTextAsync(Path.Combine(uiDir, "pubspec.yaml"), "name: acme_billing_ui\n", Ct);

            var brain = new BrainId("xray-speed-test");
            var coordinator = new BrainResonanceCoordinator();
            await using var sp = new ServiceCollection()
                .AddSingleton(coordinator)
                .AddSingleton(TimeProvider.System)
                .BuildServiceProvider();

            await using var os = TestOS.Local(o =>
            {
                o.DefaultBrain = brain;
                o.Services = sp;
            });
            os.Register<WorkNeuron>();
            os.Register<ResonanceFieldNeuron>();

            using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
            var field = os.Brain.Get<IResonanceField>(IResonanceField.DefaultKey);

            var sw = Stopwatch.StartNew();
            var outcome = await field.StartProjectXRay(tempDir, queueTeacherDistillation: false, ct: Ct);
            sw.Stop();

            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"Expected < 5s X-Ray, took {sw.Elapsed.TotalMilliseconds:F1}ms.");
            Assert.True(outcome.SkeletonFilesIndexed >= 3);
            Assert.Contains(outcome.DetectedStacks, static s => s.Contains(".NET", StringComparison.OrdinalIgnoreCase) || s.Contains("C#", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(outcome.DetectedStacks, static s => s.Contains("Flutter", StringComparison.OrdinalIgnoreCase));

            var turnPack = await field.PrepareTurn(
                "How does Acme Billing structure its IInvoiceLedger contract and modules?",
                conversationKey: "conversations/main",
                ct: Ct);
            Assert.NotNull(turnPack.ExpertiseInstructionsBlock);
            Assert.Contains("IInvoiceLedger.cs", turnPack.ExpertiseInstructionsBlock!, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task OneShotObservationRetainsInvariantAndInhibitionSuppressesRetiredPattern()
    {
        var brain = new BrainId("one-shot-plasticity");
        var coordinator = new BrainResonanceCoordinator();
        await using var sp = new ServiceCollection()
            .AddSingleton(coordinator)
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = brain;
            o.Services = sp;
        });
        os.Register<ResonanceFieldNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        var field = os.Brain.Get<IResonanceField>(IResonanceField.DefaultKey);

        await field.Observe(new KnotObservation(
            PrimaryKnotId: "zettel:legacy-pollloop-antipattern",
            Modality: KnotModality.Text,
            ContentCasSha256: null,
            EnvironmentAnchor: "architecture/polling",
            TiedKnotIds: ["knot:poll", "knot:pollloop", "knot:periodictimer", "knot:grain"],
            OutcomeScore: 0.85f,
            Summary: "Legacy PollLoopTimer polling anti-pattern: never poll grain state with PeriodicTimer."), Ct);

        await field.Observe(new KnotObservation(
            PrimaryKnotId: "zettel:reactive-signalwatch-invariant",
            Modality: KnotModality.StablePattern,
            ContentCasSha256: null,
            EnvironmentAnchor: "architecture/reactive",
            TiedKnotIds: ["knot:iwork", "knot:signalwatch", "knot:stream", "knot:await", "tool:ai_work_list"],
            OutcomeScore: 1.20f,
            Summary: "Reactive SignalWatch & HeldSynapse invariant: always await IWork or ISignalWatch streams instead of polling."), Ct);

        await field.Inhibit(new KnotInhibition(
            TriggerKnotId: "zettel:reactive-signalwatch-invariant",
            RetiredKnotIds: ["zettel:legacy-pollloop-antipattern"],
            Weight: -1.0f,
            Reason: "Retired polling anti-pattern in favor of reactive SignalWatch."), Ct);

        var pack = await field.PrepareTurn("Should we poll grain state or await IWork and SignalWatch streams?", "conversations/main", ct: Ct);
        Assert.NotNull(pack.ExpertiseInstructionsBlock);
        Assert.Contains("zettel:reactive-signalwatch-invariant", pack.ExpertiseInstructionsBlock!, StringComparison.Ordinal);
        Assert.DoesNotContain("zettel:legacy-pollloop-antipattern", pack.ExpertiseInstructionsBlock!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InoExposesDirectUiScreenAndAppReplacementToolsWithoutDuplicateRawMemoryStoresAndProjectsComposerLabel()
    {
        var ino = ChatAssistantDefinition.For(new UserSettingsState { DisplayName = "Vlad" });
        var toolNames = ino.Contracts
            .Select(static name => LoadedContracts.Find(name, ContractAssemblies))
            .SelectMany(ToolSchemas.Of)
            .Select(static t => t.Name)
            .ToHashSet(StringComparer.Ordinal);

        // Direct UI Screen, App hot-replace, Work, and Resonance tools exist on @Ino:
        Assert.Contains("ui_screens_list", toolNames);
        Assert.Contains("ui_screens_read", toolNames);
        Assert.Contains("ui_screens_act", toolNames);
        Assert.Contains("apps_installed_list", toolNames);
        Assert.Contains("apps_app2_replace", toolNames);
        Assert.Contains("ai_work_list", toolNames);
        Assert.Contains("ai_resonance_start_project_x_ray", toolNames);
        Assert.Contains("ai_resonance_export_experience_expertise", toolNames);
        Assert.Contains("ai_brain_memory_search_memory", toolNames);

        // Duplicate raw sub-memory stores are pruned from universal/default agent surface:
        Assert.DoesNotContain(typeof(IMemory).FullName!, ino.Contracts);
        Assert.DoesNotContain(typeof(IPersonalMemory).FullName!, ino.Contracts);
        Assert.DoesNotContain(typeof(IWorkingMemory).FullName!, ino.Contracts);

        // Specialist backward-compatibility: explicit specialist manifest requesting IMemory still passes curated policy:
        var legacyManifest = new AppManifest(
            Title: "Legacy Memory Bot",
            Description: "Uses raw IMemory",
            Operations: [],
            Settings: [],
            Slots: [],
            Agent: new AppAgent("You are legacy.", AllowedContracts: [typeof(IMemory).FullName!]));
        var legacyDef = IntoChat.OS.Modules.Apps.Agents.AgentAppPolicy.Definition(legacyManifest, null, "legacy", "owner");
        Assert.Contains(typeof(IMemory).FullName!, legacyDef.PreferredContracts ?? []);

        // AgentTools.Meta exposes direct neurons_call:
        await using var os = TestOS.Local(o => o.DefaultBrain = new BrainId("meta-check"));
        var dummySurface = new NeuronSurface(os.Proxies, os, callers: os.Callers);
        var metaNames = AgentTools.Meta(null, dummySurface, "conversations/main").Select(static f => f.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains(NeuronSurfaceTools.CallName, metaNames);

        // Declarative C#-projected composerSubmitLabel replaces hardcoded Flutter xqcMode widget branching:
        var defaultSettings = new UserSettingsState();
        Assert.Null(defaultSettings.ComposerSubmitLabel);

        var xqcSettings = new UserSettingsState
        {
            Variables = [new UserVariableEntry("settings.toggle.xqc-mode", "true")],
        };
        Assert.Equal("Start Megacoocking", xqcSettings.ComposerSubmitLabel);

        var customLabelSettings = new UserSettingsState
        {
            Variables =
            [
                new UserVariableEntry("settings.toggle.xqc-mode", "true"),
                new UserVariableEntry("ui.composer.submit-label", "Launch Hyperdrive"),
            ],
        };
        Assert.Equal("Launch Hyperdrive", customLabelSettings.ComposerSubmitLabel);
    }

    [Fact]
    public async Task ExportedExpertiseRoundTripsThroughExperienceBundleIntoBlankBrainWithZeroPrivateLeakage()
    {
        var mentorBrain = new BrainId("mentor-senior-dev");
        var blankBrain = new BrainId("new-user-blank");
        var coordinator = new BrainResonanceCoordinator();
        await using var sp = new ServiceCollection()
            .AddSingleton(coordinator)
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = mentorBrain;
            o.Services = sp;
        });
        os.Register<ResonanceFieldNeuron>();

        GiExportedExpertisePack exported;
        using (os.Edge.Enter(os.Edge.Person("vlad", "vlad", mentorBrain)))
        {
            var mentorField = os.Brain.Get<IResonanceField>(IResonanceField.DefaultKey);

            // Mentor brain has both a private local path ref/chat AND a generalized engineering Zettel:
            await mentorField.Observe(new KnotObservation(
                PrimaryKnotId: "zettel:senior-csharp-ddd-contracts",
                Modality: KnotModality.StablePattern,
                ContentCasSha256: null,
                EnvironmentAnchor: "conversations/private_secret_thread",
                TiedKnotIds: ["knot:ddd", "knot:bounded", "knot:context", "knot:contracts", "knot:orleans", "knot:grain", "tool:ino_workbench_roslyn_diagnostics", @"file:C:\Users\secret_user\private.cs"],
                OutcomeScore: 1.20f,
                Summary: "DDD Bounded Context Ratchet: keep public grain interfaces and [GenerateSerializer] wire DTOs inside *.Contracts assemblies and enforce single-writer grain ownership."), Ct);

            await mentorField.Observe(new KnotObservation(
                PrimaryKnotId: "zettel:senior-csharp-private-leak-candidate",
                Modality: KnotModality.Text,
                ContentCasSha256: null,
                EnvironmentAnchor: "conversations/private",
                TiedKnotIds: ["knot:ddd"],
                OutcomeScore: 1.15f,
                Summary: @"User: Check C:\Users\secret_user\private_diary\secret_notes.txt | Reply: Done."), Ct);

            exported = await mentorField.ExportExperienceExpertise(
                domainPrefix: "zettel:senior-csharp",
                minQualityScore: 1.0f,
                ct: Ct);
        }

        Assert.NotEmpty(exported.Zettels);
        Assert.Contains(exported.Zettels, static z => z.KnotId == "zettel:senior-csharp-ddd-contracts");

        // Zero private path or file leakage in serialized ExperienceBundle JSON:
        var bundle = ExperienceBundle.FromExportedExpertise(
            exported,
            publisher: "vlad",
            slug: "senior-csharp-ddd",
            title: "Senior C# DDD Engineer",
            ownerRules: [new ExperienceOwnerRule("DDD", "Never leak persistence types into Domain aggregates.")]);
        Assert.Equal(bundle.Sha256, bundle.ComputeSha256());

        var serializedBundle = System.Text.Json.JsonSerializer.Serialize(bundle);
        Assert.DoesNotContain("secret_user", serializedBundle, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private_diary", serializedBundle, StringComparison.OrdinalIgnoreCase);

        // Backward-compatibility check: a bundle WITHOUT Expertise hashes identically to legacy ComputeSha256:
        var legacySha = ExperienceBundle.ComputeSha256(
            "vlad/legacy", "vlad", "1.0.0", "Legacy", "Summary", "box", "Dev", [], [], [], [], []);
        var newNullExpertiseSha = ExperienceBundle.ComputeSha256(
            "vlad/legacy", "vlad", "1.0.0", "Legacy", "Summary", "box", "Dev", [], [], [], [], [], expertise: null);
        Assert.Equal(legacySha, newNullExpertiseSha);

        // Blank brain Arm A (before ExperienceBundle import) vs Arm B (after live-exported Senior C# DDD ExperienceBundle + < 5s StartProjectXRay):
        var realLivePackJson = """
        {
          "sourceTag": "vlad/senior-csharp-ddd-architect",
          "exportedAtUnixMs": 1797286334264,
          "zettels": [
            {
              "knotId": "zettel:senior-csharp-ddd-contracts-ratchet",
              "summary": "Contracts Ratchet (Senior C#/DDD/Orleans): public grain interfaces and [GenerateSerializer] wire records live strictly in *.Contracts assemblies, never in the grain implementation. Persisted/wire records use concrete arrays (T[]) instead of Dictionary<K,V>/List<T> to keep serializer-versioned, AOT-safe, zero-wipe shapes. Every contract change must preserve ForwardedTypes.txt parity so mixed-version clusters deserialize old payloads without wipes. Verify with ino_workbench_roslyn_diagnostics before committing.",
              "modality": "StablePattern",
              "environmentAnchor": "experience/shared",
              "tiedKnotIds": ["knot:ddd", "knot:contracts", "knot:orleans", "knot:serializer", "knot:array", "tool:ino_workbench_roslyn_diagnostics"],
              "qualityScore": 1.2
            },
            {
              "knotId": "zettel:senior-csharp-ddd-single-writer-ui",
              "summary": "IntoChat OS two-scale QFT ontology: Matter = Neuron/Screen (stateful organs + UI screens, each an Orleans grain with a stable key); Photons = Signal; Field = IResonanceField / Graph B; Motor Circuits = ISkill + RuleExpression. Single-writer Orleans grain ownership eliminates hardcoded Flutter feature flags and split-brain memory stores.",
              "modality": "StablePattern",
              "environmentAnchor": "experience/shared",
              "tiedKnotIds": ["knot:neuron", "knot:screen", "knot:signal", "knot:flutter", "tool:ui_screens_list"],
              "qualityScore": 1.2
            },
            {
              "knotId": "zettel:senior-csharp-orleans-turn-safety-and-xray",
              "summary": "Orleans Turn Safety + X-Ray (Senior C#/Neuron): inside [Neuron] grains never use ConfigureAwait(false) (DB0050 analyzer) and never block a grain turn >5s on bulk LLM calls. Do a <5s synchronous skeleton X-Ray (ai_resonance_start_project_x_ray) then offload heavy distillation to IWork background work and await reactively via ISignalWatch.",
              "modality": "StablePattern",
              "environmentAnchor": "experience/shared",
              "tiedKnotIds": ["knot:orleans", "knot:neuron", "knot:db0050", "knot:iwork", "knot:xray", "knot:reactive", "tool:ai_resonance_start_project_x_ray", "tool:ai_work_list"],
              "qualityScore": 1.2
            }
          ],
          "rules": []
        }
        """;
        var livePack = System.Text.Json.JsonSerializer.Deserialize<GiExportedExpertisePack>(
            realLivePackJson,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        var liveBundle = ExperienceBundle.FromExportedExpertise(livePack, publisher: "vlad", slug: "senior-csharp-ddd-architect");

        await using var blankOs = TestOS.Local(o =>
        {
            o.DefaultBrain = blankBrain;
            o.Services = sp;
        });
        blankOs.Register<ResonanceFieldNeuron>();

        using (blankOs.Edge.Enter(blankOs.Edge.Person("alice", "alice", blankBrain)))
        {
            var blankField = blankOs.Brain.Get<IResonanceField>(IResonanceField.DefaultKey);
            var beforeSnap = await blankField.Snapshot(Ct);
            var beforePack = await blankField.PrepareTurn(
                "How should we structure DDD Bounded Context Contracts, [GenerateSerializer] wire collections, DB0050 Orleans turn safety, and declarative UI projection?",
                "conversations/main",
                ct: Ct);
            Assert.DoesNotContain("zettel:senior-csharp-ddd-contracts", beforePack.ExpertiseInstructionsBlock ?? string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain("zettel:senior-csharp-orleans-turn-safety-and-xray", beforePack.ExpertiseInstructionsBlock ?? string.Empty, StringComparison.Ordinal);

            var importedCount = await blankField.ImportExperienceExpertise(bundle.Expertise!, experienceAnchor: "experience:vlad/senior-csharp-ddd", ct: Ct);
            var importedLiveCount = await blankField.ImportExperienceExpertise(liveBundle.Expertise!, experienceAnchor: "experience:vlad/senior-csharp-ddd-architect", ct: Ct);
            Assert.True(importedCount >= 1);
            Assert.Equal(3, importedLiveCount);

            var afterSnap = await blankField.Snapshot(Ct);
            Assert.True(afterSnap.ActivePlaybookCount >= beforeSnap.ActivePlaybookCount + 4);

            var afterContractsPack = await blankField.PrepareTurn(
                "How should we structure DDD Bounded Context Contracts, [GenerateSerializer] serializer wire array shapes, and single-writer Orleans grains?",
                conversationKey: "conversations/main",
                ct: Ct);
            Assert.NotNull(afterContractsPack.ExpertiseInstructionsBlock);
            Assert.Contains("zettel:senior-csharp-ddd-contracts", afterContractsPack.ExpertiseInstructionsBlock!, StringComparison.Ordinal);
            Assert.Contains("ino_workbench_roslyn_diagnostics", afterContractsPack.PreferredTools);

            var afterTurnSafetyPack = await blankField.PrepareTurn(
                "How do we enforce DB0050 Orleans neuron turn safety alongside <5s Project X-Ray and IWork reactive waits?",
                conversationKey: "conversations/main",
                ct: Ct);
            Assert.NotNull(afterTurnSafetyPack.ExpertiseInstructionsBlock);
            Assert.Contains("zettel:senior-csharp-orleans-turn-safety-and-xray", afterTurnSafetyPack.ExpertiseInstructionsBlock!, StringComparison.Ordinal);
            Assert.Contains("ai_resonance_start_project_x_ray", afterTurnSafetyPack.PreferredTools);
        }
    }
}
