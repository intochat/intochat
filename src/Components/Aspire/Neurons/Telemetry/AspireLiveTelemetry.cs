using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Serialization;
using DigitalBrain.State;

namespace IntoChat.Aspire;

internal sealed record AspirePendingCommand(
    string PlanId,
    string Resource,
    string InstanceId,
    string Command,
    DateTimeOffset RequestedAt = default);

[ExportableState]
internal sealed record AspireTelemetryState(
    AspireLogEntry[] StructuredLogs,
    AspireTraceSpan[] Traces)
{
    public AspireTelemetryState() : this([], [])
    {
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AspirePendingCommand[]? PendingCommands { get; init; }
}

internal static class AspireLiveTelemetry
{
    private const int MaxLiveSpans = 200;
    private static readonly ConcurrentQueue<AspireTraceSpan> LiveSpans = new();
    private static int _listenerInitialized;

    public static void EnsureListener()
    {
        if (Interlocked.Exchange(ref _listenerInitialized, 1) != 0)
        {
            return;
        }

        var listener = new ActivityListener
        {
            ShouldListenTo = static source =>
                source.Name.StartsWith("IntoChat", StringComparison.OrdinalIgnoreCase)
                || source.Name.StartsWith("DigitalBrain", StringComparison.OrdinalIgnoreCase)
                || source.Name.StartsWith("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase),
            Sample = static (ref _) => ActivitySamplingResult.AllData,
            ActivityStopped = static activity =>
            {
                LiveSpans.Enqueue(ToSpan(activity));
                while (LiveSpans.Count > MaxLiveSpans && LiveSpans.TryDequeue(out _))
                {
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
    }

    internal static AspireTraceSpan ToSpan(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        var status = activity.Status == ActivityStatusCode.Error ? "Error" : "Ok";
        var error = activity.Status == ActivityStatusCode.Error
            ? (activity.StatusDescription ?? activity.GetTagItem("error.type")?.ToString())
            : null;
        var resource = string.IsNullOrWhiteSpace(activity.Source.Name) ? KernelNames.Os : activity.Source.Name;
        return AspireRedaction.Span(new AspireTraceSpan(
            activity.TraceId.ToString(),
            activity.SpanId.ToString(),
            resource,
            activity.DisplayName ?? activity.OperationName,
            status,
            (long)Math.Round(activity.Duration.TotalMicroseconds),
            error));
    }

    public static AspireTraceSpan[] SnapshotSpans() => [.. LiveSpans];
}
