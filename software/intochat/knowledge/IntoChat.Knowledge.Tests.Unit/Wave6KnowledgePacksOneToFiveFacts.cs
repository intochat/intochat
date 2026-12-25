using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using IntoChat.Knowledge.Contracts;
using IntoChat.Knowledge.Packs;
using IntoChat.Modules.AI.Decisions;
using IntoChat.Modules.AI.Resonance;
using Xunit;

namespace IntoChat.Knowledge.Tests.Unit;

public sealed class Wave6KnowledgePacksOneToFiveFacts
{
    private static readonly string[] PackFiles =
    [
        "kp-zettelkasten-epistemic-memory.json",
        "kp-dotnet11-native-aot-systems.json",
        "kp-orleans-distributed-actors.json",
        "kp-digitalbrain-dgi-physics.json",
        "kp-clean-architecture-ddd-refactoring.json",
    ];

    private static readonly string[] CounterfactualFoils =
    [
        "bake sourdough bread with rosemary and sea salt",
        "schedule dental cleaning appointment for next Tuesday",
        "book round trip flight to Lisbon in autumn",
        "tune acoustic guitar strings to drop D",
        "water indoor monstera plant twice a week",
        "compare espresso grinder burr sizes for light roast",
        "replace bicycle inner tube after rear flat",
        "translate medieval Latin poem into French",
        "calculate mortgage amortization over thirty years",
        "pack lightweight rain jacket for mountain hike",
        "mix watercolor ultramarine blue with burnt sienna",
        "order cat litter and salmon kibble online",
        "check tides before morning kayak launch",
        "repair squeaky wooden kitchen chair joint",
        "plan birthday dinner menu for eight guests",
        "measure living room curtains for linen drapes",
        "learn chess Sicilian defense opening traps",
        "roast sweet potatoes with smoked paprika",
        "find nearest public library branch hours",
        "calibrate home thermostat heating schedule",
        "prune backyard tomato vines in late July",
        "fold origami crane from square washi paper",
        "verify passport renewal processing timeline",
        "brew sencha green tea at seventy degrees",
        "clean cast iron skillet with coarse salt",
        "stretch hamstrings after ten kilometer run",
        "assemble wooden bookshelf using hex wrench",
        "watch meteor shower away from city lights",
        "sew loose button onto wool winter coat",
        "organize vinyl record collection by genre",
        "sketch botanical fern leaf in graphite",
        "pick ripe avocados for weekend guacamole",
    ];

    [Fact]
    public void AllFiveJsonPackFilesExistAndDeserializeCleanly()
    {
        var packsDir = Path.Combine(AppContext.BaseDirectory, "Packs");
        Assert.Equal(5, PackFiles.Length);

        foreach (var file in PackFiles)
        {
            var fullPath = Path.Combine(packsDir, file);
            Assert.True(File.Exists(fullPath), $"Missing flagship pack file: {fullPath}");

            var json = File.ReadAllText(fullPath);
            var pack = JsonSerializer.Deserialize(json, KnowledgeContractsJsonContext.Default.PortableKnowledgeGraph);
            Assert.NotNull(pack);
            Assert.Equal(PortableKnowledgeGraph.CurrentSchemaVersion, pack.Version);
            Assert.NotEmpty(pack.Zettels);
            Assert.NotEmpty(pack.Synapses);
            Assert.NotEmpty(pack.Recipes);
            Assert.NotEmpty(pack.Rules);
            Assert.NotEmpty(pack.Scripts);
            Assert.NotEmpty(pack.FeatureSpecs);
            Assert.NotNull(pack.DecisionHeads);
            Assert.NotEmpty(pack.DecisionHeads);
        }
    }

    [Fact]
    public void AllFivePacksSatisfyZeroPiiCalibrationSynapseScriptAndGherkinInvariants()
    {
        var packsDir = Path.Combine(AppContext.BaseDirectory, "Packs");
        foreach (var file in PackFiles)
        {
            var json = File.ReadAllText(Path.Combine(packsDir, file));
            AssertZeroPii(json);

            var pack = FlagshipKnowledgePackCatalog.DeserializePack(json);
            Assert.Contains(pack.Synapses, static s => s.Weight > 0f && s.Kind == "excitatory");
            Assert.Contains(pack.Synapses, static s => s.Weight == -1.0f && s.Kind == "inhibitory");

            Assert.All(pack.Scripts, static script =>
            {
                Assert.Contains("Brain.On<", script.CSharpSource, StringComparison.Ordinal);
                var expectedSha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(script.CSharpSource)));
                Assert.Equal(expectedSha, script.Sha256);
            });

            Assert.All(pack.FeatureSpecs, static spec =>
            {
                Assert.Contains("Feature:", spec, StringComparison.Ordinal);
                Assert.Contains("Scenario:", spec, StringComparison.Ordinal);
            });

            Assert.NotNull(pack.DecisionHeads);
            Assert.All(pack.DecisionHeads, static head =>
            {
                Assert.Equal("Rank16BilinearAwr", head.HeadKind);
                Assert.True(head.IsCalibrated);
                Assert.True(head.ReportEce <= 0.03, $"Expected ECE <= 0.03, got {head.ReportEce}");
            });
        }
    }

    [Fact]
    public async Task ImportingAllFivePacksAndEvaluating32CounterfactualFoilsYieldsZeroFalsePositives()
    {
        var ct = TestContext.Current.CancellationToken;
        var brain = new BrainId("wave6-flagship-verify");
        var arenaHost = new KnowledgeArenaHost(new InMemoryGraphBCsrStore(), TimeProvider.System);
        var gateHost = new DecisionGateHost(TimeProvider.System);
        var packsDir = Path.Combine(AppContext.BaseDirectory, "Packs");

        foreach (var file in PackFiles)
        {
            var pack = FlagshipKnowledgePackCatalog.DeserializePack(File.ReadAllText(Path.Combine(packsDir, file)));
            var imported = await arenaHost.ImportPackAsync(brain, pack, ct);
            Assert.True(imported > 0, $"Expected ImportPackAsync > 0 for {pack.PackId}");

            foreach (var head in pack.DecisionHeads ?? [])
            {
                await gateHost.MountSkillHeadAsync(brain, pack.PackId, head, ct: ct);
            }
        }

        Assert.Equal(32, CounterfactualFoils.Length);
        var falsePositives = 0;
        foreach (var foil in CounterfactualFoils)
        {
            var batch = await gateHost.EvaluateBatchAsync(brain, foil, ct: ct);
            Assert.Equal(5, batch.Matches.Length);
            if (batch.BestMatch is not null || batch.Matches.Any(static m => !m.Result.Abstained))
            {
                falsePositives++;
            }
        }

        Assert.Equal(0, falsePositives);
    }

    private static void AssertZeroPii(string json)
    {
        Assert.DoesNotContain("chat:msg:", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("episode:", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("turn:", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(@":\\", json, StringComparison.Ordinal);
        Assert.DoesNotContain("/Users/", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/home/", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/var/", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/tmp/", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("@", json, StringComparison.Ordinal);
    }

    private sealed class InMemoryGraphBCsrStore : IGraphBCsrStore
    {
        private readonly Dictionary<string, byte[]> _blobs = new(StringComparer.Ordinal);

        public ValueTask<byte[]?> TryLoadSnapshotAsync(BrainId brain, CancellationToken ct = default)
            => ValueTask.FromResult(_blobs.TryGetValue(brain.Value, out var bytes) ? bytes : null);

        public ValueTask SaveSnapshotAsync(BrainId brain, ReadOnlyMemory<byte> csrBinary, CancellationToken ct = default)
        {
            _blobs[brain.Value] = csrBinary.ToArray();
            return ValueTask.CompletedTask;
        }
    }
}
