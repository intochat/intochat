using System.Runtime.CompilerServices;
using System.Text.Json;
using IntoChat.OS.Modules.AI.Models;
using OllamaSharp;
using OllamaSharp.Models;
using OllamaSharp.Models.Exceptions;

namespace IntoChat.OS.Modules.Devices;

public sealed partial class OllamaRuntime
{
    public static async IAsyncEnumerable<InstallProgress> Pull(
        HttpMessageHandler handler,
        Uri endpoint,
        ModelId model,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(model.Value);

        using var http = new HttpClient(handler, disposeHandler: false)
        {
            BaseAddress = endpoint,
            Timeout = Timeout.InfiniteTimeSpan,
        };
        var client = new OllamaApiClient(http);
        await foreach (var progress in PullAsync(client, model, ct).ConfigureAwait(false))
        {
            yield return progress;
        }
    }

    private static async IAsyncEnumerable<InstallProgress> PullAsync(
        OllamaApiClient client,
        ModelId model,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var layers = new Dictionary<string, (long Total, long Completed)>(StringComparer.Ordinal);
        double lastPercent = 0;
        long lastCompleted = 0;
        long lastTotal = 0;

        await using var enumerator = client.PullModelAsync(new PullModelRequest { Model = model.Value, Stream = true }, ct).GetAsyncEnumerator(ct);
        while (true)
        {
            var (moved, streamError) = await TryMoveNextPullAsync(enumerator, ct).ConfigureAwait(false);
            if (streamError is not null)
            {
                yield return new InstallProgress(model, InstallState.Failed, lastPercent, lastCompleted, lastTotal, streamError);
                yield break;
            }

            if (!moved) { break; }

            var parsed = enumerator.Current;
            if (parsed is null) { continue; }

            var progress = MapPullStatus(model, parsed, layers, ref lastPercent, ref lastCompleted, ref lastTotal);
            if (progress is null) { continue; }

            yield return progress;
            if (progress.State == InstallState.Ready) { yield break; }
        }

        yield return new InstallProgress(
            model,
            InstallState.Failed,
            lastPercent,
            lastCompleted,
            lastTotal,
            "The pull stream ended before Ollama reported success; it resumes on the next install.");
    }

    private static async Task<(bool Moved, string? StreamError)> TryMoveNextPullAsync(
        IAsyncEnumerator<PullModelResponse?> enumerator,
        CancellationToken ct)
    {
        try
        {
            return (await enumerator.MoveNextAsync().ConfigureAwait(false), null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ResponseError error) { return (false, error.Message); }
        catch (OllamaException error) { return (false, error.Message); }
        catch (HttpRequestException error)
        {
            var msg = error.StatusCode is { } code
                ? $"Ollama answered {(int)code} to the pull request."
                : "Could not reach Ollama: " + error.Message;
            return (false, msg);
        }
        catch (JsonException) { return (false, "Ollama sent a malformed progress line."); }
    }

    private static InstallProgress? MapPullStatus(
        ModelId model,
        PullModelResponse parsed,
        Dictionary<string, (long Total, long Completed)> layers,
        ref double lastPercent,
        ref long lastCompleted,
        ref long lastTotal)
    {
        var status = parsed.Status ?? string.Empty;
        if (string.Equals(status, "success", StringComparison.OrdinalIgnoreCase))
        {
            return new InstallProgress(model, InstallState.Ready, 100, lastTotal, lastTotal);
        }

        if (status.StartsWith("verifying", StringComparison.OrdinalIgnoreCase)
            || status.StartsWith("writing", StringComparison.OrdinalIgnoreCase))
        {
            lastPercent = 100;
            return new InstallProgress(model, InstallState.Verifying, 100, lastCompleted, lastTotal);
        }

        if (!status.StartsWith("pulling", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (parsed.Total > 0)
        {
            var layerKey = !string.IsNullOrWhiteSpace(parsed.Digest) ? parsed.Digest : status;
            layers[layerKey] = (parsed.Total, Math.Clamp(parsed.Completed, 0, parsed.Total));
        }

        long sumTotal = 0;
        long sumCompleted = 0;
        foreach (var (t, c) in layers.Values)
        {
            sumTotal += t;
            sumCompleted += c;
        }

        lastTotal = sumTotal;
        lastCompleted = sumCompleted;
        lastPercent = sumTotal > 0 ? Math.Clamp(sumCompleted * 100.0 / sumTotal, 0, 100) : 0;
        return new InstallProgress(model, InstallState.Downloading, lastPercent, sumCompleted, sumTotal);
    }
}
