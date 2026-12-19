namespace IntoChat.OS.Modules.AI.Agents;

public enum AiResponseModality
{
    Text = 0,
    Voice = 1,
}

public interface IAiVoiceTurnPolicy
{
    bool IsVoiceTurn(string conversationKey, string? messageId);
    string VoiceDirective { get; }
}

internal sealed class DefaultAiVoiceTurnPolicy : IAiVoiceTurnPolicy
{
    private const string DefaultDirective =
        "Voice response rules (ASD-STE100): Reply in 1 to 3 short spoken sentences. "
        + "Use at most 20 words per sentence. Use active voice and plain everyday words. "
        + "Never output markdown, bullet lists, numbered lists, code blocks, JSON, or URLs.";

    public string VoiceDirective => DefaultDirective;

    public bool IsVoiceTurn(string conversationKey, string? messageId)
        => (!string.IsNullOrWhiteSpace(messageId)
                && (messageId.StartsWith("voice:", StringComparison.OrdinalIgnoreCase)
                    || messageId.StartsWith("voice/", StringComparison.OrdinalIgnoreCase)))
            || (!string.IsNullOrWhiteSpace(conversationKey)
                && conversationKey.Contains("/voice", StringComparison.OrdinalIgnoreCase));
}

public sealed record ConversationToolEvent(string Id, string Name, string Status, string Label);
