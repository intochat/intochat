#!/usr/bin/env -S dotnet --
#:include BenchResults.cs
#:include BenchQuality.cs
#:include BenchRunner.cs
#:include ../../../software/nvidia/spark/Internal/NvidiaSparkJsonContext.cs
#:property PublishAot=false
// Measures the Spark cluster's chat engine through the gateway and writes one result folder. The format, and what a run needs,
// is described in docs/reports/spark-results/README.md.
// Usage:
//   dotnet run eng/spark/bench/bench.cs -- run --gateway <url> --trial <id> --commit <sha> [--quality-runs 3]
//   dotnet run eng/spark/bench/bench.cs -- engine --folder <result folder> [--gateway <url>] [--engine <url>]   on the head node
//   dotnet run eng/spark/bench/bench.cs -- summary --folder <result folder>

using System.Globalization;
using Nvidia.Software.Spark.Bench;

string[] known = ["--gateway", "--trial", "--commit", "--compose", "--env-file", "--quality-runs", "--out", "--assets", "--folder", "--engine"];
var command = args.Length > 0 ? args[0] : string.Empty;
var options = args.Skip(1).Chunk(2).ToArray();
if (command is not ("run" or "engine" or "summary") || options.Any(pair => pair.Length != 2 || !known.Contains(pair[0])))
{
    return Fail($"usage: bench.cs run|engine|summary, with options {string.Join(", ", known)}.");
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, pressed) =>
{
    pressed.Cancel = true;
    stop.Cancel();
};

// A published tool has no entry point folder: its prompts are next to it, or where --assets says.
var bench = Option("--assets") ?? AppContext.GetData("EntryPointFileDirectoryPath") as string ?? AppContext.BaseDirectory;
var spark = Path.Combine(bench, "..");
try
{
    return command switch
    {
        "run" => await RunAsync(),
        "engine" => await EngineAsync(),
        _ => await SummaryAsync(),
    };
}
catch (BenchException ex)
{
    return Fail(ex.Message);
}
catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
{
    return Fail(ex.Message);
}
catch (OperationCanceledException) when (stop.IsCancellationRequested)
{
    return Fail("stopped. The folder holds the cells that were complete.");
}

async Task<int> RunAsync()
{
    if (Address("--gateway") is not { } gateway) { return Fail("--gateway needs the gateway's address, such as http://<host>:8000."); }
    if (Option("--trial") is not { } trial || !BenchScrub.IsTrialId(trial)) { return Fail("--trial needs an id of letters, digits and dashes, such as T1."); }
    if (Option("--commit") is not { } commit || !BenchScrub.IsCommit(commit)) { return Fail("--commit needs the commit that the gateway on the head node was built from."); }
    if (!int.TryParse(Option("--quality-runs") ?? "1", NumberStyles.None, CultureInfo.InvariantCulture, out var qualityRuns)) { return Fail("--quality-runs needs a number."); }

    var compose = await File.ReadAllTextAsync(Option("--compose") ?? Path.Combine(spark, "docker-compose.pgx1.yml"), stop.Token);
    var envFile = Option("--env-file") is { } path ? await File.ReadAllTextAsync(path, stop.Token) : null;
    var flags = BenchScrub.Flags(compose, envFile);
    if (flags.Count == 0) { return Fail("the compose file has no `vllm serve` command."); }

    var results = Option("--out") ?? Path.Combine(spark, "..", "..", "docs", "reports", "spark-results");
    var day = TimeProvider.System.GetLocalNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    var folder = Path.GetFullPath(Path.Combine(results, $"{day}-{trial}"));
    if (Directory.Exists(folder)) { return Fail($"{folder} is there already. One folder is one run: choose another id."); }

    var (prompts, tasks) = (await ReadPromptsAsync(), BenchQuality.ReadTasks(await File.ReadAllTextAsync(Path.Combine(bench, "quality", "tasks.json"), stop.Token)));
    using var http = NewClient();
    await Runner(http, gateway, folder).RunAsync(new BenchTrial(trial, commit, flags, qualityRuns), prompts, tasks, stop.Token);
    Console.WriteLine($"Results: {folder}");
    return 0;
}

async Task<int> EngineAsync()
{
    if (Option("--folder") is not { } folder) { return Fail("--folder needs the result folder that the pass is added to."); }

    var gateway = Option("--gateway") is null ? new Uri("http://127.0.0.1:8000") : Address("--gateway");
    var engine = Option("--engine") is null ? new Uri("http://127.0.0.1:8001") : Address("--engine");
    if (gateway is null || engine is null) { return Fail("--gateway and --engine need an http address."); }

    var runs = await File.ReadAllTextAsync(Path.Combine(folder, BenchFiles.Runs), stop.Token);
    var memory = await File.ReadAllTextAsync(Path.Combine(folder, BenchFiles.Memory), stop.Token);
    var prompts = await ReadPromptsAsync();
    using var http = NewClient();
    await Runner(http, gateway, folder).RunEnginePassAsync(engine, runs, memory, prompts, stop.Token);
    return 0;
}

async Task<int> SummaryAsync()
{
    if (Option("--folder") is not { } folder) { return Fail("--folder needs a result folder."); }

    var rows = BenchFiles.ReadRuns(await File.ReadAllTextAsync(Path.Combine(folder, BenchFiles.Runs), stop.Token));
    await File.WriteAllTextAsync(Path.Combine(folder, BenchFiles.Summary), BenchSummary.Write(rows), stop.Token);
    return 0;
}

async Task<BenchPrompt[]> ReadPromptsAsync()
{
    List<BenchPrompt> prompts = [];
    foreach (var kind in BenchPrompt.Kinds)
    {
        // The text that is sent must not depend on how git wrote the line ends.
        var text = (await File.ReadAllTextAsync(Path.Combine(bench, "prompts", $"{kind}.txt"), stop.Token)).ReplaceLineEndings("\n").Trim();
        var tools = kind == BenchPrompt.ToolCall ? await File.ReadAllTextAsync(Path.Combine(bench, "prompts", $"{kind}.tools.json"), stop.Token) : null;
        prompts.Add(new BenchPrompt(kind, text, tools));
    }

    return [.. prompts];
}

static BenchRunner Runner(HttpClient http, Uri gateway, string folder) => new(http, gateway, new FolderOutput(folder), TimeProvider.System);

// The runner limits each request itself. A proxy of this computer must not stand between it and the cluster.
static HttpClient NewClient() => new(new SocketsHttpHandler { UseProxy = false }) { Timeout = Timeout.InfiniteTimeSpan };

string? Option(string name) => options.LastOrDefault(pair => pair[0] == name)?[1];

Uri? Address(string name) => Uri.TryCreate(Option(name), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? uri : null;

static int Fail(string message)
{
    Console.Error.WriteLine($"error: {message}");
    return 2;
}

internal sealed class FolderOutput(string folder) : IBenchOutput
{
    public async Task WriteAsync(string file, string text, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, file), text, ct);
    }

    public void Say(string line) => Console.WriteLine(line);
}
