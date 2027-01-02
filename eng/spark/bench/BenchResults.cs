using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Nvidia.Software.Spark.Internal;

namespace Nvidia.Software.Spark.Bench;

internal static class BenchPass
{
    public const string Greedy = "greedy";
    public const string Chat = "chat";
    public const string Cached = "cached";
    public const string Engine = "engine";
    public const string Quality = "quality";
}

/// <summary>
/// One request, one line of <c>runs.jsonl</c>. Run 0 is the warm-up. The cell figures are the engine's own counts over all
/// requests of the cell, so every line of a cell repeats them. No prompt or answer text is kept, and an error is one fixed word.
/// </summary>
internal sealed record BenchRow(
    string Pass,
    string Prompt,
    int Streams,
    int Run,
    int Stream,
    int Status,
    string? Error,
    double? TtftMs,
    double WallMs,
    int? PromptTokens,
    int? CompletionTokens,
    double? DecodeTokPerSec,
    double? WallTokPerSec,
    string? Finish,
    bool? ToolCallParses,
    bool? Passed,
    bool Contended,
    long? CellDrafts,
    long? CellDraftTokens,
    long? CellAcceptedTokens)
{
    [JsonIgnore]
    public bool Succeeded => Status is >= 200 and < 300 && Error is null;
}

/// <summary>What a pass sends. No temperature means that none is sent and the engine's own default holds.</summary>
internal sealed record BenchSampling(double? Temperature, int Seed, int MaxTokens);

internal sealed record BenchImageDigests(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Head,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Worker);

/// <summary>The keys of <c>config.json</c> are fixed. A value that is not known is written as null.</summary>
internal sealed record BenchConfig(
    string TrialId,
    SortedDictionary<string, string> Flags,
    BenchImageDigests ImageDigests,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? EngineVersion,
    string Commit,
    string BenchVersion,
    SortedDictionary<string, BenchSampling> SamplingSettings);

internal sealed record BenchMemoryLine(
    double ElapsedSec,
    string Pass,
    string Prompt,
    int Streams,
    string When,
    SparkNodeMemoryWire Head,
    SparkNodeMemoryWire? Worker);

/// <summary>Repository text files have CRLF line ends, so a file written here and the same file checked out are the same bytes.</summary>
internal static class BenchFiles
{
    public const string Config = "config.json";
    public const string Runs = "runs.jsonl";
    public const string EngineBefore = "engine-before.json";
    public const string EngineAfter = "engine-after.json";
    public const string Memory = "memory.jsonl";
    public const string Summary = "summary.md";

    private static readonly BenchJsonContext s_indented = new(new JsonSerializerOptions(BenchJsonContext.Default.Options)
    {
        WriteIndented = true,
        NewLine = "\r\n",
    });

    public static string WriteConfig(BenchConfig config) => JsonSerializer.Serialize(config, s_indented.BenchConfig) + "\r\n";

    public static string WriteEngine(SparkEngineWire engine) => JsonSerializer.Serialize(BenchScrub.Clean(engine), s_indented.SparkEngineWire) + "\r\n";

    public static string WriteRuns(IEnumerable<BenchRow> rows)
        => string.Concat(rows.Select(static row => JsonSerializer.Serialize(row, BenchJsonContext.Default.BenchRow) + "\r\n"));

    public static string WriteMemory(IEnumerable<BenchMemoryLine> lines)
        => string.Concat(lines.Select(static line => JsonSerializer.Serialize(line, BenchJsonContext.Default.BenchMemoryLine) + "\r\n"));

    public static List<BenchRow> ReadRuns(string text)
        => [.. Lines(text).Select(static line => JsonSerializer.Deserialize(line, BenchJsonContext.Default.BenchRow)!)];

    public static List<BenchMemoryLine> ReadMemory(string text)
        => [.. Lines(text).Select(static line => JsonSerializer.Deserialize(line, BenchJsonContext.Default.BenchMemoryLine)!)];

    private static string[] Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>
/// Decides what may be written to a result folder. Everything is refused unless it is known to be harmless: a flag's value is
/// kept only for the flags listed here and only when it is a number or a plain word, and a path is cut to its last part.
/// </summary>
internal static partial class BenchScrub
{
    public const string NotRecorded = "(not recorded)";

    private static readonly HashSet<string> s_numbers = new(StringComparer.Ordinal)
    {
        "block-size", "data-parallel-size", "gpu-memory-utilization", "kv-cache-memory-bytes", "long-prefill-token-threshold",
        "max-cudagraph-capture-size", "max-long-partial-prefills", "max-model-len", "max-num-batched-tokens", "max-num-partial-prefills",
        "max-num-seqs", "pipeline-parallel-size", "seed", "swap-space", "tensor-parallel-size",
    };

    private static readonly HashSet<string> s_words = new(StringComparer.Ordinal)
    {
        "distributed-executor-backend", "dtype", "generation-config", "kv-cache-dtype", "load-format", "performance-mode", "quantization",
        "reasoning-parser", "scheduling-policy", "served-model-name", "tokenizer-mode", "tool-call-parser",
    };

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_.-]{0,47}$", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    [GeneratedRegex("^[0-9]+(\\.[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    [GeneratedRegex("^[0-9]+(\\.[0-9]+){1,2}[A-Za-z0-9.+_-]{0,48}$", RegexOptions.CultureInvariant)]
    private static partial Regex Version();

    [GeneratedRegex("[0-9]{1,3}(\\.[0-9]{1,3}){3}", RegexOptions.CultureInvariant)]
    private static partial Regex Address();

    [GeneratedRegex("^sha256:[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Digest();

    [GeneratedRegex("^[0-9a-f]{7,40}$", RegexOptions.CultureInvariant)]
    private static partial Regex CommitId();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9-]{0,39}$", RegexOptions.CultureInvariant)]
    private static partial Regex TrialName();

    [GeneratedRegex(@"\$\{(?<name>\w+)(:?-(?<default>[^}]*))?\}", RegexOptions.CultureInvariant)]
    private static partial Regex Variable();

    [GeneratedRegex("""(?:"[^"]*"|'[^']*'|[^\s"'])+""", RegexOptions.CultureInvariant)]
    private static partial Regex ShellWord();

    public static bool IsTrialId(string text) => TrialName().IsMatch(text);

    public static bool IsCommit(string text) => CommitId().IsMatch(text);

    public static string? CleanDigest(string? digest) => digest is not null && Digest().IsMatch(digest) ? digest : null;

    public static string? CleanVersion(string? version)
        => version is not null && Version().IsMatch(version) && !Address().IsMatch(version) ? version : null;

    public static SparkEngineWire Clean(SparkEngineWire engine) => engine with
    {
        Version = CleanVersion(engine.Version),
        ImageDigest = CleanDigest(engine.ImageDigest),
        WorkerImageDigest = CleanDigest(engine.WorkerImageDigest),
    };

    /// <summary>
    /// The engine flags of the <c>vllm serve</c> command in a compose file. <c>${NAME:-default}</c> takes its value from
    /// <paramref name="envFile"/>, or the default. Nothing else of either file is looked at.
    /// </summary>
    public static SortedDictionary<string, string> Flags(string compose, string? envFile = null)
    {
        var flags = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var values = Variables(envFile);
        var command = Variable().Replace(
            ServeCommand(compose),
            match => values.TryGetValue(match.Groups["name"].Value, out var value) ? value : match.Groups["default"].Value);
        string[] words = [.. ShellWord().Matches(command).Select(static match => match.Value)];

        // `vllm serve <model>`: the model may be a path, of which only the last part is kept.
        var i = 2;
        if (words.Length > i && !words[i].StartsWith("--", StringComparison.Ordinal)) { flags["model"] = LastPart(words[i++]); }

        while (i < words.Length)
        {
            var word = words[i++];
            if (!word.StartsWith("--", StringComparison.Ordinal)) { continue; }

            var equals = word.IndexOf('=', StringComparison.Ordinal);
            var name = equals < 0 ? word[2..] : word[2..equals];
            var value = equals >= 0 ? word[(equals + 1)..]
                : i < words.Length && !words[i].StartsWith("--", StringComparison.Ordinal) ? words[i++]
                : null;
            if (!Word().IsMatch(name)) { continue; }

            if (value is null) { flags[name] = "true"; }
            else if (name == "speculative-config") { AddSpeculative(flags, Unquote(value)); }
            else { flags[name] = Value(name, Unquote(value)); }
        }

        return flags;
    }

    private static string Value(string flag, string value)
        => (s_numbers.Contains(flag) && Number().IsMatch(value)) || (s_words.Contains(flag) && Word().IsMatch(value)) ? value : NotRecorded;

    private static void AddSpeculative(SortedDictionary<string, string> flags, string json)
    {
        const string Flag = "speculative-config";
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in doc.RootElement.EnumerateObject().Where(static property => Word().IsMatch(property.Name)))
                {
                    var value = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString()! : property.Value.GetRawText();
                    flags[$"{Flag}.{property.Name}"] = property.Name switch
                    {
                        "method" when Word().IsMatch(value) => value,
                        "num_speculative_tokens" when Number().IsMatch(value) => value,
                        "model" => LastPart(value),
                        _ => NotRecorded,
                    };
                }

                return;
            }
        }
        catch (JsonException)
        {
        }

        flags[Flag] = NotRecorded;
    }

    private static string LastPart(string path)
    {
        var last = Unquote(path).TrimEnd('/').Split('/')[^1];
        return Word().IsMatch(last) ? last : NotRecorded;
    }

    private static string Unquote(string value)
        => value.Length >= 2 && value[0] is '"' or '\'' && value[^1] == value[0] ? value[1..^1] : value;

    /// <summary>From <c>vllm serve</c> to the end of its YAML block, which is the first line with less indent.</summary>
    private static string ServeCommand(string compose)
    {
        string[] lines = compose.Split('\n');
        var start = Array.FindIndex(lines, static line => line.Contains("vllm serve ", StringComparison.Ordinal));
        if (start < 0) { return string.Empty; }

        var indent = Indent(lines[start]);
        var command = new StringBuilder(lines[start][lines[start].IndexOf("vllm serve ", StringComparison.Ordinal)..]);
        foreach (var line in lines.Skip(start + 1).TakeWhile(line => Indent(line) >= indent)) { command.Append(' ').Append(line.Trim()); }
        return command.ToString();

        static int Indent(string line) => line.Length - line.TrimStart(' ').Length;
    }

    private static Dictionary<string, string> Variables(string? envFile)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in (envFile ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals > 0 && line[0] != '#') { values[line[..equals].Trim()] = Unquote(line[(equals + 1)..].Trim()); }
        }

        return values;
    }
}

/// <summary>Writes <c>summary.md</c> from the lines of <c>runs.jsonl</c> and from nothing else.</summary>
internal static class BenchSummary
{
    public static string Write(IReadOnlyList<BenchRow> rows)
    {
        var text = new StringBuilder();
        Line("# Bench summary");
        Line();
        Line("Made from `runs.jsonl` alone. A figure is a median over the measured requests; the warm-up run and failed requests are left out.");
        Line("Decode speed is completion tokens over the time after the first token. Wall speed is completion tokens over the whole request.");
        Line("Total speed is the completion tokens of all streams of one run over its slowest request. A contended cell shows no figures.");

        Matrix(BenchPass.Greedy, "Temperature 0", null);
        Matrix(BenchPass.Chat, "Settings of the desktop's chat turn", null);
        Matrix(BenchPass.Cached, "Cached long prompt", "The same prompt each time, so the engine's prefix cache holds it. Every prompt of the other tables starts with a fresh marker, except the quality tasks.");
        Matrix(BenchPass.Engine, "Engine alone", "Straight at the engine over loopback, without the gateway. It tells engine time from gateway time and is never used to choose a setup.");
        Quality();
        return text.ToString();

        void Line(string line = "") => text.Append(line).Append("\r\n");

        void Matrix(string pass, string title, string? note)
        {
            BenchRow[] measured = [.. rows.Where(row => row.Pass == pass && row.Run > 0)];
            if (measured.Length == 0) { return; }

            Line();
            Line($"## {title}");
            Line();
            if (note is not null) { Line(note); Line(); }
            double[] single = [.. Figures(measured.Where(static row => row is { Streams: 1, Contended: false, Succeeded: true }), static row => row.DecodeTokPerSec)];
            Line($"Median single-stream decode speed: {Number(Median(single))} tokens per second over {single.Length.ToString(CultureInfo.InvariantCulture)} requests.");
            Line();
            Line("| Prompt | Streams | Requests | Failed | Tool calls that do not parse | First token ms | Decode tok/s | Wall tok/s | Total tok/s | Drafts accepted | Mean accepted length |");
            Line("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
            foreach (var cell in measured.GroupBy(static row => (row.Prompt, row.Streams))) { Cell(cell.Key.Prompt, cell.Key.Streams, [.. cell]); }
        }

        void Cell(string prompt, int streams, BenchRow[] cell)
        {
            BenchRow[] good = [.. cell.Where(static row => row.Succeeded)];
            var head = Invariant($"| {prompt} | {streams} | {cell.Length} | {cell.Length - good.Length} | {cell.Count(static row => row.ToolCallParses == false)} |");
            if (cell.Any(static row => row.Contended))
            {
                Line($"{head} contended | | | | | |");
                return;
            }

            double[] totals = [.. cell.GroupBy(static row => row.Run)
                .Where(run => run.Count() == streams && run.All(static row => row is { Succeeded: true, CompletionTokens: not null }))
                .Select(static run => run.Sum(static row => row.CompletionTokens!.Value) / (run.Max(static row => row.WallMs) / 1000))];
            var (drafts, tokens, accepted) = (cell[0].CellDrafts, cell[0].CellDraftTokens, cell[0].CellAcceptedTokens);
            Line(string.Join(" | ",
                head.TrimEnd(' ', '|'),
                Number(Median(Figures(good, static row => row.TtftMs))),
                Number(Median(Figures(good, static row => row.DecodeTokPerSec))),
                Number(Median(Figures(good, static row => row.WallTokPerSec))),
                Number(Median(totals)),
                tokens > 0 && accepted is not null ? Invariant($"{100.0 * accepted.Value / tokens.Value:0.0}%") : "no data",
                drafts > 0 && accepted is not null ? Invariant($"{1 + ((double)accepted.Value / drafts.Value):0.00}") : "no data") + " |");
        }

        void Quality()
        {
            BenchRow[] tasks = [.. rows.Where(static row => row.Pass == BenchPass.Quality)];
            if (tasks.Length == 0) { return; }

            Line();
            Line("## Quality tasks");
            Line();
            Line("| Run | Passed | Tasks | Tool calls that do not parse | Tasks not passed |");
            Line("| ---: | ---: | ---: | ---: | --- |");
            var runs = tasks.GroupBy(static row => row.Run).OrderBy(static run => run.Key).ToArray();
            foreach (var run in runs)
            {
                var missed = string.Join(", ", run.Where(static row => row.Passed != true).Select(static row => row.Prompt));
                Line(Invariant($"| {run.Key} | {Passes(run)} | {run.Count()} | {run.Count(static row => row.ToolCallParses == false)} | {(missed.Length == 0 ? "none" : missed)} |"));
            }

            Line();
            Line(Invariant($"Lowest pass count over {runs.Length} run(s): {runs.Min(Passes)}. A baseline needs three runs; this count is then its floor."));
        }

        static int Passes(IEnumerable<BenchRow> run) => run.Count(static row => row.Passed == true);
    }

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);

    private static string Number(double? value) => value is { } known ? Invariant($"{known:0.0}") : "no data";

    private static double[] Figures(IEnumerable<BenchRow> rows, Func<BenchRow, double?> figure) => [.. rows.Select(figure).OfType<double>()];

    private static double? Median(double[] values)
    {
        if (values.Length == 0) { return null; }
        double[] sorted = [.. values.Order()];
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BenchRow))]
[JsonSerializable(typeof(BenchConfig))]
[JsonSerializable(typeof(BenchMemoryLine))]
[JsonSerializable(typeof(SparkEngineWire))]
[JsonSerializable(typeof(BenchTask[]))]
internal sealed partial class BenchJsonContext : JsonSerializerContext;
