using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Nvidia.Software.Spark.Bench;
using Nvidia.Software.Spark.Internal;
using Xunit;

namespace Nvidia.Software.Spark.Specs;

/// <summary>Facts about the bench tool in <c>eng/spark/bench</c>. Every speed here comes from a fake engine and measures nothing.</summary>
public sealed class NvidiaSparkBenchFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static string Recorded(string name)
    {
        using var stream = typeof(NvidiaSparkBenchFacts).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"No embedded file {name}.");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    [Fact]
    public void AComposeFileLeavesNoTokenAddressUserOrPathInTheConfig()
    {
        const string compose = """
            services:
              vllm-ray-head:
                environment:
                  - HF_TOKEN=hf_SecretTokenInEnvironment
                  - VLLM_HOST_IP=192.168.100.1
                command:
                  - >
                    ray start --head --node-ip-address=192.168.100.1 --port=6379 &&
                    vllm serve /home/somebody/models/DeepSeek-V4-Flash-NVFP4
                    --served-model-name deepseek-v4-flash
                    --host 192.168.100.1 --port 8001
                    --api-key hf_SecretTokenInCommand
                    --hf-token=${HF_TOKEN:-hf_SecretDefault}
                    --kv-cache-dtype 10.20.30.40
                    --tensor-parallel-size 2
                    --gpu-memory-utilization ${GPU_SHARE:-0.71}
                    --max-model-len ${MODEL_LEN:-12288}
                    --speculative-config '{"method":"mtp","num_speculative_tokens":2,"model":"/home/somebody/draft","token":"hf_SecretInJson"}'
                    --enable-prefix-caching
              other:
                command: --seed 7
            """;
        const string env = """
            # comment
            HF_TOKEN=hf_SecretInEnvFile
            MODEL_LEN="16384"
            """;

        var flags = BenchScrub.Flags(compose, env);
        var json = BenchFiles.WriteConfig(new BenchConfig(
            "T1",
            flags,
            new BenchImageDigests($"sha256:{new string('a', 64)}", null),
            BenchScrub.CleanVersion("0.20.1 on 192.168.100.1"),
            "0123abc",
            BenchRunner.BenchVersion,
            new(StringComparer.Ordinal) { [BenchPass.Greedy] = new(0, 42, 512), [BenchPass.Chat] = new(null, 42, 512) }));

        foreach (var secret in new[] { "Secret", "hf_", "192.168", "10.20", "somebody", "/", "8001", "6379" })
        {
            Assert.DoesNotContain(secret, json, StringComparison.Ordinal);
        }

        Assert.Equal(
            new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                ["api-key"] = BenchScrub.NotRecorded,
                ["enable-prefix-caching"] = "true",
                ["gpu-memory-utilization"] = "0.71",
                ["hf-token"] = BenchScrub.NotRecorded,
                ["host"] = BenchScrub.NotRecorded,
                ["kv-cache-dtype"] = BenchScrub.NotRecorded,
                ["max-model-len"] = "16384",
                ["model"] = "DeepSeek-V4-Flash-NVFP4",
                ["port"] = BenchScrub.NotRecorded,
                ["served-model-name"] = "deepseek-v4-flash",
                ["speculative-config.method"] = "mtp",
                ["speculative-config.model"] = "draft",
                ["speculative-config.num_speculative_tokens"] = "2",
                ["speculative-config.token"] = BenchScrub.NotRecorded,
                ["tensor-parallel-size"] = "2",
            },
            flags);

        using var config = JsonDocument.Parse(json);
        Assert.Equal(
            ["trial_id", "flags", "image_digests", "engine_version", "commit", "bench_version", "sampling_settings"],
            config.RootElement.EnumerateObject().Select(static key => key.Name));
        Assert.Equal(JsonValueKind.Null, config.RootElement.GetProperty("engine_version").ValueKind);
        Assert.Equal(JsonValueKind.Null, config.RootElement.GetProperty("image_digests").GetProperty("worker").ValueKind);
        Assert.False(config.RootElement.GetProperty("sampling_settings").GetProperty("chat").TryGetProperty("temperature", out _));
    }

    [Fact]
    public void TheSummaryIsMadeAgainByteForByteFromTheRecordedRunsAndKeepsTheEnginePassApart()
    {
        var runs = Recorded("bench-runs.jsonl");
        var summary = BenchSummary.Write(BenchFiles.ReadRuns(runs));
        Assert.Equal(Recorded("bench-summary.md").ReplaceLineEndings("\r\n"), summary);
        Assert.Equal(runs.ReplaceLineEndings("\r\n"), BenchFiles.WriteRuns(BenchFiles.ReadRuns(runs)));

        // Without the engine pass, its own section goes and nothing else changes.
        var without = BenchSummary.Write([.. BenchFiles.ReadRuns(runs).Where(static row => row.Pass != BenchPass.Engine)]);
        var start = summary.IndexOf("\r\n## Engine alone", StringComparison.Ordinal);
        var end = summary.IndexOf("\r\n## Quality tasks", StringComparison.Ordinal);
        Assert.InRange(start, 0, end);
        Assert.Equal(without, summary.Remove(start, end - start));
    }

    [Fact]
    public void AContendedCellShowsNoFiguresAndCountsInNoMedian()
    {
        static BenchRow Row(string prompt, double speed, bool contended) => new(
            BenchPass.Greedy, prompt, 1, 1, 0, 200, null, 100, 1000, 10, 50, speed, 50, "stop", null, null, contended, null, null, null);

        var summary = BenchSummary.Write([Row("a", 20, false), Row("b", 900, true), Row("c", 30, false)]);

        Assert.Contains("Median single-stream decode speed: 25.0 tokens per second over 2 requests.", summary, StringComparison.Ordinal);
        Assert.Contains("| b | 1 | 1 | 0 | 0 | contended | | | | | |", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("900", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void TheQualitySetHasTwentyFiveTasksAndEachRuleTellsARightAnswerFromAWrongOne()
    {
        var tasks = BenchQuality.ReadTasks(Recorded("tasks.json"));
        Assert.Equal(25, tasks.Select(static task => task.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(
            [(BenchTask.Edit, 5), (BenchTask.Question, 10), (BenchTask.ToolCall, 10)],
            tasks.GroupBy(static task => task.Kind).Select(static kind => (kind.Key, kind.Count())).OrderBy(static kind => kind.Key, StringComparer.Ordinal));

        foreach (var task in tasks)
        {
            Assert.False(BenchQuality.Passes(task, string.Empty, []), $"{task.Id} passes an empty answer.");
            if (task.Kind != BenchTask.ToolCall)
            {
                Assert.True(BenchQuality.Passes(task, task.Reference.GetString()!, []), $"{task.Id} refuses its reference answer.");

                // For an edit the prompt holds the code as it was: an answer that changes nothing does not pass.
                Assert.False(BenchQuality.Passes(task, task.Prompt, []), $"{task.Id} passes its own prompt.");
                continue;
            }

            var right = task.Reference.GetRawText();
            Assert.True(Calls(task.Function!, right), $"{task.Id} refuses its reference answer.");
            Assert.False(Calls("other_function", right), $"{task.Id} accepts another function.");
            Assert.False(BenchQuality.Passes(task, string.Empty, [new(task.Function!, right), new(task.Function!, right)]), $"{task.Id} accepts two calls.");
            Assert.False(Calls(task.Function!, "{}"), $"{task.Id} accepts no arguments.");
            Assert.False(Calls(task.Function!, right[..^1]), $"{task.Id} accepts arguments that do not parse.");
            Assert.False(Calls(task.Function!, $$"""{{{right.Trim()[1..^1]}},"undeclared":1}"""), $"{task.Id} accepts an undeclared argument.");

            bool Calls(string function, string arguments) => BenchQuality.Passes(task, string.Empty, [new(function, arguments)]);
        }

        var lamp = tasks.Single(static task => task.Function == "light_set");
        Assert.False(BenchQuality.Passes(lamp, string.Empty, [new("light_set", """{"room":"kitchen","on":"true","brightness":40}""")]));
        Assert.False(BenchQuality.Passes(lamp, string.Empty, [new("light_set", """{"room":"kitchen","on":true,"brightness":50}""")]));
        var route = tasks.Single(static task => task.Function == "route_plan");
        Assert.False(BenchQuality.Passes(route, string.Empty, [new("route_plan", """{"start":"Ghent","destination":"Bruges","mode":"bike"}""")]));
    }

    [Fact]
    public async Task AWholeRunThroughTheRealGatewayWritesEveryFileAndSendsWhatTheCardAsksFor()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        host.HealthRequestsPerRead = 1;
        host.Machine.OnRun = static (_, _) => new SparkProcessResult(0, $"example/engine@sha256:{new string('a', 64)}", string.Empty);
        var tasks = BenchQuality.ReadTasks(Recorded("tasks.json"));
        var engine = new StreamingEngine(host, tasks);
        var folder = new Dictionary<string, string>(StringComparer.Ordinal);

        await Bench(host, folder).RunAsync(Trial(qualityRuns: 3), Prompts(), tasks, Ct);

        Assert.Equal(
            [BenchFiles.Config, BenchFiles.EngineAfter, BenchFiles.EngineBefore, BenchFiles.Memory, BenchFiles.Runs, BenchFiles.Summary],
            folder.Keys.Order(StringComparer.Ordinal));
        var rows = BenchFiles.ReadRuns(folder[BenchFiles.Runs]);
        Assert.All(rows, static row => Assert.True(row is { Succeeded: true, Contended: false, CompletionTokens: > 0, TtftMs: > 0 }, $"{row}"));

        // Two passes of five prompts, each with one warm-up and five measured runs at 1, 2 and 4 streams.
        Assert.Equal(2 * 5 * 6 * (1 + 2 + 4), rows.Count(static row => row.Pass is BenchPass.Greedy or BenchPass.Chat));
        Assert.Equal(2 * 5 * (1 + 2 + 4), rows.Count(static row => row is { Pass: BenchPass.Greedy or BenchPass.Chat, Run: 0 }));
        Assert.Equal(6, rows.Count(static row => row.Pass == BenchPass.Cached));
        Assert.Equal(75, rows.Count(static row => row is { Pass: BenchPass.Quality, Passed: true }));
        Assert.All(rows.Where(static row => row.Prompt == BenchPrompt.ToolCall), static row => Assert.True(row.ToolCallParses));
        Assert.All(rows.Where(static row => row is { Pass: BenchPass.Greedy, Streams: 2 }), static row => Assert.Equal((24L, 48L, 36L), (row.CellDrafts, row.CellDraftTokens, row.CellAcceptedTokens)));

        var sent = engine.Bodies.ToArray();
        Assert.Equal(rows.Count, sent.Length);
        Assert.All(sent, static body => Assert.True(
            body.GetProperty("stream").GetBoolean()
            && body.GetProperty("stream_options").GetProperty("include_usage").GetBoolean()
            && body.GetProperty("seed").GetInt32() == BenchRunner.Seed));
        var matrix = sent.Take(426).ToArray();
        Assert.All(matrix, static body => Assert.Equal(512, body.GetProperty("max_tokens").GetInt32()));
        Assert.All(matrix[..210], static body => Assert.Equal(0, body.GetProperty("temperature").GetDouble()));
        Assert.All(matrix[210..420], static body => Assert.False(
            body.TryGetProperty("temperature", out _) || body.TryGetProperty("top_p", out _) || body.TryGetProperty("frequency_penalty", out _)));

        // A fresh marker opens every prompt, except in the cached cell, where all six are the same.
        string[] openings = [.. matrix.Select(static body => body.GetProperty("messages")[0].GetProperty("content").GetString()!)];
        Assert.Equal(420, openings[..420].Distinct(StringComparer.Ordinal).Count());
        Assert.Single(openings[420..].Distinct(StringComparer.Ordinal));

        Assert.Equal(2 * ((2 * 5 * 3) + 1 + 3), BenchFiles.ReadMemory(folder[BenchFiles.Memory]).Count);
        Assert.Contains("| 1 | 25 | 25 | 0 | none |", folder[BenchFiles.Summary], StringComparison.Ordinal);
        Assert.DoesNotContain("Engine alone", folder[BenchFiles.Summary], StringComparison.Ordinal);
        foreach (var file in folder.Values)
        {
            Assert.DoesNotContain("127.0.0.1", file, StringComparison.Ordinal);
            Assert.DoesNotContain(".invalid", file, StringComparison.Ordinal);
            Assert.DoesNotContain("lighthouse", file, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("/v1/images/generations", "flux-schnell", false, 200)]
    [InlineData("/v1/chat/completions", BenchRunner.Model, true, 499)]
    public async Task SomeoneElsesRequestMarksTheCellItRanInAndTheCellsOfTheNextTenMinutes(string endpoint, string model, bool stream, int status)
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        host.HealthRequestsPerRead = 1;
        var metrics = (NvidiaSparkMetrics)host.Services.GetService(typeof(NvidiaSparkMetrics))!;
        var engine = new StreamingEngine(host, []);
        var folder = new Dictionary<string, string>(StringComparer.Ordinal);

        host.Machine.OnRun = static (_, _) => new SparkProcessResult(0, $"example/engine@sha256:{new string('a', 64)}", string.Empty);

        // Each cell moves the gateway's clock on by a minute. A stranger's request ends in the eighth cell, after it had started in the seventh.
        var cells = 0;
        await Bench(host, folder, _ =>
        {
            host.Clock.Advance(TimeSpan.FromMinutes(1));
            if (++cells == 7)
            {
                metrics.Record(new SparkMetricEntryWire(Seconds(host) + 1, endpoint, model, model, stream, status, 70_000, null, 0, 0, 0, null, 0, []));
            }
        }).RunAsync(Trial(qualityRuns: 0), Prompts(), [], Ct);

        var contended = BenchFiles.ReadRuns(folder[BenchFiles.Runs])
            .GroupBy(static row => (row.Pass, row.Prompt, row.Streams))
            .Select(static cell => cell.First().Contended)
            .ToArray();
        Assert.Equal(31, contended.Length);
        Assert.Equal(Enumerable.Range(7, 12), Enumerable.Range(1, 31).Where(cell => contended[cell - 1]));
        Assert.Equal(426, engine.Bodies.Count);
    }

    [Fact]
    public async Task ACellWithoutTheGatewaysRowsOfItsOwnRequestsIsMarked()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        host.HealthRequestsPerRead = 1;
        var metrics = (NvidiaSparkMetrics)host.Services.GetService(typeof(NvidiaSparkMetrics))!;
        var engine = new StreamingEngine(host, []);
        host.Machine.OnRun = static (_, _) => new SparkProcessResult(0, $"example/engine@sha256:{new string('a', 64)}", string.Empty);
        var folder = new Dictionary<string, string>(StringComparer.Ordinal);

        // The gateway forgets its rows while the fourth of the first cell's six requests runs. Who else was there is then not known.
        var answer = host.Engines.OnStream!;
        host.Engines.OnStream = body =>
        {
            if (engine.Bodies.Count == 3) { metrics.Reset(); }
            return answer(body);
        };
        List<string> said = [];
        await Bench(host, folder, said.Add).RunAsync(Trial(qualityRuns: 0), Prompts(), [], Ct);

        Assert.Equal(
            Enumerable.Repeat(true, 6).Concat(Enumerable.Repeat(false, 420)),
            BenchFiles.ReadRuns(folder[BenchFiles.Runs]).Select(static row => row.Contended));
        Assert.Equal("greedy short-prose x1: 6 of 6 requests answered, contended: the gateway has no row of 3", said[0]);
        Assert.Equal("greedy short-prose x2: 12 of 12 requests answered", said[1]);
    }

    [Fact]
    public async Task AnEngineThatIsBusyBeforeACellMarksIt()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        host.HealthRequestsPerRead = 1;
        _ = new StreamingEngine(host, []) { Running = 1 };
        var folder = new Dictionary<string, string>(StringComparer.Ordinal);

        await Bench(host, folder).RunAsync(Trial(qualityRuns: 0), Prompts(), [], Ct);

        Assert.All(BenchFiles.ReadRuns(folder[BenchFiles.Runs]), static row => Assert.True(row.Contended));
        Assert.DoesNotMatch(@"Median single-stream decode speed: \d", folder[BenchFiles.Summary]);
    }

    [Fact]
    public async Task TheEnginePassGoesStraightToTheEngineAndJoinsTheFolderApart()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        host.HealthRequestsPerRead = 1;
        var metrics = (NvidiaSparkMetrics)host.Services.GetService(typeof(NvidiaSparkMetrics))!;
        _ = new StreamingEngine(host, []);
        var folder = new Dictionary<string, string>(StringComparer.Ordinal);
        await Bench(host, folder).RunAsync(Trial(qualityRuns: 0), Prompts(), [], Ct);
        var matrix = BenchFiles.ReadRuns(folder[BenchFiles.Runs]);
        var config = folder[BenchFiles.Config];

        // The pass runs on the head node, so the tool and the gateway have one clock.
        Task EnginePassAsync(Uri engine, Action<string>? afterCell = null)
            => new BenchRunner(host.Client, host.Client.BaseAddress!, new MemoryOutput(folder, afterCell), host.Clock) { Settle = TimeSpan.Zero }
                .RunEnginePassAsync(engine, folder[BenchFiles.Runs], folder[BenchFiles.Memory], Prompts(), Ct);

        var elsewhere = EnginePassAsync(new Uri("http://engine.invalid:8001"));
        await Assert.ThrowsAsync<BenchException>(() => elsewhere);

        for (var again = 0; again < 2; again++)
        {
            await EnginePassAsync(LoopbackEngine.Address);
            var rows = BenchFiles.ReadRuns(folder[BenchFiles.Runs]);
            Assert.Equal(matrix, rows.Take(matrix.Count));
            Assert.Equal(210, rows.Skip(matrix.Count).Count(static row => row.Pass == BenchPass.Engine));
            Assert.Equal(matrix.Count + 210, rows.Count);

            // The matrix ended just now, but those requests were the tool's own. The pass itself leaves no row at the gateway.
            Assert.DoesNotContain(rows, static row => row.Contended);
            Assert.Equal(matrix.Count, metrics.Snapshot().Count);
        }

        Assert.Equal(config, folder[BenchFiles.Config]);
        Assert.Contains("## Engine alone", folder[BenchFiles.Summary], StringComparison.Ordinal);

        // Somebody's chat through the gateway marks the pass, and not the matrix before it.
        var cells = 0;
        await EnginePassAsync(LoopbackEngine.Address, _ =>
        {
            host.Clock.Advance(TimeSpan.FromMinutes(1));
            if (++cells == 3) { metrics.Record(new SparkMetricEntryWire(Seconds(host) + 1, "/v1/chat/completions", "intochat/auto", BenchRunner.Model, true, 200, 70_000, null, 5, 5, 10, null, 0, [])); }
        });
        var marked = BenchFiles.ReadRuns(folder[BenchFiles.Runs]).GroupBy(static row => (row.Pass, row.Prompt, row.Streams)).Select(static cell => cell.First().Contended).ToArray();
        Assert.Equal(Enumerable.Range(31 + 3, 12), Enumerable.Range(1, marked.Length).Where(cell => marked[cell - 1]));
    }

    [Theory]
    [InlineData("data: {\"choices\":[{\"delta\":{\"content\":\"hi\"}}]}\n\n", "cut_off")]
    [InlineData("data: {\"choices\":[{\"delta\":{\"content\":\"hi\"}}]}\n\ndata: [DONE]\n\n", "no_usage")]
    [InlineData("data: {\"error\":{\"message\":\"at 192.168.100.1\"}}\n\ndata: [DONE]\n\n", "engine_error")]
    [InlineData("data: {oops\n\n", "bad_stream")]
    public async Task ABrokenAnswerIsOneFixedWordAndNoFigure(string answer, string word)
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        host.HealthRequestsPerRead = 1;
        _ = new StreamingEngine(host, []);
        host.Engines.OnStream = _ => answer;

        // The tool hangs up on a stream that it cannot read, here while the engine still has more to send.
        host.Engines.Stuck = word == "bad_stream";
        var folder = new Dictionary<string, string>(StringComparer.Ordinal);

        using var http = BenchRunner.NewClient();
        await new BenchRunner(http, host.Client.BaseAddress!, new MemoryOutput(folder, null), TimeProvider.System) { Settle = TimeSpan.FromMilliseconds(100) }
            .RunAsync(Trial(qualityRuns: 0), Prompts(), [], Ct);

        // A request that broke off is still the tool's own.
        Assert.All(BenchFiles.ReadRuns(folder[BenchFiles.Runs]), row => Assert.Equal((word, false), (row.Error, row.Contended)));
        Assert.DoesNotContain("192.168", string.Concat(folder.Values), StringComparison.Ordinal);
        Assert.DoesNotMatch(@"Median single-stream decode speed: \d", folder[BenchFiles.Summary]);
    }

    [Fact]
    public async Task AGatewayWithoutTheEngineBlockIsRefusedAndNothingIsWritten()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        host.HealthRequestsPerRead = 1;
        host.Engines.Up.Clear();
        var folder = new Dictionary<string, string>(StringComparer.Ordinal);

        await Assert.ThrowsAsync<BenchException>(() => Bench(host, folder).RunAsync(Trial(qualityRuns: 1), Prompts(), [], Ct));

        Assert.Empty(folder);
    }

    [Fact]
    public async Task ACellCountsItsOwnDraftsWhenTheGatewayAnswersFromAStatusThatIsSecondsOld()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        host.HealthRequestsPerRead = 3;
        _ = new StreamingEngine(host, []);
        host.Machine.OnRun = static (_, _) => new SparkProcessResult(0, $"example/engine@sha256:{new string('a', 64)}", string.Empty);
        await host.ReadStatusAsync(Ct);
        var folder = new Dictionary<string, string>(StringComparer.Ordinal);

        await Bench(host, folder).RunAsync(Trial(qualityRuns: 0), Prompts(), [], Ct);

        var rows = BenchFiles.ReadRuns(folder[BenchFiles.Runs]);
        Assert.Equal(426, rows.Count);
        foreach (var cell in rows.GroupBy(static row => (row.Pass, row.Prompt, row.Streams)))
        {
            Assert.All(cell, row => Assert.Equal((2L * cell.Count(), 4L * cell.Count(), 3L * cell.Count()), (row.CellDrafts, row.CellDraftTokens, row.CellAcceptedTokens)));
        }
    }

    [Fact]
    public async Task AGatewayThatDoesNotReadItsEngineAnyMoreEndsTheRun()
    {
        await using var host = await NvidiaSparkTestHost.StartAsync(Ct);
        _ = new StreamingEngine(host, []);
        await host.ReadStatusAsync(Ct);
        host.Clock.Advance(TimeSpan.FromHours(1));

        var error = await Assert.ThrowsAsync<BenchException>(() => Bench(host, new(StringComparer.Ordinal)).RunAsync(Trial(qualityRuns: 0), Prompts(), [], Ct));

        Assert.Equal("The gateway does not read its engine any more.", error.Message);
    }

    private static double Seconds(NvidiaSparkTestHost host) => host.Clock.GetUtcNow().ToUnixTimeMilliseconds() / 1000.0;

    private static BenchTrial Trial(int qualityRuns) => new("T0", "0123abc", new(StringComparer.Ordinal) { ["max-num-seqs"] = "4" }, qualityRuns);

    private static BenchPrompt[] Prompts() => [.. BenchPrompt.Kinds.Select(static kind => new BenchPrompt(
        kind,
        Recorded($"{kind}.txt").ReplaceLineEndings("\n").Trim(),
        kind == BenchPrompt.ToolCall ? Recorded($"{kind}.tools.json") : null))];

    private static BenchRunner Bench(NvidiaSparkTestHost host, Dictionary<string, string> folder, Action<string>? afterCell = null) => new(
        host.Client,
        host.Client.BaseAddress!,
        new MemoryOutput(folder, afterCell),
        TimeProvider.System)
    {
        Settle = TimeSpan.Zero,
    };

    private sealed class MemoryOutput(Dictionary<string, string> folder, Action<string>? afterCell) : IBenchOutput
    {
        public Task WriteAsync(string file, string text, CancellationToken ct)
        {
            folder[file] = text;
            return Task.CompletedTask;
        }

        public void Say(string line) => afterCell?.Invoke(line);
    }

    /// <summary>
    /// Stands behind the gateway and answers like an engine that speculates: each answer is two drafts of two tokens, of which three
    /// are accepted. A quality task gets its reference answer, and any other request with tools gets a call in two parts.
    /// </summary>
    private sealed class StreamingEngine
    {
        private readonly Dictionary<string, BenchTask> _tasks;
        private readonly Lock _gate = new();
        private int _answers;

        public StreamingEngine(NvidiaSparkTestHost host, BenchTask[] tasks)
        {
            _tasks = tasks.ToDictionary(static task => task.Prompt, StringComparer.Ordinal);
            host.Engines.OnStream = body =>
            {
                // One answer at a time, so the metrics page never goes back to an older count.
                lock (_gate)
                {
                    var answer = Answer(body);
                    WriteMetrics(host);
                    return answer;
                }
            };
            WriteMetrics(host);
        }

        public ConcurrentQueue<JsonElement> Bodies { get; } = new();

        public int Running { get; init; }

        private void WriteMetrics(NvidiaSparkTestHost host) => host.Engines.MetricsPage = string.Create(CultureInfo.InvariantCulture, $$"""
            vllm:num_requests_running{engine="0"} {{Running}}
            vllm:num_requests_waiting{engine="0"} 0
            vllm:spec_decode_num_drafts_total{engine="0"} {{2 * _answers}}
            vllm:spec_decode_num_draft_tokens_total{engine="0"} {{4 * _answers}}
            vllm:spec_decode_num_accepted_tokens_total{engine="0"} {{3 * _answers}}
            """);

        private string Answer(string body)
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement.Clone();
            Bodies.Enqueue(root);
            _answers++;

            _tasks.TryGetValue(root.GetProperty("messages")[root.GetProperty("messages").GetArrayLength() - 1].GetProperty("content").GetString()!, out var task);
            string[] deltas = task is { Kind: not BenchTask.ToolCall }
                ? [$$"""{"content":{{task.Reference.GetRawText()}}}"""]
                : root.TryGetProperty("tools", out _)
                    ? Call(task?.Function ?? "calendar_move_meeting", task?.Reference.GetRawText() ?? """{"title":"Planning"}""")
                    : ["""{"reasoning":"Let me see."}""", """{"content":"One "}""", """{"content":"two."}"""];

            var text = new StringBuilder();
            foreach (var delta in deltas) { text.Append(CultureInfo.InvariantCulture, $$$"""data: {"choices":[{"delta":{{{delta}}}}]}""").Append("\n\n"); }
            text.Append("""data: {"choices":[{"delta":{},"finish_reason":"stop"}]}""").Append("\n\n");
            text.Append("""data: {"choices":[],"usage":{"prompt_tokens":30,"completion_tokens":7,"total_tokens":37}}""").Append("\n\n");
            return text.Append("data: [DONE]\n\n").ToString();
        }

        private static string[] Call(string name, string arguments)
        {
            var half = arguments.Length / 2;
            return
            [
                $$$"""{"tool_calls":[{"index":0,"function":{"name":"{{{name}}}","arguments":{{{Quote(arguments[..half])}}}}}]}""",
                $$$"""{"tool_calls":[{"index":0,"function":{"arguments":{{{Quote(arguments[half..])}}}}}]}""",
            ];
        }

        private static string Quote(string text) => $"\"{JsonEncodedText.Encode(text)}\"";
    }
}
