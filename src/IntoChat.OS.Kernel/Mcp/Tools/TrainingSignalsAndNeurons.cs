using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Runtime.Orleans.Neurons;
using DigitalBrain.Runtime.Orleans.Serialization;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Kernel.Mcp.Tools;

public sealed record BrainEntrySignal(string Channel, string Payload) : Signal;

public sealed record BrainTrainingSignal(string Channel, string Payload, int Step = 0) : Signal;

public sealed record BrainTransformedSignal(string Channel, string Payload, string Tag) : Signal;

public sealed record BrainReplySignal(string Channel, string Result) : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(BrainEntrySignal))]
[JsonSerializable(typeof(BrainTrainingSignal))]
[JsonSerializable(typeof(BrainTransformedSignal))]
[JsonSerializable(typeof(BrainReplySignal))]
internal sealed partial class TrainingSignalsJsonContext : JsonSerializerContext;

internal sealed class TrainingRelayNeuron(NeuronId id) : INeuron
{
    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is BrainEntrySignal entry)
            {
                yield return new BrainTrainingSignal(entry.Channel, entry.Payload, 1);
            }
            else if (signals.Span[i] is BrainTrainingSignal training)
            {
                yield return new BrainTrainingSignal(training.Channel, training.Payload, training.Step + 1);
            }
            else if (signals.Span[i] is BrainTransformedSignal transformed)
            {
                yield return transformed;
            }
        }
    }
}

internal sealed class TrainingTransformNeuron(NeuronId id) : INeuron
{
    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is BrainEntrySignal entry)
            {
                yield return new BrainTrainingSignal(entry.Channel, entry.Payload, 1);
            }
            else if (signals.Span[i] is BrainTrainingSignal training)
            {
                yield return new BrainTransformedSignal(
                    training.Channel,
                    $"{training.Payload}:transformed",
                    $"step-{training.Step + 1}");
            }
        }
    }
}

internal sealed class TrainingSinkNeuron(NeuronId id) : INeuron
{
    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is BrainTransformedSignal transformed)
            {
                yield return new BrainReplySignal(transformed.Channel, $"{transformed.Payload}|{transformed.Tag}");
            }
            else if (signals.Span[i] is BrainTrainingSignal training)
            {
                yield return new BrainReplySignal(training.Channel, $"{training.Payload}|step-{training.Step}");
            }
        }
    }
}

internal sealed class TrainingEchoNeuron(NeuronId id) : INeuron
{
    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is BrainEntrySignal entry)
            {
                yield return new BrainTrainingSignal(entry.Channel, entry.Payload, 1);
            }
            else if (signals.Span[i] is BrainTrainingSignal training)
            {
                yield return new BrainReplySignal(training.Channel, $"echo:{training.Payload}");
            }
            else if (signals.Span[i] is BrainTransformedSignal transformed)
            {
                yield return new BrainReplySignal(transformed.Channel, $"echo:{transformed.Payload}");
            }
        }
    }
}

internal sealed class TrainingStrictSinkNeuron(NeuronId id) : INeuron
{
    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is BrainTransformedSignal transformed)
            {
                yield return new BrainReplySignal(transformed.Channel, $"strict:{transformed.Payload}|{transformed.Tag}");
            }
        }
    }
}

internal static class TrainingSignalsAndNeurons
{
    public const string RelayType = "training.relay";
    public const string TransformType = "training.transform";
    public const string SinkType = "training.sink";
    public const string StrictSinkType = "training.strict_sink";
    public const string EchoType = "training.echo";

    public static void RegisterJsonTypes(OrleansJsonRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _ = registry.AddResolver(TrainingSignalsJsonContext.Default)
            .RegisterSignal<BrainEntrySignal>()
            .RegisterSignal<BrainTrainingSignal>()
            .RegisterSignal<BrainTransformedSignal>()
            .RegisterSignal<BrainReplySignal>();
    }

    public static void RegisterNeurons(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _ = services.AddSingleton(new NeuronFactoryRegistration(RelayType, static (_, id) => new TrainingRelayNeuron(id)));
        _ = services.AddSingleton(new NeuronFactoryRegistration(TransformType, static (_, id) => new TrainingTransformNeuron(id)));
        _ = services.AddSingleton(new NeuronFactoryRegistration(SinkType, static (_, id) => new TrainingSinkNeuron(id)));
        _ = services.AddSingleton(new NeuronFactoryRegistration(StrictSinkType, static (_, id) => new TrainingStrictSinkNeuron(id)));
        _ = services.AddSingleton(new NeuronFactoryRegistration(EchoType, static (_, id) => new TrainingEchoNeuron(id)));
    }
}
