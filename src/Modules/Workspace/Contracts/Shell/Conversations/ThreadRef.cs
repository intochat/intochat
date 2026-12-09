using DigitalBrain;

namespace IntoChat.OS.Modules.Flutter.Conversations;

/// <summary>
/// A thread's canonical identity: the brain that hosts its conversation neuron and that neuron's key.
/// Every wire that names a thread crosses as <see cref="ToWire"/> and is read back through
/// <see cref="TryParse"/>, so no caller re-derives one from a title, a prefix or a brain guess.
/// </summary>
public readonly record struct ThreadRef(BrainId Host, string Key)
{
    public const string KeyPrefix = "conversations/";

    public static ThreadRef From(NeuronId id) => new(id.Brain, id.Key);

    /// <summary>The conversation key of a person-owned thread id: "main", "c-…", "dm-…" or "room-…".</summary>
    public static ThreadRef Local(BrainId host, string threadId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
        var clean = threadId.Trim();
        return new(host, clean.StartsWith(KeyPrefix, StringComparison.Ordinal) ? clean : KeyPrefix + clean);
    }

    /// <summary>Parses "{host}|{key}" (the wire) or a full "{brain}/{type}/{key}" neuron id.</summary>
    public static bool TryParse(string? wire, out ThreadRef value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(wire))
        {
            return false;
        }

        var trimmed = wire.Trim();
        var bar = trimmed.IndexOf('|');
        if (bar > 0)
        {
            var host = trimmed[..bar];
            var key = trimmed[(bar + 1)..];
            if (!BrainId.IsValid(host) || string.IsNullOrWhiteSpace(key))
            {
                return false;
            }

            value = new ThreadRef(new BrainId(host), key);
            return true;
        }

        if (NeuronId.TryParse(trimmed, out var id))
        {
            value = From(id);
            return true;
        }

        return false;
    }

    /// <summary>The thread id a person's directory entry uses for this thread's key.</summary>
    public string ShortKey => Key.StartsWith(KeyPrefix, StringComparison.Ordinal) ? Key[KeyPrefix.Length..] : Key;

    public NeuronId ToNeuronId() => new(Host, IConversation.Type, Key);

    public string ToWire() => $"{Host.Value}|{Key}";
}
