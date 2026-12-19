using DigitalBrain;

namespace IntoChat.OS.Modules.AI.Agents.Signals;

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
