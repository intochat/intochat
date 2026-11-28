using DigitalBrain;

namespace IntoChat.OS.Modules.AI.Agents.Signals;

/// <summary>
/// Published by an owner-trusted conversation after a turn's reply is committed, so episode capture, fact consolidation and
/// System-1 learning run off the reply path. Text is already masked and clipped. <see cref="SingleTool"/> names the one tool a
/// turn called successfully when it called exactly one, which is what System-1 learns a precedent from.
/// Delivery is at-least-once: handlers are idempotent by content.
/// </summary>
[Signal("ai.turn.settled")]
public sealed record TurnSettled(string ConversationId, string RunId, string AgentId, string UserText, string Reply) : DigitalBrain.Signal
{
    public const int MaxTextCharacters = 600;

    public string? MemoryScopeKey { get; init; }

    public string? SquadScopeKey { get; init; }

    public string? SingleTool { get; init; }

    public static string Clip(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        return trimmed.Length <= MaxTextCharacters ? trimmed : trimmed[..MaxTextCharacters];
    }
}
