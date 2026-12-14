using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.Identity.Local.Custody;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Resonance;

/// <summary>
/// Pure unit &amp; physics facts for language-agnostic <see cref="ConceptTokenizer.ExtractStructuralTokens"/>,
/// Laplacian degree-based hub suppression in <see cref="ResonanceArena"/>, and zero-config cross-domain Knot-GI portability.
/// </summary>
public sealed class ConceptTokenizerFacts
{
    [Fact]
    public void ExtractStructuralTokens_ReturnsEmptyForNullOrPunctuationOnly()
    {
        Assert.Empty(ConceptTokenizer.ExtractStructuralTokens(null));
        Assert.Empty(ConceptTokenizer.ExtractStructuralTokens(string.Empty));
        Assert.Empty(ConceptTokenizer.ExtractStructuralTokens("   \t\r\n "));
        Assert.Empty(ConceptTokenizer.ExtractStructuralTokens("... --- !!! ???"));
    }

    [Fact]
    public void ExtractStructuralTokens_IsLanguageAgnosticWithoutHardcodedStopWordsOrPluralHacks()
    {
        var tokens = ConceptTokenizer.ExtractStructuralTokens("Deploy Resonance_Kernel v2 across 7days; сохранить связь!");
        Assert.Contains("deploy", tokens);
        Assert.Contains("resonance_kernel", tokens);
        Assert.Contains("7days", tokens); // No brittle English plural stripping
        Assert.Contains("сохранить", tokens); // Multilingual Unicode preserved
        Assert.Contains("связь", tokens);
    }

    [Fact]
    public void ResonanceArena_LaplacianDegreeSuppression_AttenuatesHighDegreeHubsWithoutStopWords()
    {
        var arena = new ResonanceArena(new ResonanceParameters
        {
            MaxHops = 2,
            ActivationThreshold = 0.15f,
            MaxActiveFrontierRatio = 0.50f,
            MinFrontierFloor = 10,
        });

        // Hub knot "knot:the" connected to 36 unrelated targets vs. specific knot "knot:tokio" connected to 2 targets
        for (var i = 0; i < 36; i++)
        {
            arena.UpsertSynapse("knot:the", $"noise:{i:D2}", 0.85f);
        }

        arena.UpsertSynapse("knot:tokio", "ref:src/runtime.rs", 0.85f);
        arena.UpsertSynapse("knot:tokio", "ref:Cargo.toml", 0.85f);

        var wave = arena.Propagate([("knot:the", 0.90f), ("knot:tokio", 0.90f)], learnHebbian: false);
        var map = wave.ActiveKnots.ToDictionary(static k => k.KnotId, static k => k.Activation, StringComparer.Ordinal);

        Assert.True(map.TryGetValue("ref:src/runtime.rs", out var specificAct));
        map.TryGetValue("noise:00", out var hubAct);
        Assert.True(specificAct > hubAct + 0.15f, $"Expected specific knot ({specificAct:F3}) to outscore noisy hub ({hubAct:F3}).");
    }

    [Fact]
    public async Task UniversalDojo_DropInRustRepo_IngestsZeroConfigAndInhibitsDeletedFiles()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ic-knot-rust-" + Guid.NewGuid().ToString("N"));
        var rustRepo = Path.Combine(tempDir, "rust_kernel");
        var stateRoot = Path.Combine(tempDir, "state");
        Directory.CreateDirectory(Path.Combine(rustRepo, "src"));
        Directory.CreateDirectory(stateRoot);

        try
        {
            var ct = TestContext.Current.CancellationToken;
            var mainRs = Path.Combine(rustRepo, "src", "main.rs");
            var legacyRs = Path.Combine(rustRepo, "src", "legacy_scheduler.rs");
            await File.WriteAllTextAsync(Path.Combine(rustRepo, "Cargo.toml"), "[package]\nname = \"mini_kernel\"\nversion = \"0.1.0\"\n", ct);
            await File.WriteAllTextAsync(mainRs, "pub fn boot_allocator() { /* lockless ring buffer */ }", ct);
            await File.WriteAllTextAsync(legacyRs, "pub fn old_global_lock() { /* deprecated */ }", ct);

            var brainId = new BrainId("rust-test");
            var home = new SovereignHome(SovereignPersistenceMode.PortableAmnesic, stateRoot, IsInMemory: true, MasterKeyCustodyKind.EphemeralRam);
            var vectors = new SlabBrainVectorStore(home);
            var coordinator = new BrainResonanceCoordinator(vectorStore: vectors);
            var services = new ServiceCollection().BuildServiceProvider();
            var dojo = new InoGiDojoService(coordinator, home, services, vectors);

            var status = await dojo.RunBoundedSessionAsync(
                brainId,
                new GiDojoSessionRequest(DurationMinutes: 2, FocusTopic: null, RepositoryPath: rustRepo, UseTeacherModel: false),
                maxWallClockOverride: TimeSpan.FromSeconds(15),
                ct: ct);

            Assert.Equal("completed", status.State);
            Assert.Equal(3, status.IndexedCodeFiles);

            var gate1 = await coordinator.TryResolveSystemOneTurnAsync(
                brainId,
                "boot_allocator ring buffer",
                [HybridMemoryEmbedder.LocalDeterministicEmbed("boot_allocator ring buffer")],
                ct: ct);
            Assert.Contains(gate1.Wave.ActiveKnots, k => k.KnotId == "ref:src/main.rs");

            // Delete legacy_scheduler.rs and re-run Dojo -> must attach -1.0f inhibitory edge
            File.Delete(legacyRs);
            _ = await dojo.RunBoundedSessionAsync(
                brainId,
                new GiDojoSessionRequest(DurationMinutes: 2, FocusTopic: null, RepositoryPath: rustRepo, UseTeacherModel: false),
                maxWallClockOverride: TimeSpan.FromSeconds(15),
                ct: ct);

            var arena = coordinator.ArenaFor(brainId);
            Assert.True(arena.GetEdgeWeight("ctx:dojo_deleted", "ref:src/legacy_scheduler.rs") <= -0.95f);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
