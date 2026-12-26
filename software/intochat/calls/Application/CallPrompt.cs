using CallTranscriptLine = IntoChat.Software.Calls.Contracts.CallTranscriptLine;
using IntoChat.Software.Calls.Contracts;
using IntoChat.Software.Calls.Infrastructure.Voice;
namespace IntoChat.Software.Calls.Application;

internal static class CallPrompt
{
    public static string Format(
        IReadOnlyList<CallTranscriptLine> history,
        string currentTurnId,
        string speakerName,
        string text,
        bool includeActions,
        int maxLines = 10)
    {
        ArgumentNullException.ThrowIfNull(history);

        var recent = history
            .Where(static l => l.IsFinal && !string.IsNullOrWhiteSpace(l.Text))
            .Where(l => !string.Equals(l.TurnId, currentTurnId, StringComparison.Ordinal))
            .TakeLast(Math.Max(1, maxLines))
            .Select(static l => $"[{l.Speaker}]: {l.Text}")
            .ToArray();

        var header = recent.Length == 0
            ? string.Empty
            : "Recent conversation in this call:\n" + string.Join('\n', recent) + "\n\n";

        var action = includeActions
            ? " If the request needs an OS action (for example checking the CRM, calendar, or tasks), use run_brain_turn instead of guessing."
            : " Answer conversationally; private owner tools are not available for this speaker.";

        return header
            + $"{speakerName} is addressing you now: \"{text}\"\n"
            + "Answer in the call." + action;
    }
}
