using DigitalBrain;

namespace IntoChat.OS.Modules.Flutter.Conversations;

public readonly record struct ThreadRef(BrainId Host, string Key)
{
    public const string KeyPrefix = "conversations/";

    public static ThreadRef From(NeuronId id) => new(id.Brain, id.Key);

    public static ThreadRef Local(BrainId host, string threadId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
        var clean = threadId.Trim();
        return new(host, clean.StartsWith(KeyPrefix, StringComparison.Ordinal) ? clean : KeyPrefix + clean);
    }

    public static bool TryParse(string? wire, out ThreadRef value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(wire)) { return false; }
        var trimmed = wire.Trim();
        var bar = trimmed.IndexOf('|');
        if (bar > 0)
        {
            var host = trimmed[..bar];
            var key = trimmed[(bar + 1)..];
            if (!BrainId.IsValid(host) || string.IsNullOrWhiteSpace(key)) { return false; }
            value = new ThreadRef(new BrainId(host), key);
            return true;
        }
        if (NeuronId.TryParse(trimmed, out var id)) { value = From(id); return true; }
        return false;
    }

    public string ShortKey => Key.StartsWith(KeyPrefix, StringComparison.Ordinal) ? Key[KeyPrefix.Length..] : Key;

    public NeuronId ToNeuronId() => new(Host, IConversation.Type, Key);

    public string ToWire() => $"{Host.Value}|{Key}";
}
