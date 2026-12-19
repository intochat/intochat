using System.Collections.Concurrent;
using System.Reflection;
using DigitalBrain.Components;
using DigitalBrain.Neurons;

namespace DigitalBrain.Kernel;

internal sealed record DeclarativeReactRule(string SubscriberType, Type? SourceType, Type SignalType, string SignalAlias);

internal sealed class DeclarativeReactsIndex
{
    internal const string DefaultKey = "default";

    private readonly ConcurrentDictionary<string, DeclarativeReactRule[]> _bySubscriber = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private DeclarativeReactRule[] _all = [];

    public void Register(string neuronType, Type neuronClass)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(neuronType);
        ArgumentNullException.ThrowIfNull(neuronClass);
        if (neuronClass.IsDefined(typeof(StatelessNeuronAttribute), inherit: false)) { return; }
        var rules = ExtractRules(neuronType, neuronClass);
        if (rules.Length == 0) { return; }
        lock (_gate)
        {
            _bySubscriber[neuronType] = rules;
            _all = [.. _bySubscriber.Values.SelectMany(static r => r)];
        }
    }

    public void RegisterRange(IEnumerable<(string NeuronType, Type NeuronClass)> registrations)
    {
        ArgumentNullException.ThrowIfNull(registrations);
        foreach (var (neuronType, neuronClass) in registrations) { Register(neuronType, neuronClass); }
    }

    public bool IsDeclarativeSubscriber(NeuronId subscriber)
        => string.Equals(subscriber.Key, DefaultKey, StringComparison.Ordinal) && _bySubscriber.ContainsKey(subscriber.Type);

    public IReadOnlyList<string> AliasesOf(NeuronId subscriber)
        => !string.Equals(subscriber.Key, DefaultKey, StringComparison.Ordinal) || !_bySubscriber.TryGetValue(subscriber.Type, out var rules)
            ? []
            : [.. rules.Select(static r => r.SignalAlias).Distinct(StringComparer.Ordinal)];

    public bool Accepts(NeuronId subscriber, NeuronId publisher, string alias, Func<string, Type?> neuronClassOf, Func<string, Type?> signalTypeOf)
    {
        if (publisher == subscriber) { return false; }
        if (!string.Equals(subscriber.Key, DefaultKey, StringComparison.Ordinal) || !_bySubscriber.TryGetValue(subscriber.Type, out var rules)) { return false; }
        var publisherClass = neuronClassOf(publisher.Type);
        var signalType = signalTypeOf(alias);
        foreach (var rule in rules) { if (Matches(rule, publisherClass, alias, signalType)) { return true; } }
        return false;
    }

    public IEnumerable<NeuronId> Hearing(NeuronId publisher, IReadOnlyCollection<string> aliases, Func<string, Type?> neuronClassOf, Func<string, Type?> signalTypeOf)
    {
        var snapshot = Volatile.Read(ref _all);
        if (snapshot.Length == 0 || aliases.Count == 0) { return []; }
        var publisherClass = neuronClassOf(publisher.Type);
        HashSet<NeuronId>? matched = null;
        foreach (var rule in snapshot)
        {
            var subscriber = new NeuronId(publisher.Brain, rule.SubscriberType, DefaultKey);
            if (subscriber == publisher) { continue; }
            if (aliases.Any(alias => Matches(rule, publisherClass, alias, signalTypeOf(alias))))
            {
                matched ??= [];
                matched.Add(subscriber);
            }
        }
        return matched ?? (IEnumerable<NeuronId>)[];
    }

    public IReadOnlyList<NeuronId> Due(BrainId brain, IJournalView journal, Func<string, Type?> neuronClassOf, Func<string, Type?> signalTypeOf)
    {
        var snapshot = Volatile.Read(ref _all);
        if (snapshot.Length == 0) { return []; }
        HashSet<NeuronId>? due = null;
        foreach (var mark in journal.Marks(null))
        {
            if (mark.Publisher.Brain != brain) { continue; }
            foreach (var subscriber in Hearing(mark.Publisher, [mark.Alias], neuronClassOf, signalTypeOf))
            {
                var wide = journal.Subscriptions.Of(subscriber)?.Of(null);
                if (wide is null || !wide.Wants(subscriber, mark.Publisher, mark.Alias, signalTypeOf))
                {
                    due ??= [];
                    due.Add(subscriber);
                }
            }
        }
        return due is null ? [] : [.. due];
    }

    private static bool Matches(DeclarativeReactRule rule, Type? publisherClass, string alias, Type? signalType)
    {
        var aliasMatch = string.Equals(rule.SignalAlias, alias, StringComparison.Ordinal)
                         || (signalType is not null && rule.SignalType.IsAssignableFrom(signalType));
        if (!aliasMatch) { return false; }
        if (rule.SourceType is null || rule.SourceType == typeof(object) || rule.SourceType == typeof(Neuron)) { return true; }
        return publisherClass is not null && rule.SourceType.IsAssignableFrom(publisherClass);
    }

    private static DeclarativeReactRule[] ExtractRules(string neuronType, Type neuronClass)
    {
        var rules = new List<DeclarativeReactRule>();
        var covered = new HashSet<Type>();
        var seen = new HashSet<(Type?, Type)>();
        foreach (var attr in neuronClass.GetCustomAttributes<ReactsAttribute>(inherit: true))
        {
            if (attr.Signal is not null && typeof(Signal).IsAssignableFrom(attr.Signal) && seen.Add((attr.Source, attr.Signal)))
            {
                covered.Add(attr.Signal);
                rules.Add(new DeclarativeReactRule(neuronType, attr.Source, attr.Signal, SignalAliases.Of(attr.Signal)));
            }
        }
        foreach (var signalType in ComponentManifests.ReactsOf(neuronClass))
        {
            if (signalType is not null && typeof(Signal).IsAssignableFrom(signalType)
                && !covered.Contains(signalType) && ReactionTable.Find(neuronClass, signalType) is not null && seen.Add((null, signalType)))
            {
                rules.Add(new DeclarativeReactRule(neuronType, null, signalType, SignalAliases.Of(signalType)));
            }
        }
        return rules.Count == 0 ? [] : [.. rules];
    }
}
