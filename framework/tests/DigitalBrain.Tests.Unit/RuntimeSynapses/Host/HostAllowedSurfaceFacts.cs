using DigitalBrain.Runtime.Synapses.Tests.Unit.Compile;
using DigitalBrain.Units;
using static DigitalBrain.Runtime.Synapses.Tests.Unit.Host.HostDeployHarness;

namespace DigitalBrain.Runtime.Synapses.Tests.Unit.Host;

public sealed class HostAllowedSurfaceFacts
{
    [Fact]
    public async Task AUnitUsingTheAllowedSurfaceDeploys()
    {
        var outcome = await HostDeployHarness.Host(new Installs()).Deploy(Brain("ok"), Source(SynapseCompilerFacts.Budget + AllowedSurfaceCode), None, Ct);
        Assert.True(outcome.Status == DeployStatus.Deployed, outcome.Reason);
    }

    private const string AllowedSurfaceCode = """

        public sealed record Note(string Text);

        public sealed class TagAttribute : Attribute { public Type[] Types { get; set; } = []; }

        [Tag(Types = [typeof(List<string>), typeof(Note), typeof(Signal), typeof(System.Threading.CancellationToken), typeof(DigitalBrain.Runtime.Synapses.Tests.Unit.Host.IStageRead)])]
        public static class Tagged { }

        public static class Streams
        {
            public static async IAsyncEnumerable<int> Numbers()
            {
                await Task.Delay(1);
                yield return 1;
                yield return 2;
            }

            public static async Task<int> Sum()
            {
                var total = 0;
                await foreach (var n in Numbers()) { total += n; }
                return total;
            }
        }

        public static class Allowed
        {
            public static async Task<long> Measure(CancellationToken ct)
            {
                await Task.Delay(1, ct);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
                using var own = new CancellationTokenSource();
                own.Cancel();
                _ = typeof(Note).FullName + (typeof(Note) == typeof(Tagged) ? "" : "x");
                await new ValueTask(Task.CompletedTask);
                using var buffer = new System.IO.MemoryStream(new byte[4]);
                var note = new Note(nameof(Measure));
                return buffer.Length + note.ToString().Length + (note == new Note("x") ? 1 : 0) + Environment.NewLine.Length;
            }
        }
        """;

    [Fact]
    public async Task AUnitUsingCollectionExpressionsAndSpansDeploys()
    {
        var outcome = await HostDeployHarness.Host(new Installs()).Deploy(Brain("cx"), Source(SynapseCompilerFacts.Budget + CollectionAndSpanCode), None, Ct);
        Assert.True(outcome.Status == DeployStatus.Deployed, outcome.Reason);
    }

    private const string CollectionAndSpanCode = """

        [System.Runtime.CompilerServices.InlineArray(4)]
        public struct Four { private int first; }

        public sealed record Tag
        {
            public required string Name { get; init; }
        }

        public static class Shapes
        {
            public static int Sum(in Four four)
            {
                ReadOnlySpan<int> span = [1, 2, 3];
                List<int> list = [.. span, 4];
                int[] array = [5, 6];
                IReadOnlyList<string> names = ["a", "b"];
                var copy = four;
                copy[0] = 7;
                var tag = new Tag { Name = $"t{list.Count}" };
                var size = tag switch { { Name.Length: > 1 } => 2, _ => 1 };
                var total = 0;
                foreach (var item in span) { total += item; }
                foreach (var item in copy) { total += item; }
                return total + list.Count + array.Length + names.Count + size + tag.GetHashCode() % 1;
            }
        }
        """;

    [Fact]
    public async Task AUnitUsingWhatTheCompilerEmitsDeploys()
    {
        var outcome = await HostDeployHarness.Host(new Installs()).Deploy(Brain("ce"), Source(SynapseCompilerFacts.Budget + CompilerEmittedCode), None, Ct);
        Assert.True(outcome.Status == DeployStatus.Deployed, outcome.Reason);
    }

    private const string CompilerEmittedCode = """

        public sealed record Item
        {
            public required string Name { get; init; }
        }

        public static class Emitted
        {
            private static readonly System.Threading.Lock Gate = new();

            public static async Task<int> Later(CancellationToken ct)
            {
                await Task.Delay(1, ct);
                return 1;
            }

            public static IEnumerable<int> Count(int n)
            {
                for (var i = 0; i < n; i++) { yield return i; }
            }

            public static async IAsyncEnumerable<int> Stream([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
            {
                await Task.Delay(1, ct);
                yield return 1;
            }

            public static int Sum(params ReadOnlySpan<int> values)
            {
                var total = 0;
                foreach (var value in values) { total += value; }
                return total;
            }

            public static string Name(int n) => n switch { 1 => "one", 2 => "two" };

            public static int Read(ref readonly int value) => value;

            public static string Locked(Item item)
            {
                lock (Gate)
                {
                    var pool = System.Buffers.ArrayPool<int>.Create();
                    return $"{item.Name}:{Sum(1, 2, 3)}:{pool.GetHashCode() % 1}";
                }
            }
        }
        """;

    [Fact]
    public async Task NonCodeFilesRideInTheSourceAndItsHashButDoNotCompile()
    {
        var deployment = new FakeDeployment(new Installs());
        var host = HostDeployHarness.Host(new Installs(), deployment);
        var files = new Dictionary<string, string>
        {
            ["Budget.cs"] = SynapseCompilerFacts.Budget,
            ["spec.md"] = "# Weekly cap\nnot C# at all {",
            ["scenarios.json"] = "[{\"publish\": \"payments.charging\"}]",
        };

        var outcome = await host.Deploy(Brain("nc"), new SynapseSource(Key, files, null), None, Ct);

        Assert.True(outcome.Status == DeployStatus.Deployed, outcome.Reason);
        Assert.NotNull(deployment.LastBuild);
        Assert.Equal(["Budget.cs", "scenarios.json", "spec.md"], deployment.LastBuild.Files.Keys.Order(StringComparer.Ordinal));
        var changed = new Dictionary<string, string>(files) { ["spec.md"] = "# Weekly cap, revised" };
        Assert.NotEqual(outcome.Hash, host.Compiler.Compile(new SynapseSource(Key, changed, null)).Hash);
    }

    [Fact]
    public void AnOversizedNonCodeFileFailsTheBuild()
    {
        var files = new Dictionary<string, string> { ["Budget.cs"] = SynapseCompilerFacts.Budget, ["spec.md"] = new string('x', SynapseCompiler.MaxSidecarChars + 1) };

        var build = new SynapseCompiler(ReferenceSet.FromDefaultContext()).Compile(new SynapseSource(Key, files, null));

        Assert.False(build.Success);
        Assert.Contains(build.Diagnostics, d => d.Id == "DB0047" && d.File == "spec.md");
    }

    [Fact]
    public async Task ARefusedDeployKeepsTheStagedBuild()
    {
        var installs = new Installs();
        var deployment = new FakeDeployment(installs);
        var host = HostDeployHarness.Host(installs, deployment);
        var brain = Brain("st");
        Assert.Equal(DeployStatus.Deployed, (await host.Deploy(brain, Source(SynapseCompilerFacts.Budget), None, Ct)).Status);
        installs.Ask = true;
        var stagedSource = SynapseCompilerFacts.Budget + "\npublic static class StagedRevision { }";
        var staged = await host.Deploy(brain, Source(stagedSource), None, Ct);
        Assert.True(staged.Status == DeployStatus.Staged, $"{staged.Status} {staged.Reason} {string.Join(",", staged.Installs.Values)}");

        var refused = await host.Deploy(brain, Source(stagedSource + NetLeak), None, Ct);

        Assert.Equal(DeployStatus.Refused, refused.Status);
        Assert.Equal(staged.Hash, Assert.Single(await host.List(brain, Ct)).StagedHash);
    }
}
