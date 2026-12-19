using System.Text.Json;
using IntoChat.OS.Modules.AI.Agents.Context;

namespace IntoChat.OS.Modules.Apps;

internal static class PresenceSnapshotEvaluator
{
    internal sealed record RunSnapshot(string RunId, DateTimeOffset Started, string? TraceId, string? Tool, string? Arguments);
    internal sealed record WaitSnapshot(string? FlowId, string? Step, string? FlowType, string Reason);

    public static Presence Evaluate(
        TimeSpan listeningWindow,
        DateTimeOffset now,
        RunSnapshot? run,
        WaitSnapshot? wait,
        bool blocked,
        IReadOnlyDictionary<(string Context, string Name), string> interrupts,
        ContextEntry? focusEntry,
        DateTimeOffset turnStarted,
        string? trace,
        string? kind,
        long currentRevision)
    {
        var focus = focusEntry is { Provenance: { } written } entry && written.At > turnStarted ? PresenceText.FocusOf(entry) : null;
        PresenceState state;
        string? flowId = null, step = null, flowType = null, reason = null;

        if (interrupts.Count > 0 || blocked) { state = PresenceState.Paused; reason = interrupts.Values.FirstOrDefault(); }
        else if (wait is not null) { state = PresenceState.Waiting; (flowId, step, flowType, reason) = (wait.FlowId, wait.Step, wait.FlowType, wait.Reason); }
        else if (run is { Tool: not null } tool)
        {
            state = IsSearch(tool) ? PresenceState.Searching : PresenceState.Working;
            reason = string.IsNullOrWhiteSpace(tool.Tool) ? null : tool.Tool;
        }
        else { state = run is not null && now - run.Started < listeningWindow ? PresenceState.Listening : PresenceState.Idle; }

        return new Presence(state, flowId, step, flowType, kind, trace, focus, reason, currentRevision);
    }

    private static bool IsSearch(RunSnapshot run)
    {
        static bool Reads(string? name) => name is not null
            && (name.StartsWith("search", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("read", StringComparison.OrdinalIgnoreCase)
                || name.Contains("_search", StringComparison.OrdinalIgnoreCase)
                || name.Contains("_read", StringComparison.OrdinalIgnoreCase));

        if (Reads(run.Tool)) { return true; }
        if (string.IsNullOrEmpty(run.Arguments)) { return false; }
        try
        {
            using var document = JsonDocument.Parse(run.Arguments);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("method", out var method)
                && method.ValueKind == JsonValueKind.String
                && Reads(method.GetString());
        }
        catch (JsonException) { return false; }
    }
}
