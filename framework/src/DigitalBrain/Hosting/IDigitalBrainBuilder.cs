using System.Diagnostics.CodeAnalysis;
using DigitalBrain.State;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DigitalBrain.Hosting;

/// <summary>Compile-time descriptor for an embedding compass model participating in multi-model centroid entry.</summary>
public interface IEmbeddingCompassCard
{
    static abstract string ModelId { get; }
    static abstract int Dimensions { get; }
}

/// <summary>Compile-time descriptor for a language/reasoning model assigned to a cognitive tier.</summary>
public interface ICognitiveModelCard
{
    static abstract string ModelId { get; }
    static abstract string Vendor { get; }
}

/// <summary>Compile-time descriptor for speech-to-text recognition.</summary>
public interface ISpeechHearCard
{
    static abstract string ModelId { get; }
}

/// <summary>Compile-time descriptor for text-to-speech synthesis.</summary>
public interface ISpeechSpeakCard
{
    static abstract string ModelId { get; }
}

/// <summary>Cognitive model role within a composed DigitalBrain instance.</summary>
public enum CognitiveModelRole
{
    Fast = 0,
    Balanced = 1,
    Reasoning = 2,
}

/// <summary>Configuration options for the Graph B sparse wave resonance and anti-seizure Hebbian plasticity engine.</summary>
public sealed class ResonanceEngineOptions
{
    public int MaxPropagationHops { get; set; } = 3;
    public float ActivationThreshold { get; set; } = 0.25f;
    public float MaxActiveFrontierRatio { get; set; } = 0.05f;
    public float MaxEdgeWeight { get; set; } = 1.0f;
    public float RowWeightBudget { get; set; } = 4.0f;
    public float HebbianLearningRate { get; set; } = 0.08f;
    public float PassiveDecayRate { get; set; } = 0.005f;
    public float PatternMergeOverlapThreshold { get; set; } = 0.80f;
}

/// <summary>Out-of-process or WASM-jailed evaluator for 5-10 LOC pure C# fractal RuleExpressions.</summary>
public interface IRuleExpressionEvaluator
{
    ValueTask<object?> EvaluateAsync(string ruleId, string csharpExpression, IReadOnlyDictionary<string, string> bindings, long seed, CancellationToken ct = default);
}

/// <summary>Immutable snapshot of the cognitive capabilities declared on an <see cref="IDigitalBrainBuilder"/>.</summary>
public sealed record DigitalBrainBlueprint(
    string Name,
    IReadOnlyList<(string ModelId, int Dimensions)> Compasses,
    IReadOnlyDictionary<CognitiveModelRole, (string Vendor, string ModelId)> Models,
    string? HearModelId,
    string? SpeakModelId,
    string? StorageSuiteName,
    ResonanceEngineOptions Resonance);

/// <summary>Fluent, type-safe composition builder for a pure DigitalBrain cognitive and actor runtime.</summary>
public interface IDigitalBrainBuilder
{
    string Name { get; }

    IServiceCollection Services { get; }

    IDigitalBrainBuilder WithCompass<TCompass>() where TCompass : IEmbeddingCompassCard;

    IDigitalBrainBuilder WithCompass<TPrimary, TSecondary>()
        where TPrimary : IEmbeddingCompassCard
        where TSecondary : IEmbeddingCompassCard;

    IDigitalBrainBuilder WithFast<TModel>() where TModel : ICognitiveModelCard;

    IDigitalBrainBuilder WithBalanced<TModel>() where TModel : ICognitiveModelCard;

    IDigitalBrainBuilder WithReasoning<TModel>() where TModel : ICognitiveModelCard;

    IDigitalBrainBuilder WithSpeech<THear, TSpeak>()
        where THear : ISpeechHearCard
        where TSpeak : ISpeechSpeakCard;

    IDigitalBrainBuilder UseStorageSuite(IBrainStorageSuite suite);

    IDigitalBrainBuilder WithStateStore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TStore>() where TStore : class, IBrainStateStore;

    IDigitalBrainBuilder WithGraphStore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TStore>() where TStore : class, IBrainGraphStore;

    IDigitalBrainBuilder WithVectorStore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TStore>() where TStore : class, IBrainVectorStore;

    IDigitalBrainBuilder WithCasStore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TStore>() where TStore : class, IBrainCasStore;

    IDigitalBrainBuilder WithResonanceEngine(Action<ResonanceEngineOptions>? configure = null);

    IDigitalBrainBuilder WithRuleEvaluator<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEvaluator>() where TEvaluator : class, IRuleExpressionEvaluator;

    DigitalBrainBlueprint BuildBlueprint();
}

public static class DigitalBrainBuilderExtensions
{
    public static IDigitalBrainBuilder AddDigitalBrain(this IServiceCollection services, string name = "main")
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var builder = new DigitalBrainBuilder(name.Trim(), services);
        services.AddSingleton<IDigitalBrainBuilder>(builder);
        services.TryAddSingleton(sp => sp.GetRequiredService<IDigitalBrainBuilder>().BuildBlueprint());
        return builder;
    }

    private sealed class DigitalBrainBuilder(string name, IServiceCollection services) : IDigitalBrainBuilder
    {
        private readonly List<(string ModelId, int Dimensions)> _compasses = [];
        private readonly Dictionary<CognitiveModelRole, (string Vendor, string ModelId)> _models = [];
        private readonly ResonanceEngineOptions _resonance = new();
        private string? _hearModel;
        private string? _speakModel;
        private string? _storageSuiteName;

        public string Name { get; } = name;

        public IServiceCollection Services { get; } = services;

        public IDigitalBrainBuilder WithCompass<TCompass>() where TCompass : IEmbeddingCompassCard
        {
            _compasses.Add((TCompass.ModelId, TCompass.Dimensions));
            return this;
        }

        public IDigitalBrainBuilder WithCompass<TPrimary, TSecondary>()
            where TPrimary : IEmbeddingCompassCard
            where TSecondary : IEmbeddingCompassCard
            => WithCompass<TPrimary>().WithCompass<TSecondary>();

        public IDigitalBrainBuilder WithFast<TModel>() where TModel : ICognitiveModelCard
        {
            _models[CognitiveModelRole.Fast] = (TModel.Vendor, TModel.ModelId);
            return this;
        }

        public IDigitalBrainBuilder WithBalanced<TModel>() where TModel : ICognitiveModelCard
        {
            _models[CognitiveModelRole.Balanced] = (TModel.Vendor, TModel.ModelId);
            return this;
        }

        public IDigitalBrainBuilder WithReasoning<TModel>() where TModel : ICognitiveModelCard
        {
            _models[CognitiveModelRole.Reasoning] = (TModel.Vendor, TModel.ModelId);
            return this;
        }

        public IDigitalBrainBuilder WithSpeech<THear, TSpeak>()
            where THear : ISpeechHearCard
            where TSpeak : ISpeechSpeakCard
        {
            _hearModel = THear.ModelId;
            _speakModel = TSpeak.ModelId;
            return this;
        }

        public IDigitalBrainBuilder UseStorageSuite(IBrainStorageSuite suite)
        {
            ArgumentNullException.ThrowIfNull(suite);
            _storageSuiteName = suite.Name;
            Services.RemoveAll<IBrainStorageSuite>();
            Services.AddSingleton(suite);
            suite.Register(Services);
            return this;
        }

        public IDigitalBrainBuilder WithStateStore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TStore>() where TStore : class, IBrainStateStore
        {
            Services.Replace(ServiceDescriptor.Singleton<IBrainStateStore, TStore>());
            return this;
        }

        public IDigitalBrainBuilder WithGraphStore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TStore>() where TStore : class, IBrainGraphStore
        {
            Services.Replace(ServiceDescriptor.Singleton<IBrainGraphStore, TStore>());
            return this;
        }

        public IDigitalBrainBuilder WithVectorStore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TStore>() where TStore : class, IBrainVectorStore
        {
            Services.Replace(ServiceDescriptor.Singleton<IBrainVectorStore, TStore>());
            return this;
        }

        public IDigitalBrainBuilder WithCasStore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TStore>() where TStore : class, IBrainCasStore
        {
            Services.Replace(ServiceDescriptor.Singleton<IBrainCasStore, TStore>());
            return this;
        }

        public IDigitalBrainBuilder WithResonanceEngine(Action<ResonanceEngineOptions>? configure = null)
        {
            configure?.Invoke(_resonance);
            Services.RemoveAll<ResonanceEngineOptions>();
            Services.AddSingleton(_resonance);
            return this;
        }

        public IDigitalBrainBuilder WithRuleEvaluator<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEvaluator>() where TEvaluator : class, IRuleExpressionEvaluator
        {
            Services.Replace(ServiceDescriptor.Singleton<IRuleExpressionEvaluator, TEvaluator>());
            return this;
        }

        public DigitalBrainBlueprint BuildBlueprint()
            => new(
                Name,
                [.. _compasses],
                new Dictionary<CognitiveModelRole, (string Vendor, string ModelId)>(_models),
                _hearModel,
                _speakModel,
                _storageSuiteName,
                _resonance);
    }
}
