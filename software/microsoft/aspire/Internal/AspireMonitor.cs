using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Software.Aspire.Contracts;
using Orleans.Runtime;

namespace Microsoft.Software.Aspire.Internal;

[GenerateSerializer]
internal sealed class AspireMonitorState
{
    [Id(0)] public bool Monitoring { get; set; }
    [Id(1)] public int PollIntervalSeconds { get; set; } = 15;
    [Id(2)] public HashSet<string> SeenExceptionFingerprints { get; set; } = new(StringComparer.Ordinal);
    [Id(3)] public Dictionary<string, string> LastResourceStates { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

[GrainType(IAspireMonitor.TypeName)]
internal sealed class AspireMonitor(
    [PersistentState("aspire-monitor", "brain-state")] IPersistentState<AspireMonitorState> state,
    ISoftwareMcpToolProvider? mcpTools = null)
    : Neuron<AspireMonitorState>(state), IAspireMonitor
{
    private const int MaxSeenFingerprints = 500;
    private IGrainTimer? _timer;

    public override Task OnActivateAsync(CancellationToken cancellationToken)
    {
        if (State.Monitoring)
        {
            ScheduleTimer(TimeSpan.FromSeconds(Math.Clamp(State.PollIntervalSeconds, 2, 3600)));
        }

        return Task.CompletedTask;
    }

    public override Task OnDeactivateAsync(DeactivationReason reason, CancellationToken cancellationToken)
    {
        _timer?.Dispose();
        _timer = null;
        return base.OnDeactivateAsync(reason, cancellationToken);
    }

    public async Task StartMonitoringAsync(TimeSpan? interval = null, CancellationToken ct = default)
    {
        var effective = interval is { TotalSeconds: >= 2 } span ? span : TimeSpan.FromSeconds(15);
        State.Monitoring = true;
        State.PollIntervalSeconds = (int)Math.Clamp(effective.TotalSeconds, 2, 3600);
        await Store(State);
        ScheduleTimer(effective);
    }

    public async Task StopMonitoringAsync(CancellationToken ct = default)
    {
        _timer?.Dispose();
        _timer = null;
        State.Monitoring = false;
        await Store(State);
    }

    public Task<bool> IsMonitoringAsync(CancellationToken ct = default)
        => Task.FromResult(State.Monitoring);

    public async Task<int> PollNowAsync(CancellationToken ct = default)
    {
        if (mcpTools is null)
        {
            return 0;
        }

        var emitted = 0;
        var logsResult = await mcpTools.InvokeToolAsync(
            AspireSoftware.PackageId,
            "list_structured_logs",
            """{"severity":"Error"}""",
            ct: ct);

        if (logsResult.Succeeded && !string.IsNullOrWhiteSpace(logsResult.Content))
        {
            foreach (var entry in AspireMcpOutputParser.ParseExceptions(logsResult.Content))
            {
                var fingerprint = $"{entry.Resource}|{entry.Severity}|{entry.TraceId}|{entry.Message}";
                if (State.SeenExceptionFingerprints.Add(fingerprint))
                {
                    TrimFingerprints();
                    await PublishSignalAsync(entry, ct);
                    emitted++;
                }
            }
        }

        var resourcesResult = await mcpTools.InvokeToolAsync(
            AspireSoftware.PackageId,
            "list_resources",
            "{}",
            ct: ct);

        if (resourcesResult.Succeeded && !string.IsNullOrWhiteSpace(resourcesResult.Content))
        {
            foreach (var res in AspireMcpOutputParser.ParseResources(resourcesResult.Content))
            {
                var stateKey = $"{res.State}|{res.Health}";
                var prev = State.LastResourceStates.GetValueOrDefault(res.Resource);
                State.LastResourceStates[res.Resource] = stateKey;

                if (AspireMcpOutputParser.IsUnhealthy(res.State, res.Health)
                    && !string.Equals(prev, stateKey, StringComparison.OrdinalIgnoreCase))
                {
                    await PublishSignalAsync(res, ct);
                    emitted++;
                }
            }
        }

        if (emitted > 0)
        {
            await Store(State);
        }

        return emitted;
    }

    private void ScheduleTimer(TimeSpan interval)
    {
        _timer?.Dispose();
        _timer = this.RegisterGrainTimer(
            OnPollTimerAsync,
            new GrainTimerCreationOptions
            {
                DueTime = interval,
                Period = interval,
                Interleave = false,
            });
    }

    private async Task OnPollTimerAsync(CancellationToken ct)
    {
        if (!State.Monitoring)
        {
            return;
        }

        try
        {
            _ = await PollNowAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
        }
    }

    private async Task PublishSignalAsync(Signal signal, CancellationToken ct)
    {
        await Emit(signal, ct);
        if (Services.GetService<IGrainSignalSink>() is { } sink)
        {
            await sink.PublishAsync(Id, signal, ephemeral: false, ct);
        }
    }

    private void TrimFingerprints()
    {
        if (State.SeenExceptionFingerprints.Count <= MaxSeenFingerprints)
        {
            return;
        }

        State.SeenExceptionFingerprints = [.. State.SeenExceptionFingerprints.TakeLast(MaxSeenFingerprints / 2)];
    }
}

internal static class AspireMcpOutputParser
{
    public static List<AspireExceptionDetected> ParseExceptions(string raw)
    {
        var results = new List<AspireExceptionDetected>();
        if (TryParseJsonRoot(raw, out var root))
        {
            foreach (var item in EnumerateItems(root, "logs", "items", "entries"))
            {
                if (item.ValueKind != JsonValueKind.Object) { continue; }
                var severity = ReadString(item, "severity", "level", "logLevel") ?? "Error";
                var message = ReadString(item, "message", "body", "exception", "error") ?? string.Empty;
                if (string.IsNullOrWhiteSpace(message)) { continue; }
                var resource = ReadString(item, "resource", "resourceName", "service") ?? "unknown";
                var traceId = ReadString(item, "traceId", "trace_id");
                results.Add(new AspireExceptionDetected(resource, severity, message, traceId));
            }

            return results;
        }

        foreach (var line in raw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.Contains("Error", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Exception", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Critical", StringComparison.OrdinalIgnoreCase))
            {
                results.Add(new AspireExceptionDetected("aspire", "Error", line));
            }
        }

        return results;
    }

    public static List<AspireResourceUnhealthy> ParseResources(string raw)
    {
        var results = new List<AspireResourceUnhealthy>();
        if (TryParseJsonRoot(raw, out var root))
        {
            foreach (var item in EnumerateItems(root, "resources", "items"))
            {
                if (item.ValueKind != JsonValueKind.Object) { continue; }
                var name = ReadString(item, "name", "resourceName", "displayName");
                var state = ReadString(item, "state", "status") ?? "Unknown";
                var health = ReadString(item, "health", "healthStatus");
                if (!string.IsNullOrWhiteSpace(name))
                {
                    results.Add(new AspireResourceUnhealthy(name, state, health));
                }
            }

            return results;
        }

        foreach (var line in raw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IsUnhealthy(line, null))
            {
                var token = line.Split([' ', '|', ':'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "resource";
                results.Add(new AspireResourceUnhealthy(token, "Unhealthy", line));
            }
        }

        return results;
    }

    public static bool IsUnhealthy(string? state, string? health)
    {
        var combined = $"{state} {health}";
        return combined.Contains("FailedToStart", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Unhealthy", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Degraded", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Exited", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Stopped", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryParseJsonRoot(string raw, out JsonElement root)
    {
        var trimmed = raw.TrimStart();
        if (trimmed.Length == 0 || (trimmed[0] != '{' && trimmed[0] != '['))
        {
            root = default;
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            root = doc.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            root = default;
            return false;
        }
    }

    private static IEnumerable<JsonElement> EnumerateItems(JsonElement root, params string[] arrayPropertyNames)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray()) { yield return item; }
            yield break;
        }

        if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in arrayPropertyNames)
            {
                if (root.TryGetProperty(prop, out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in arr.EnumerateArray()) { yield return item; }
                    yield break;
                }
            }
        }
    }

    private static string? ReadString(JsonElement obj, params string[] names)
    {
        foreach (var name in names)
        {
            if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
            {
                var value = prop.GetString();
                if (!string.IsNullOrWhiteSpace(value)) { return value; }
            }
        }

        return null;
    }
}
