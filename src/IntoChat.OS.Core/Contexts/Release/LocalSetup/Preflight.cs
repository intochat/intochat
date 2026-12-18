using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using IntoChat.OS.LocalSetup.Checks;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Release.Distribution;

namespace IntoChat.OS.LocalSetup;

public sealed record PreflightReport(IReadOnlyList<CheckResult> Results)
{
    public bool HasFailure => Results.Any(result => result.Status == CheckStatus.Fail);

    public bool GpuDetected => Results.Any(result => result.Id == "gpu" && result.Status == CheckStatus.Pass);

    public bool OllamaReachable => Results.Any(result => result.Id == "ollama" && result.Status == CheckStatus.Pass);

    public bool ModelMissing => Results.Any(result => result.Id == "model" && result.Status == CheckStatus.Warn);

    public bool FlutterAvailable => Results.Any(result => result.Id == "flutter" && result.Status == CheckStatus.Pass);

    public int ExitCode(bool noFail = false) => HasFailure && !noFail ? 1 : 0;
}

public sealed record LocalLaunch(int ExitCode, IReadOnlyList<string> Arguments);

public sealed record PreflightModelHooks(
    Func<TextWriter, CancellationToken, Task<int>> EnsureReadyAsync,
    Func<HttpClient, Uri, string, CancellationToken, IAsyncEnumerable<InstallProgress>> PullAsync);

public static class Preflight
{
    public const int UsageExitCode = 2;
    private static PreflightModelHooks? s_modelHooks;

    public static void ConfigureModelHooks(PreflightModelHooks? modelHooks)
        => Volatile.Write(ref s_modelHooks, modelHooks);

    public static IReadOnlyList<IPreflightCheck> Checks { get; } =
    [
        new DockerEngineCheck(), new LinuxContainersCheck(), new DockerMemoryCheck(), new WslCheck(), new DiskCheck(), new PortsCheck(),
        new OllamaCheck(), new ModelPresentCheck(), new GpuCheck(), new DotnetSdkCheck(), new FlutterCheck(),
    ];

    public static async Task<PreflightReport> CollectAsync(IProbeEnvironment environment, PreflightOptions options, CancellationToken cancellationToken)
    {
        var context = new PreflightContext(environment, options);
        var results = new List<CheckResult>();
        foreach (var check in Checks)
        {
            results.AddRange(await check.RunAsync(context, cancellationToken).ConfigureAwait(false));
        }
        return new PreflightReport(results);
    }

    public static async Task<int> RunAsync(string[] args, TextWriter output, CancellationToken cancellationToken, PreflightModelHooks? modelHooks = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        var command = LauncherCommand.Parse(args);
        if (command.Kind is not (LauncherKind.Preflight or LauncherKind.Default) || command.Remaining.Count > 0)
        {
            await output.WriteLineAsync(command.Error ?? "usage: preflight [--json] [--no-fail] [--fake <file>] [--model <tag>]", cancellationToken).ConfigureAwait(false);
            return UsageExitCode;
        }
        var modelError = command.ModelOptions.Validate();
        if (modelError is not null)
        {
            await output.WriteLineAsync(modelError, cancellationToken).ConfigureAwait(false);
            return UsageExitCode;
        }
        if (command.Fake is not null && !File.Exists(command.Fake))
        {
            await output.WriteLineAsync("Fixture file does not exist.", cancellationToken).ConfigureAwait(false);
            return UsageExitCode;
        }

        IProbeEnvironment environment = command.Fake is null ? new SystemProbeEnvironment() : FakeProbeEnvironment.Load(command.Fake);
        var options = new PreflightOptions(command.ModelOptions, ShellEnabled: true, Directory.GetCurrentDirectory());
        var report = await CollectAsync(environment, options, cancellationToken).ConfigureAwait(false);
        var exitCode = report.ExitCode(command.NoFail);
        PreflightRenderer.Render(report, exitCode, command.Json, output);
        var pullExit = await PullIfRequestedAsync(environment, command, report, output, cancellationToken, modelHooks).ConfigureAwait(false);
        return command.NoFail ? exitCode : Math.Max(exitCode, pullExit);
    }

    public static async Task<LocalLaunch> PrepareLocalAsync(LauncherCommand command, TextWriter output, CancellationToken cancellationToken, PreflightModelHooks? modelHooks = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(output);
        var modelError = command.ModelOptions.Validate();
        if (modelError is not null)
        {
            await output.WriteLineAsync(modelError, cancellationToken).ConfigureAwait(false);
            return new LocalLaunch(UsageExitCode, []);
        }
        if (command.SkipPreflight) { return new LocalLaunch(0, command.LocalAppHostArguments(shellAvailable: true)); }
        IProbeEnvironment environment = command.Fake is null ? new SystemProbeEnvironment() : FakeProbeEnvironment.Load(command.Fake);
        var options = new PreflightOptions(command.ModelOptions, ShellEnabled: true, Directory.GetCurrentDirectory());
        var report = await CollectAsync(environment, options, cancellationToken).ConfigureAwait(false);
        var exitCode = report.ExitCode(command.NoFail);
        PreflightRenderer.Render(report, exitCode, command.Json, output);
        var pullExit = await PullIfRequestedAsync(environment, command with { Pull = true }, report, output, cancellationToken, modelHooks).ConfigureAwait(false);
        exitCode = command.NoFail ? exitCode : Math.Max(exitCode, pullExit);
        if (exitCode == 0 && command.Fake is null && !command.Json)
        {
            var hooks = modelHooks ?? Volatile.Read(ref s_modelHooks);
            if (hooks?.EnsureReadyAsync is { } ensureReady)
            {
                _ = await ensureReady(output, cancellationToken).ConfigureAwait(false);
            }
            _ = await CompanionToolchainBootstrap.EnsureHostCompanionsAsync(Directory.GetCurrentDirectory(), output, cancellationToken).ConfigureAwait(false);
        }
        return new LocalLaunch(exitCode, exitCode == 0 ? command.LocalAppHostArguments(report.FlutterAvailable) : []);
    }

    public static async Task<int> PullIfRequestedAsync(IProbeEnvironment environment, LauncherCommand command, PreflightReport report, TextWriter output, CancellationToken cancellationToken, PreflightModelHooks? modelHooks = null)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(output);
        if (!command.Pull) { return 0; }
        if (!report.OllamaReachable)
        {
            await output.WriteLineAsync("Cannot pull the model: Ollama is not reachable.", cancellationToken).ConfigureAwait(false);
            return 1;
        }
        if (!report.ModelMissing)
        {
            await output.WriteLineAsync("Model is already installed; nothing to pull.", cancellationToken).ConfigureAwait(false);
            return 0;
        }
        var invalid = command.ModelOptions.Validate();
        if (invalid is not null)
        {
            await output.WriteLineAsync("Model pull failed: " + invalid, cancellationToken).ConfigureAwait(false);
            return 1;
        }
        var progress = new ConsolePullProgress(output);
        InstallProgress? last = null;
        var hooks = modelHooks ?? Volatile.Read(ref s_modelHooks);
        if (hooks?.PullAsync is { } pullAsync)
        {
            using var http = new HttpClient(environment.Http, disposeHandler: false)
            {
                BaseAddress = command.ModelOptions.EndpointUri,
                Timeout = Timeout.InfiniteTimeSpan,
            };
            await foreach (var update in pullAsync(http, command.ModelOptions.EndpointUri, command.ModelOptions.Model, cancellationToken).ConfigureAwait(false))
            {
                progress.Report(update);
                last = update;
            }
        }
        else
        {
            await foreach (var update in PullViaOllamaApiAsync(environment.Http, command.ModelOptions.EndpointUri, new ModelId(command.ModelOptions.Model), cancellationToken).ConfigureAwait(false))
            {
                progress.Report(update);
                last = update;
            }
        }
        if (last?.State == InstallState.Ready) { return 0; }
        await output.WriteLineAsync("Model pull failed: " + (last?.Error ?? "The pull stream ended before Ollama reported success."), cancellationToken).ConfigureAwait(false);
        return 1;
    }

    private static async IAsyncEnumerable<InstallProgress> PullViaOllamaApiAsync(
        HttpMessageHandler handler,
        Uri endpoint,
        ModelId model,
        [EnumeratorCancellation] CancellationToken ct)
    {
        using var http = new HttpClient(handler, disposeHandler: false)
        {
            BaseAddress = endpoint,
            Timeout = Timeout.InfiniteTimeSpan,
        };
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("model", model.Value);
            writer.WriteBoolean("stream", true);
            writer.WriteEndObject();
        }
        using var content = new ByteArrayContent(buffer.WrittenMemory.ToArray());
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(endpoint, "/api/pull")) { Content = content };

        HttpResponseMessage? response = null;
        string? requestError = null;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                requestError = $"Ollama answered {(int)response.StatusCode} to the pull request.";
            }
        }
        catch (HttpRequestException error)
        {
            requestError = "Could not reach Ollama: " + error.Message;
        }

        if (requestError is not null || response is null)
        {
            response?.Dispose();
            yield return new InstallProgress(model, InstallState.Failed, 0, 0, 0, requestError ?? "Ollama returned no response.");
            yield break;
        }

        using var ownedResponse = response;
        await using var stream = await ownedResponse.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var layers = new Dictionary<string, (long Total, long Completed)>(StringComparer.Ordinal);
        double lastPercent = 0;
        long lastCompleted = 0;
        long lastTotal = 0;

        while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) { continue; }
            var update = ParseOllamaPullLine(line, model, layers, ref lastPercent, ref lastCompleted, ref lastTotal);
            if (update is null) { continue; }
            yield return update;
            if (update.State is InstallState.Ready or InstallState.Failed) { yield break; }
        }

        yield return new InstallProgress(
            model,
            InstallState.Failed,
            lastPercent,
            lastCompleted,
            lastTotal,
            "The pull stream ended before Ollama reported success.");
    }

    private static InstallProgress? ParseOllamaPullLine(
        string line,
        ModelId model,
        Dictionary<string, (long Total, long Completed)> layers,
        ref double lastPercent,
        ref long lastCompleted,
        ref long lastTotal)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var errorProp) && errorProp.ValueKind == JsonValueKind.String && errorProp.GetString() is { Length: > 0 } errorText)
            {
                return new InstallProgress(model, InstallState.Failed, lastPercent, lastCompleted, lastTotal, errorText);
            }

            var status = root.TryGetProperty("status", out var statusProp) && statusProp.ValueKind == JsonValueKind.String
                ? statusProp.GetString() ?? string.Empty
                : string.Empty;
            if (string.Equals(status, "success", StringComparison.OrdinalIgnoreCase))
            {
                return new InstallProgress(model, InstallState.Ready, 100, lastTotal, lastTotal);
            }
            if (status.StartsWith("verifying", StringComparison.OrdinalIgnoreCase) || status.StartsWith("writing", StringComparison.OrdinalIgnoreCase))
            {
                lastPercent = 100;
                return new InstallProgress(model, InstallState.Verifying, 100, lastCompleted, lastTotal);
            }
            if (status.StartsWith("pulling", StringComparison.OrdinalIgnoreCase))
            {
                var total = root.TryGetProperty("total", out var totalProp) && totalProp.TryGetInt64(out var t) ? t : 0L;
                var completed = root.TryGetProperty("completed", out var compProp) && compProp.TryGetInt64(out var c) ? c : 0L;
                if (total > 0)
                {
                    var key = root.TryGetProperty("digest", out var digestProp) && digestProp.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(digestProp.GetString())
                        ? digestProp.GetString()!
                        : status;
                    layers[key] = (total, Math.Clamp(completed, 0, total));
                }
                long sumTotal = 0;
                long sumCompleted = 0;
                foreach (var layer in layers.Values)
                {
                    sumTotal += layer.Total;
                    sumCompleted += layer.Completed;
                }
                lastTotal = sumTotal;
                lastCompleted = sumCompleted;
                lastPercent = sumTotal > 0 ? Math.Clamp(sumCompleted * 100.0 / sumTotal, 0, 100) : 0;
                return new InstallProgress(model, InstallState.Downloading, lastPercent, sumCompleted, sumTotal);
            }
            return null;
        }
        catch (JsonException)
        {
            return new InstallProgress(model, InstallState.Failed, lastPercent, lastCompleted, lastTotal, "Ollama sent a malformed progress line.");
        }
    }
}

public sealed class ConsolePullProgress(TextWriter output) : IProgress<InstallProgress>
{
    private string? _last;

    public void Report(InstallProgress value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var text = Render(value);
        if (text == _last) { return; }
        _last = text;
        output.WriteLine(text);
    }

    public static string Render(InstallProgress value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.State switch
        {
            InstallState.Downloading when value.TotalBytes > 0 =>
                $"pulling {value.Model.Value} {SizeText.Pair(value.Bytes, value.TotalBytes)} {(int)value.Percent}%",
            InstallState.Downloading => "pulling manifest",
            InstallState.Verifying => "verifying",
            InstallState.Ready => "success",
            InstallState.Failed => value.Error ?? "failed",
            _ => value.State.ToString().ToLowerInvariant(),
        };
    }
}
