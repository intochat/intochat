using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Release;

namespace IntoChat.OS.LocalSetup;

internal static class PreflightOllamaPull
{
    public static async Task<InstallProgress?> ExecuteAsync(
        IProbeEnvironment environment,
        LauncherCommand command,
        ConsolePullProgress progress,
        PreflightModelHooks? hooks,
        CancellationToken ct)
    {
        if (hooks?.PullAsync is { } pullAsync)
        {
            var context = new PreflightContext(environment, new PreflightOptions(command.ModelOptions, true, Directory.GetCurrentDirectory()));
            var http = context.HttpClientFactory.CreateClient(PreflightContext.PullHttpClientName);
            http.BaseAddress = command.ModelOptions.EndpointUri;
            return await ConsumeAsync(pullAsync(http, command.ModelOptions.EndpointUri, command.ModelOptions.Model, ct), progress, ct).ConfigureAwait(false);
        }

        return await ConsumeAsync(PullViaApiAsync(environment, command.ModelOptions.EndpointUri, new ModelId(command.ModelOptions.Model), ct), progress, ct).ConfigureAwait(false);
    }

    private static async Task<InstallProgress?> ConsumeAsync(IAsyncEnumerable<InstallProgress> stream, ConsolePullProgress progress, CancellationToken ct)
    {
        InstallProgress? last = null;
        await foreach (var update in stream.WithCancellation(ct).ConfigureAwait(false))
        {
            progress.Report(update);
            last = update;
        }

        return last;
    }

    private static async IAsyncEnumerable<InstallProgress> PullViaApiAsync(
        IProbeEnvironment environment,
        Uri endpoint,
        ModelId model,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var (response, requestError) = await SendRequestAsync(environment, endpoint, model, ct).ConfigureAwait(false);
        if (requestError is not null || response is null)
        {
            response?.Dispose();
            yield return new InstallProgress(model, InstallState.Failed, 0, 0, 0, requestError ?? "Ollama returned no response.");
            yield break;
        }

        using var ownedResponse = response;
        await using var stream = await ownedResponse.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var state = new PullProgressState();
        while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) { continue; }
            var update = ParseLine(line, model, state);
            if (update is null) { continue; }
            yield return update;
            if (update.State is InstallState.Ready or InstallState.Failed) { yield break; }
        }

        yield return new InstallProgress(model, InstallState.Failed, state.LastPercent, state.LastCompleted, state.LastTotal, "The pull stream ended before Ollama reported success.");
    }

    private static async Task<(HttpResponseMessage? Response, string? Error)> SendRequestAsync(IProbeEnvironment environment, Uri endpoint, ModelId model, CancellationToken ct)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new OllamaPullRequest(model.Value, Stream: true), ReleaseJsonContext.Default.OllamaPullRequest);
        using var content = new ByteArrayContent(payload);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(endpoint, "/api/pull")) { Content = content };

        try
        {
            var response = await SendHttpAsync(environment, request, ct).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? (response, null) : (response, $"Ollama answered {(int)response.StatusCode} to the pull request.");
        }
        catch (HttpRequestException error)
        {
            return (null, "Could not reach Ollama: " + error.Message);
        }
    }

    private static Task<HttpResponseMessage> SendHttpAsync(IProbeEnvironment environment, HttpRequestMessage request, CancellationToken ct)
    {
        if (environment is SystemProbeEnvironment)
        {
            var client = new PreflightContext(environment, new PreflightOptions(new LocalModelOptions(), true, Directory.GetCurrentDirectory()))
                .HttpClientFactory.CreateClient(PreflightContext.PullHttpClientName);
            return client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }

        using var invoker = new HttpMessageInvoker(environment.Http, disposeHandler: false);
        return invoker.SendAsync(request, ct);
    }

    private static InstallProgress? ParseLine(string line, ModelId model, PullProgressState state)
    {
        try
        {
            var entry = JsonSerializer.Deserialize(line, ReleaseJsonContext.Default.OllamaPullLine);
            if (entry is null) { return null; }
            if (!string.IsNullOrEmpty(entry.Error)) { return new InstallProgress(model, InstallState.Failed, state.LastPercent, state.LastCompleted, state.LastTotal, entry.Error); }
            var status = entry.Status ?? string.Empty;
            if (status.Equals("success", StringComparison.OrdinalIgnoreCase)) { return new InstallProgress(model, InstallState.Ready, 100, state.LastTotal, state.LastTotal); }
            if (status.StartsWith("verifying", StringComparison.OrdinalIgnoreCase) || status.StartsWith("writing", StringComparison.OrdinalIgnoreCase))
            {
                state.LastPercent = 100;
                return new InstallProgress(model, InstallState.Verifying, 100, state.LastCompleted, state.LastTotal);
            }

            return status.StartsWith("pulling", StringComparison.OrdinalIgnoreCase) ? state.TrackPulling(model, status, entry) : null;
        }
        catch (JsonException) { return new InstallProgress(model, InstallState.Failed, state.LastPercent, state.LastCompleted, state.LastTotal, "Ollama sent a malformed progress line."); }
    }

    private sealed class PullProgressState
    {
        private readonly Dictionary<string, (long Total, long Completed)> _layers = new(StringComparer.Ordinal);
        public double LastPercent { get; set; }
        public long LastCompleted { get; private set; }
        public long LastTotal { get; private set; }

        public InstallProgress TrackPulling(ModelId model, string status, OllamaPullLine entry)
        {
            if (entry.Total is > 0 and var total)
            {
                var key = !string.IsNullOrWhiteSpace(entry.Digest) ? entry.Digest : status;
                _layers[key] = (total, Math.Clamp(entry.Completed ?? 0, 0, total));
            }

            LastTotal = _layers.Values.Sum(static l => l.Total);
            LastCompleted = _layers.Values.Sum(static l => l.Completed);
            LastPercent = LastTotal > 0 ? Math.Clamp(LastCompleted * 100.0 / LastTotal, 0, 100) : 0;
            return new InstallProgress(model, InstallState.Downloading, LastPercent, LastCompleted, LastTotal);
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
            InstallState.Downloading when value.TotalBytes > 0 => $"pulling {value.Model.Value} {SizeText.Pair(value.Bytes, value.TotalBytes)} {(int)value.Percent}%",
            InstallState.Downloading => "pulling manifest",
            InstallState.Verifying => "verifying",
            InstallState.Ready => "success",
            InstallState.Failed => value.Error ?? "failed",
            _ => value.State.ToString().ToLowerInvariant(),
        };
    }
}
