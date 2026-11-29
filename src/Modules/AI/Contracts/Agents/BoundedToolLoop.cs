using IntoChat.OS.Modules.AI.Inference;

namespace IntoChat.OS.Modules.AI.Agents;

// A bounded tool loop over plain model calls for a caller that records nothing between rounds (a run that is stored, stopped
// or streamed goes through AgentTurnLoop). Each round is one model call: its tool calls are answered and the loop goes on; a
// reply with none is settled, which either ends the loop with a value or sends a correction back as the next user message.
public static class BoundedToolLoop
{
    public readonly record struct Settled<T>(T? Value, string? Correction) where T : class
    {
        public static Settled<T> Done(T value) => new(value, null);
        public static Settled<T> Retry(string correction) => new(null, correction);
    }

    // Returns null when every round is used without a settled reply; the caller says what that means.
    public static async Task<T?> Run<T>(
        List<AiMessage> messages,
        int maxRounds,
        Func<IReadOnlyList<AiMessage>, CancellationToken, Task<InferenceResult>> generate,
        Func<AiToolCall, CancellationToken, Task<string>> execute,
        Func<string, int, CancellationToken, Task<Settled<T>>> settle,
        Func<int, AiToolCall[], Task>? onToolRound,
        CancellationToken ct) where T : class
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxRounds, 1);
        for (var round = 0; round < maxRounds; round++)
        {
            ct.ThrowIfCancellationRequested();
            var result = await generate(messages, ct);
            messages.AddRange(result.Messages);
            var calls = result.Messages.SelectMany(static message => message.Content).OfType<AiToolCall>().ToArray();
            if (calls.Length == 0)
            {
                var reply = string.Concat(result.Messages.SelectMany(static message => message.Content).OfType<AiText>().Select(static text => text.Text)).Trim();
                var settled = await settle(reply, round, ct);
                if (settled.Value is { } value) { return value; }
                messages.Add(new AiMessage("user", [new AiText(settled.Correction ?? "Your reply could not be used. Try again.")]));
                continue;
            }

            if (onToolRound is not null) { await onToolRound(round, calls); }
            var results = new AiContent[calls.Length];
            for (var i = 0; i < calls.Length; i++)
            {
                results[i] = new AiToolResult(calls[i].CallId, await execute(calls[i], ct));
            }
            messages.Add(new AiMessage("tool", results));
        }

        return null;
    }
}
