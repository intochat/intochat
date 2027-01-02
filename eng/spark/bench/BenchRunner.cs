using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Nvidia.Software.Spark.Internal;

namespace Nvidia.Software.Spark.Bench;

/// <summary>One of the five prompt kinds. Tools is the request's <c>tools</c> array.</summary>
internal sealed record BenchPrompt(string Kind, string Text, string? Tools = null)
{
    public const string ShortProse = "short-prose";
    public const string LongProse = "long-prose";
    public const string CodeWriting = "code-writing";
    public const string CodeEditing = "code-editing";
    public const string ToolCall = "tool-call";

    public static IReadOnlyList<string> Kinds { get; } = [ShortProse, LongProse, CodeWriting, CodeEditing, ToolCall];
}

/// <summary>What a person states about a run, next to what the tool reads from the gateway.</summary>
internal sealed record BenchTrial(string Id, string Commit, SortedDictionary<string, string> Flags, int QualityRuns);

/// <summary>Where a run goes: the files of its result folder, and one line per cell for the person who waits.</summary>
internal interface IBenchOutput
{
    Task WriteAsync(string file, string text, CancellationToken ct);

    void Say(string line);
}

internal sealed class BenchException(string message) : Exception(message);

/// <summary>
/// Sends the matrix through the gateway, where every caller queues. The one exception is the engine pass, which goes straight to
/// the engine over loopback and is kept apart. The status comes from the gateway in both cases.
/// </summary>
internal sealed class BenchRunner(
    HttpClient http,
    Uri gateway,
    IBenchOutput output,
    TimeProvider clock)
{
    public const string BenchVersion = "1";
    public const string Model = "deepseek-v4-flash";
    public const int MeasuredRuns = 5;
    public const int Seed = 42;
    public const int MaxTokens = 512;
    private const int QualityMaxTokens = 2048;
    private const double QuietSecondsBefore = 600;
    private static readonly TimeSpan s_requestLimit = TimeSpan.FromMinutes(10);
    private static readonly int[] s_streams = [1, 2, 4];

    /// <summary>
    /// The chat turn sends no temperature, top_p or penalty (<c>TurnPipeline.cs</c>, the ChatOptions of the turn), so nothing is
    /// sent here. Its output limit of 8192 is replaced by the 512 of the matrix.
    /// </summary>
    private static readonly SortedDictionary<string, BenchSampling> s_sampling = new(StringComparer.Ordinal)
    {
        [BenchPass.Greedy] = new(0, Seed, MaxTokens),
        [BenchPass.Chat] = new(null, Seed, MaxTokens),
        [BenchPass.Cached] = new(0, Seed, MaxTokens),
        [BenchPass.Engine] = new(0, Seed, MaxTokens),
        [BenchPass.Quality] = new(0, Seed, QualityMaxTokens),
    };

    private readonly List<BenchRow> _rows = [];
    private readonly List<BenchCell> _cells = [];
    private readonly List<BenchMemoryLine> _memory = [];
    private readonly List<BenchSpan> _others = [];
    private Dictionary<(double, string, int, double, int, int), int> _seen = [];
    private readonly long _startedAt = clock.GetTimestamp();

    /// <summary>How long the engine gets to report itself idle again after a cell, before the cell counts as shared.</summary>
    public TimeSpan Settle { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The runner limits each request itself. A proxy of this computer must not stand between it and the cluster. A request that
    /// breaks off is hung up at once: by default the connection stays open for two seconds, in which the engine works on.
    /// </summary>
    public static HttpClient NewClient()
        => new(new SocketsHttpHandler { UseProxy = false, ResponseDrainTimeout = TimeSpan.Zero }) { Timeout = Timeout.InfiniteTimeSpan };

    public async Task RunAsync(BenchTrial trial, IReadOnlyList<BenchPrompt> prompts, IReadOnlyList<BenchTask> tasks, CancellationToken ct)
    {
        var before = await ReadReadyGatewayAsync(ct);
        var engine = BenchScrub.Clean(before.Engine!);
        if (engine.ImageDigest is null || engine.WorkerImageDigest is null) { output.Say("The gateway names no image digest for a box; config.json says null there."); }
        await output.WriteAsync(BenchFiles.Config, BenchFiles.WriteConfig(new BenchConfig(
            trial.Id, trial.Flags, new BenchImageDigests(engine.ImageDigest, engine.WorkerImageDigest), engine.Version, trial.Commit, BenchVersion, s_sampling)), ct);
        await output.WriteAsync(BenchFiles.EngineBefore, BenchFiles.WriteEngine(engine), ct);

        var chat = new Uri(gateway, "/v1/chat/completions");
        foreach (var pass in (string[])[BenchPass.Greedy, BenchPass.Chat]) { await RunMatrixAsync(chat, pass, prompts, ct); }
        await RunCellAsync(BenchPass.Cached, BenchPrompt.LongProse, 1, CellRequests(chat, BenchPass.Cached, prompts.Single(static prompt => prompt.Kind == BenchPrompt.LongProse), 1, NewMarker()), ct);
        for (var run = 1; run <= trial.QualityRuns; run++) { await RunCellAsync(BenchPass.Quality, $"run-{run}", 1, QualityRequests(chat, tasks, run), ct); }

        var after = await ReadHealthAsync(ct);
        await output.WriteAsync(BenchFiles.EngineAfter, BenchFiles.WriteEngine(after.Engine ?? new SparkEngineWire()), ct);
    }

    /// <summary>Adds the engine pass to a folder that <see cref="RunAsync"/> wrote, in place of an earlier engine pass.</summary>
    public async Task RunEnginePassAsync(Uri engine, string runs, string memory, IReadOnlyList<BenchPrompt> prompts, CancellationToken ct)
    {
        if (!engine.IsLoopback) { throw new BenchException("The engine pass runs on the head node, straight at the engine's loopback address."); }

        await ReadReadyGatewayAsync(ct);
        _rows.AddRange(BenchFiles.ReadRuns(runs).Where(static row => row.Pass != BenchPass.Engine));
        _memory.AddRange(BenchFiles.ReadMemory(memory).Where(static line => line.Pass != BenchPass.Engine));

        // The folder's own requests may be minutes old. They were ours, so they do not make this pass contended.
        await ReadOthersAsync(_rows, ct);
        await RunMatrixAsync(new Uri(engine, "/v1/chat/completions"), BenchPass.Engine, prompts, ct);
    }

    private async Task RunMatrixAsync(Uri chat, string pass, IReadOnlyList<BenchPrompt> prompts, CancellationToken ct)
    {
        foreach (var prompt in prompts)
        {
            foreach (var streams in s_streams) { await RunCellAsync(pass, prompt.Kind, streams, CellRequests(chat, pass, prompt, streams, null), ct); }
        }
    }

    /// <summary>One warm-up run and the measured runs, each run being one request per stream at the same time.</summary>
    private IEnumerable<Func<CancellationToken, Task<BenchRow[]>>> CellRequests(Uri chat, string pass, BenchPrompt prompt, int streams, string? sameMarker)
        => Enumerable.Range(0, MeasuredRuns + 1).Select(run => (Func<CancellationToken, Task<BenchRow[]>>)(ct => Task.WhenAll(
            Enumerable.Range(0, streams).Select(async stream =>
            {
                var body = Body(s_sampling[pass], prompt.Text, prompt.Tools, sameMarker ?? NewMarker());
                var reply = await SendAsync(chat, body, ct);
                return Row(pass, prompt.Kind, streams, run, stream, reply, prompt.Tools is not null, null);
            }))));

    private IEnumerable<Func<CancellationToken, Task<BenchRow[]>>> QualityRequests(Uri chat, IReadOnlyList<BenchTask> tasks, int run)
        => tasks.Select(task => (Func<CancellationToken, Task<BenchRow[]>>)(async ct =>
        {
            var reply = await SendAsync(chat, Body(s_sampling[BenchPass.Quality], task.Prompt, task.Tools?.GetRawText(), null), ct);
            var passed = reply.Error is null && reply.Status == 200 && BenchQuality.Passes(task, reply.Content, reply.Calls);
            return [Row(BenchPass.Quality, task.Id, 1, run, 0, reply, task.Kind == BenchTask.ToolCall, passed)];
        }));

    private async Task RunCellAsync(string pass, string name, int streams, IEnumerable<Func<CancellationToken, Task<BenchRow[]>>> runs, CancellationToken ct)
    {
        // Rows the gateway wrote before this cell belong to others; the cells before it have taken theirs out.
        var before = await ReadIdleAsync(ct);
        await ReadOthersAsync([], ct);
        Remember("before", before);
        var start = Now();
        List<BenchRow> rows = [];
        foreach (var run in runs) { rows.AddRange(await run(ct)); }
        var end = Now();
        var after = await ReadIdleAsync(ct);
        Remember("after", after);

        // Through the gateway, the cell's own rows give its time on the gateway's clock. The engine pass leaves no rows, and runs on that clock.
        var (span, missing) = await ReadOthersAsync(pass == BenchPass.Engine ? [] : rows, ct);
        if (pass == BenchPass.Engine) { span = new BenchSpan(start, end); }
        var (one, two) = (before.Engine, after.Engine);
        _cells.Add(new BenchCell(_rows.Count, rows.Count, missing > 0 ? null : span, IsBusy(before) || IsBusy(after)));
        _rows.AddRange(rows.Select(row => row with
        {
            CellDrafts = two?.Drafts - one?.Drafts,
            CellDraftTokens = two?.DraftTokens - one?.DraftTokens,
            CellAcceptedTokens = two?.AcceptedTokens - one?.AcceptedTokens,
        }));
        MarkContended();

        await output.WriteAsync(BenchFiles.Runs, BenchFiles.WriteRuns(_rows), ct);
        await output.WriteAsync(BenchFiles.Memory, BenchFiles.WriteMemory(_memory), ct);
        await output.WriteAsync(BenchFiles.Summary, BenchSummary.Write(_rows), ct);
        var failed = rows.Count(static row => !row.Succeeded);
        output.Say($"{pass} {name} x{streams}: {rows.Count - failed} of {rows.Count} requests answered{(_rows[^1].Contended ? ", contended" : string.Empty)}{(missing > 0 ? $": the gateway has no row of {missing}" : string.Empty)}");

        void Remember(string when, SparkClusterHealthWire health) => _memory.Add(new BenchMemoryLine(
            Math.Round(clock.GetElapsedTime(_startedAt).TotalSeconds, 1), pass, name, streams, when, health.Pgx1, health.Pgx2));
    }

    /// <summary>
    /// A cell is contended when someone else's request ran during it or in the ten minutes before it. A row appears when its
    /// request ends, so a long one can show up cells later: every cell of this run is looked at again each time. A cell whose own
    /// rows are missing is contended too, because others' rows can be missing with them.
    /// </summary>
    private void MarkContended()
    {
        foreach (var cell in _cells)
        {
            var contended = cell.EngineBusy
                || cell.Span is not { } span
                || _others.Any(other => other.End >= span.Start - QuietSecondsBefore && other.Start <= span.End);
            for (var i = cell.FirstRow; i < cell.FirstRow + cell.RowCount; i++) { _rows[i] = _rows[i] with { Contended = contended }; }
        }
    }

    /// <summary>
    /// Reads the gateway's request rows that are new since the last read. A chat row with the status and token counts of one of
    /// <paramref name="own"/> is ours; all others came from someone else. Returns the time ours took, on the gateway's clock, and
    /// how many of ours have no row although the gateway answered them.
    /// </summary>
    private async Task<(BenchSpan? Ours, int Missing)> ReadOthersAsync(IReadOnlyList<BenchRow> own, CancellationToken ct)
    {
        List<BenchRow> waiting = [.. own.Where(static row => row.Status > 0)];
        BenchSpan? ours = null;
        for (var i = 0; ; i++)
        {
            var metrics = await GetAsync("/cluster/metrics?limit=2000", NvidiaSparkJsonContext.Default.SparkMetricsResponseWire, ct);
            Dictionary<(double, string, int, double, int, int), int> seen = [];
            foreach (var entry in metrics.Entries)
            {
                // Two requests can leave the same row, so equal rows are counted.
                var key = (entry.Ts, entry.Model, entry.Status, entry.WallMs, entry.PromptTokens, entry.CompletionTokens);
                seen[key] = seen.GetValueOrDefault(key) + 1;
                if (seen[key] <= _seen.GetValueOrDefault(key)) { continue; }

                var span = new BenchSpan(entry.Ts - (entry.WallMs / 1000), entry.Ts);
                var mine = entry is { Stream: true, RequestedModel: Model } ? waiting.FindIndex(row => IsRowOf(entry, row)) : -1;
                if (mine < 0)
                {
                    _others.Add(span);
                    continue;
                }

                waiting.RemoveAt(mine);
                ours = ours is null ? span : new BenchSpan(Math.Min(ours.Start, span.Start), Math.Max(ours.End, span.End));
            }

            // The gateway notices a request that this tool broke off a moment later.
            _seen = seen;
            if (waiting.Count == 0 || i == 3) { return (ours, waiting.Count); }
            await Task.Delay(Settle, clock, ct);
        }
    }

    /// <summary>The gateway gives a request that broke off a status of its own: 499 when this side hung up, 500 when the engine's did.</summary>
    private static bool IsRowOf(SparkMetricEntryWire entry, BenchRow row)
        => (entry.Status == row.Status && entry.PromptTokens == (row.PromptTokens ?? 0) && entry.CompletionTokens == (row.CompletionTokens ?? 0))
            || (row.Error is not null && entry.Status is 499 or 500);

    /// <summary>The engine's gauges trail its last answer a little, so a busy engine is asked again before it counts as busy.</summary>
    private async Task<SparkClusterHealthWire> ReadIdleAsync(CancellationToken ct)
    {
        var health = await ReadHealthAsync(ct);
        for (var i = 0; i < 3 && IsBusy(health); i++)
        {
            await Task.Delay(Settle, clock, ct);
            health = await ReadHealthAsync(ct);
        }

        return health;
    }

    private async Task<SparkClusterHealthWire> ReadReadyGatewayAsync(CancellationToken ct)
    {
        var health = await ReadHealthAsync(ct);
        if (!health.Backends.DeepSeekV4Flash) { throw new BenchException("The gateway says that the chat engine does not answer."); }
        if (health.Engine is null) { throw new BenchException("The gateway reports no engine block. It is an older build, or the engine's metrics page does not answer."); }

        // The gateway asks docker beside its first read of the engine, so the digests can come a moment later.
        for (var i = 0; i < 5 && (health.Engine?.ImageDigest is null || health.Engine.WorkerImageDigest is null); i++)
        {
            await Task.Delay(Settle, clock, ct);
            health = await ReadHealthAsync(ct);
        }

        return health.Engine is null ? throw new BenchException("The engine's metrics page stopped answering.") : health;
    }

    /// <summary>
    /// The gateway answers from what it read a few seconds ago. This waits until it has read the engine after this call began,
    /// so that the counts hold everything the tool has sent. An older gateway reads at each request and gives no age.
    /// </summary>
    private async Task<SparkClusterHealthWire> ReadHealthAsync(CancellationToken ct)
    {
        var asked = clock.GetTimestamp();
        for (var i = 0; i < 60; i++)
        {
            var waited = clock.GetElapsedTime(asked).TotalSeconds;
            var health = await GetAsync("/cluster/health", NvidiaSparkJsonContext.Default.SparkClusterHealthWire, ct);
            if (health.AgeSec is not { } age || age <= waited) { return health; }
            await Task.Delay(Settle, clock, ct);
        }

        throw new BenchException("The gateway does not read its engine any more.");
    }

    private async Task<T> GetAsync<T>(string path, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, CancellationToken ct)
    {
        try
        {
            return await http.GetFromJsonAsync(new Uri(gateway, path), type, ct) ?? throw new BenchException($"The gateway answered {path} with nothing.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            throw new BenchException($"The gateway did not answer {path}.");
        }
    }

    private static bool IsBusy(SparkClusterHealthWire health) => health.Engine is { RequestsRunning: > 0 } or { RequestsWaiting: > 0 };

    private double Now() => clock.GetUtcNow().ToUnixTimeMilliseconds() / 1000.0;

    /// <summary>The prefix cache works on whole blocks from the start of a prompt, tools included, so the marker comes first of all.</summary>
    private static string NewMarker() => RandomNumberGenerator.GetHexString(16, lowercase: true);

    private static byte[] Body(BenchSampling sampling, string prompt, string? tools, string? marker)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("model", Model);
            json.WriteStartArray("messages");
            if (marker is not null) { Message("system", $"[{marker}] You are a helpful assistant."); }
            Message("user", prompt);
            json.WriteEndArray();
            if (tools is not null)
            {
                json.WritePropertyName("tools");
                json.WriteRawValue(tools);
            }

            json.WriteNumber("max_tokens", sampling.MaxTokens);
            json.WriteNumber("seed", sampling.Seed);
            if (sampling.Temperature is { } temperature) { json.WriteNumber("temperature", temperature); }
            json.WriteBoolean("stream", true);
            json.WriteStartObject("stream_options");
            json.WriteBoolean("include_usage", true);
            json.WriteEndObject();
            json.WriteEndObject();

            void Message(string role, string content)
            {
                json.WriteStartObject();
                json.WriteString("role", role);
                json.WriteString("content", content);
                json.WriteEndObject();
            }
        }

        return buffer.ToArray();
    }

    private async Task<BenchReply> SendAsync(Uri chat, byte[] body, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(s_requestLimit);
        using var request = new HttpRequestMessage(HttpMethod.Post, chat) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        var reply = new BenchReply();
        var started = clock.GetTimestamp();
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            reply.Status = (int)response.StatusCode;
            if (response.IsSuccessStatusCode)
            {
                // Read on after [DONE]: the gateway writes its own row of this request before it ends the answer.
                await using var stream = await response.Content.ReadAsStreamAsync(limit.Token);
                await foreach (var item in SseParser.Create(stream).EnumerateAsync(limit.Token))
                {
                    if (reply.Done) { continue; }
                    reply.Read(item.Data, clock.GetElapsedTime(started));
                }

                reply.Error ??= !reply.Done ? "cut_off" : reply.CompletionTokens is null ? "no_usage" : null;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            reply.Error = "connection";
        }
        catch (JsonException)
        {
            reply.Error = "bad_stream";
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            reply.Error = "timeout";
        }

        if (!reply.Done) { reply.Wall = clock.GetElapsedTime(started); }
        return reply;
    }

    private static BenchRow Row(string pass, string prompt, int streams, int run, int stream, BenchReply reply, bool wantsCall, bool? passed)
    {
        var wall = Math.Max(reply.Wall.TotalSeconds, 0.001);
        var decode = wall - reply.FirstToken?.TotalSeconds;
        var answered = reply.Status is >= 200 and < 300 && reply.Error is null;
        return new BenchRow(
            pass, prompt, streams, run, stream, reply.Status, reply.Error,
            Round(reply.FirstToken?.TotalMilliseconds),
            Math.Round(wall * 1000, 2),
            reply.PromptTokens,
            reply.CompletionTokens,
            decode > 0 ? Round(reply.CompletionTokens / decode) : null,
            Round(reply.CompletionTokens / wall),
            reply.Finish,
            wantsCall && answered ? BenchQuality.Parses(reply.Calls) : null,
            passed,
            false, null, null, null);

        static double? Round(double? value) => value is { } known ? Math.Round(known, 2) : null;
    }

    private sealed record BenchSpan(double Start, double End);

    private sealed record BenchCell(int FirstRow, int RowCount, BenchSpan? Span, bool EngineBusy);

    /// <summary>A streamed answer as it comes in.</summary>
    private sealed class BenchReply
    {
        private readonly StringBuilder _content = new();
        private readonly SortedDictionary<int, (string Name, StringBuilder Arguments)> _calls = [];

        public int Status { get; set; }
        public string? Error { get; set; }
        public TimeSpan? FirstToken { get; private set; }
        public TimeSpan Wall { get; set; }
        public bool Done { get; private set; }
        public int? PromptTokens { get; private set; }
        public int? CompletionTokens { get; private set; }
        public string? Finish { get; private set; }
        public string Content => _content.ToString();
        public IReadOnlyList<BenchToolCall> Calls => [.. _calls.Values.Select(static call => new BenchToolCall(call.Name, call.Arguments.ToString()))];

        public void Read(string data, TimeSpan at)
        {
            if (data == "[DONE]")
            {
                Done = true;
                Wall = at;
                return;
            }

            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out _)) { Error = "engine_error"; }
            if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                PromptTokens = Count(usage, "prompt_tokens");
                CompletionTokens = Count(usage, "completion_tokens");
            }

            if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0) { return; }
            if (Text(choices[0], "finish_reason") is { } finish) { Finish = finish is "stop" or "length" or "tool_calls" ? finish : "other"; }
            if (!choices[0].TryGetProperty("delta", out var delta) || delta.ValueKind != JsonValueKind.Object) { return; }

            var content = Text(delta, "content");
            _content.Append(content);
            var calls = delta.TryGetProperty("tool_calls", out var list) && list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0;
            if (content?.Length > 0 || Text(delta, "reasoning")?.Length > 0 || Text(delta, "reasoning_content")?.Length > 0 || calls) { FirstToken ??= at; }
            if (!calls) { return; }

            foreach (var part in list.EnumerateArray())
            {
                var index = Count(part, "index") ?? 0;
                if (!_calls.TryGetValue(index, out var call)) { call = (string.Empty, new StringBuilder()); }
                if (part.TryGetProperty("function", out var function))
                {
                    call.Name += Text(function, "name");
                    call.Arguments.Append(Text(function, "arguments"));
                }

                _calls[index] = call;
            }
        }

        private static string? Text(JsonElement parent, string name)
            => parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        private static int? Count(JsonElement parent, string name)
            => parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var count) ? count : null;
    }
}
