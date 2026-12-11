using DigitalBrain.Invocation;

namespace DigitalBrain;

/// <summary>
/// A brain: resolves typed neuron contracts, publishes signals, and streams journaled events within one <see cref="BrainId"/>.
/// </summary>
public interface IBrain
{
    /// <summary>This brain's identifier.</summary>
    BrainId Id { get; }

    /// <summary>Resolves the default neuron of <typeparamref name="T"/> in this brain.</summary>
    T Get<T>() where T : class;

    /// <summary>Resolves the neuron of <typeparamref name="T"/> at <paramref name="key"/> in this brain.</summary>
    T Get<T>(string key) where T : class;

    /// <summary>Resolves the neuron of <typeparamref name="T"/> at <paramref name="id"/>.</summary>
    T Get<T>(NeuronId id) where T : class;

    /// <summary>Publishes <paramref name="signal"/> into this brain's signal log.</summary>
    ValueTask Publish<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal;

    /// <summary>Streams journaled <typeparamref name="TSignal"/> events published in this brain after subscription opens.</summary>
    IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(string? from = null, CancellationToken ct = default)
        where TSignal : Signal;

    /// <summary>Streams journaled events matching any of <paramref name="signalTypes"/> published in this brain after subscription opens.</summary>
    IAsyncEnumerable<BrainEvent<Signal>> On(Type[] signalTypes, string? from = null, CancellationToken ct = default);

    /// <summary>Streams journaled <typeparamref name="TSignal"/> events published by <paramref name="source"/> (or its child aggregate neurons).</summary>
    IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(object source, CancellationToken ct = default)
        where TSignal : Signal
        => On<TSignal>(BrainSourceFilter.Resolve(source), ct);

    /// <summary>Streams journaled events matching <typeparamref name="T1"/> or <typeparamref name="T2"/> in this brain.</summary>
    IAsyncEnumerable<BrainEvent<Signal>> On<T1, T2>(CancellationToken ct = default)
        where T1 : Signal
        where T2 : Signal
        => On([typeof(T1), typeof(T2)], null, ct);

    /// <summary>Streams journaled events matching <typeparamref name="T1"/> or <typeparamref name="T2"/> published by <paramref name="source"/> (or its child aggregate neurons).</summary>
    IAsyncEnumerable<BrainEvent<Signal>> On<T1, T2>(object source, CancellationToken ct = default)
        where T1 : Signal
        where T2 : Signal
        => On([typeof(T1), typeof(T2)], BrainSourceFilter.Resolve(source), ct);

    /// <summary>Streams journaled events matching <typeparamref name="T1"/>, <typeparamref name="T2"/>, or <typeparamref name="T3"/> in this brain.</summary>
    IAsyncEnumerable<BrainEvent<Signal>> On<T1, T2, T3>(CancellationToken ct = default)
        where T1 : Signal
        where T2 : Signal
        where T3 : Signal
        => On([typeof(T1), typeof(T2), typeof(T3)], null, ct);

    /// <summary>Streams journaled events matching <typeparamref name="T1"/>, <typeparamref name="T2"/>, or <typeparamref name="T3"/> published by <paramref name="source"/> (or its child aggregate neurons).</summary>
    IAsyncEnumerable<BrainEvent<Signal>> On<T1, T2, T3>(object source, CancellationToken ct = default)
        where T1 : Signal
        where T2 : Signal
        where T3 : Signal
        => On([typeof(T1), typeof(T2), typeof(T3)], BrainSourceFilter.Resolve(source), ct);

    /// <summary>Streams journaled events matching <paramref name="signalTypes"/> published by <paramref name="source"/> (or its child aggregate neurons).</summary>
    IAsyncEnumerable<BrainEvent<Signal>> On(Type[] signalTypes, object source, CancellationToken ct = default)
        => On(signalTypes, BrainSourceFilter.Resolve(source), ct);
}

/// <summary>Resolves and matches neuron stream source filters across exact and aggregate parent-to-child boundaries.</summary>
public static class BrainSourceFilter
{
    /// <summary>Extracts the canonical publisher filter string from a <see cref="NeuronProxy"/>, <see cref="NeuronId"/>, or non-empty string.</summary>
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

    /// <summary>Returns true when <paramref name="publisher"/> matches <paramref name="from"/> directly or as a child aggregate neuron of <paramref name="from"/>.</summary>
    public static bool Matches(NeuronId publisher, string? from)
    {
        if (string.IsNullOrWhiteSpace(from))
        {
            return true;
        }

        if (string.Equals(publisher.ToString(), from, StringComparison.Ordinal)
            || string.Equals(publisher.Key, from, StringComparison.Ordinal)
            || string.Equals(publisher.Type, from, StringComparison.Ordinal))
        {
            return true;
        }

        if (NeuronId.TryParse(from, out var filterId))
        {
            return MatchesNeuronId(publisher, filterId);
        }

        var slash = from.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0)
        {
            var left = from.AsSpan(0, slash);
            var right = from.AsSpan(slash + 1);
            if (right.Equals(publisher.Key, StringComparison.Ordinal)
                && (left.Equals(publisher.Brain.Value, StringComparison.Ordinal)
                    || left.Equals(publisher.Type, StringComparison.Ordinal)))
            {
                return true;
            }

            if (MatchesAggregateTypeAndKey(left, right, publisher.Type, publisher.Key))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns true when <paramref name="publisher"/> equals <paramref name="source"/> or is a child aggregate neuron owned by <paramref name="source"/>.</summary>
    public static bool MatchesNeuronId(NeuronId publisher, NeuronId source)
    {
        if (publisher == source)
        {
            return true;
        }

        if (publisher.Brain != source.Brain)
        {
            return false;
        }

        return MatchesAggregateTypeAndKey(source.Type, source.Key, publisher.Type, publisher.Key);
    }

    private static bool MatchesAggregateTypeAndKey(
        ReadOnlySpan<char> parentType,
        ReadOnlySpan<char> parentKey,
        string childType,
        string childKey)
    {
        if (parentKey.IsEmpty)
        {
            return false;
        }

        // github.repo/{owner}/{repo} owns github.pr/{owner}/{repo}#{number} and github.issue/{owner}/{repo}#{number}
        if (parentType.Equals("github.repo", StringComparison.Ordinal)
            && childType is "github.pr" or "github.issue")
        {
            return HasDelimitedKeyPrefix(childKey, parentKey, '#');
        }

        // linear.team/{teamKey} owns linear.issue/{teamKey}-{number} (case-insensitive team key)
        if (parentType.Equals("linear.team", StringComparison.Ordinal)
            && childType is "linear.issue")
        {
            return HasCaseInsensitiveDelimitedKeyPrefix(childKey, parentKey, '-');
        }

        // ai.work/{default} owns ai.work.item/{workId} and ai.work/* signals
        if (parentType.Equals("ai.work", StringComparison.Ordinal)
            && childType is "ai.work" or "ai.work.item")
        {
            return true;
        }

        // Generic dotted aggregate child: e.g. devbox/{key} owns devbox.roslyn/{key}@... or devbox.aspire/{key}#...
        if (childType.Length > parentType.Length + 1
            && childType.AsSpan().StartsWith(parentType, StringComparison.Ordinal)
            && childType[parentType.Length] == '.')
        {
            return childKey.AsSpan().Equals(parentKey, StringComparison.Ordinal)
                || HasDelimitedKeyPrefix(childKey, parentKey, '#')
                || HasDelimitedKeyPrefix(childKey, parentKey, '@')
                || HasDelimitedKeyPrefix(childKey, parentKey, '/')
                || HasDelimitedKeyPrefix(childKey, parentKey, '-');
        }

        return false;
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

/// <summary>A journaled signal observed from an <see cref="IBrain"/> stream.</summary>
public sealed record BrainEvent<TSignal>(
    long Sequence,
    NeuronId Publisher,
    string TraceId,
    DateTimeOffset Timestamp,
    TSignal Signal) where TSignal : Signal;
