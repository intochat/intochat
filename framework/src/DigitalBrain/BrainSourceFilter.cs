using DigitalBrain.Invocation;

namespace DigitalBrain;

public static class BrainSourceFilter
{
    public delegate bool SourceOwnershipRule(
        ReadOnlySpan<char> parentType,
        ReadOnlySpan<char> parentKey,
        string childType,
        string childKey);

    private static SourceOwnershipRule[] _rules = [];

    public static void RegisterOwnershipRule(SourceOwnershipRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        while (true)
        {
            var current = Volatile.Read(ref _rules);
            if (Array.IndexOf(current, rule) >= 0) { return; }
            var next = (SourceOwnershipRule[])[.. current, rule];
            if (Interlocked.CompareExchange(ref _rules, next, current) == current) { return; }
        }
    }

    public static void RegisterDelimitedOwnership(
        string parentType,
        string[] childTypes,
        char delimiter,
        bool ignoreCase = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parentType);
        ArgumentNullException.ThrowIfNull(childTypes);
        RegisterOwnershipRule((pType, pKey, cType, cKey) =>
            pType.Equals(parentType, StringComparison.Ordinal)
            && Array.IndexOf(childTypes, cType) >= 0
            && (ignoreCase
                ? HasCaseInsensitiveDelimitedKeyPrefix(cKey, pKey, delimiter)
                : HasDelimitedKeyPrefix(cKey, pKey, delimiter)));
    }

    public static void RegisterWildcardOwnership(string parentType, params string[] childTypes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parentType);
        ArgumentNullException.ThrowIfNull(childTypes);
        RegisterOwnershipRule((pType, _, cType, _) =>
            pType.Equals(parentType, StringComparison.Ordinal)
            && Array.IndexOf(childTypes, cType) >= 0);
    }

    public static string Resolve(object source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source switch
        {
            NeuronProxy proxy => proxy.Target.ToString(),
            NeuronId id => id.ToString(),
            string text when !string.IsNullOrWhiteSpace(text) => text.Trim(),
            _ => throw new ArgumentException(
                $"Expected a neuron proxy from Brain.Get<T>(...), a NeuronId, or a non-empty source filter, got '{source.GetType().FullName}'.",
                nameof(source)),
        };
    }

    public static bool Matches(NeuronId publisher, string? from)
    {
        if (string.IsNullOrWhiteSpace(from)) { return true; }
        if (string.Equals(publisher.ToString(), from, StringComparison.Ordinal)
            || string.Equals(publisher.Key, from, StringComparison.Ordinal)
            || string.Equals(publisher.Type, from, StringComparison.Ordinal))
        {
            return true;
        }
        if (NeuronId.TryParse(from, out var filterId)) { return MatchesNeuronId(publisher, filterId); }
        var slash = from.IndexOf('/', StringComparison.Ordinal);
        if (slash <= 0) { return false; }
        var left = from.AsSpan(0, slash);
        var right = from.AsSpan(slash + 1);
        return (right.Equals(publisher.Key, StringComparison.Ordinal)
                && (left.Equals(publisher.Brain.Value, StringComparison.Ordinal) || left.Equals(publisher.Type, StringComparison.Ordinal)))
            || MatchesAggregateTypeAndKey(left, right, publisher.Type, publisher.Key);
    }

    public static bool MatchesNeuronId(NeuronId publisher, NeuronId source)
        => publisher == source
            || (publisher.Brain == source.Brain
                && MatchesAggregateTypeAndKey(source.Type, source.Key, publisher.Type, publisher.Key));

    private static bool MatchesAggregateTypeAndKey(
        ReadOnlySpan<char> parentType,
        ReadOnlySpan<char> parentKey,
        string childType,
        string childKey)
    {
        if (parentKey.IsEmpty) { return false; }
        foreach (var rule in Volatile.Read(ref _rules))
        {
            if (rule(parentType, parentKey, childType, childKey)) { return true; }
        }
        if (childType.Length <= parentType.Length + 1
            || !childType.AsSpan().StartsWith(parentType, StringComparison.Ordinal)
            || childType[parentType.Length] != '.')
        {
            return false;
        }
        return childKey.AsSpan().Equals(parentKey, StringComparison.Ordinal)
            || HasDelimitedKeyPrefix(childKey, parentKey, '#')
            || HasDelimitedKeyPrefix(childKey, parentKey, '@')
            || HasDelimitedKeyPrefix(childKey, parentKey, '/')
            || HasDelimitedKeyPrefix(childKey, parentKey, '-');
    }

    private static bool HasDelimitedKeyPrefix(string childKey, ReadOnlySpan<char> parentKey, char delimiter)
        => childKey.Length > parentKey.Length + 1
            && childKey.AsSpan().StartsWith(parentKey, StringComparison.Ordinal)
            && childKey[parentKey.Length] == delimiter;

    private static bool HasCaseInsensitiveDelimitedKeyPrefix(string childKey, ReadOnlySpan<char> parentKey, char delimiter)
        => childKey.Length > parentKey.Length + 1
            && childKey.AsSpan(0, parentKey.Length).Equals(parentKey, StringComparison.OrdinalIgnoreCase)
            && childKey[parentKey.Length] == delimiter;
}
