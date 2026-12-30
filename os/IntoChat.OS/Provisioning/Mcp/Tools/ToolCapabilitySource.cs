using System.Collections.Frozen;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Contracts;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Host.Orleans;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Kernel;
using IntoChat.Mcp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Tools;

public sealed partial class ToolCapabilitySource : IRuntimeCapabilitySource
{
    internal const int MaxTools = 200;
    internal const int MaxDescription = 1000;
    internal const int MaxDiscoveryConcurrency = 8;

    private readonly IBrainObserver kernel;
    private readonly IServiceProvider? plain;
    private readonly Func<Type, NeuronId, IToolSource>? resolveSource;
    private readonly ILogger _log;

    public ToolCapabilitySource(
        IBrainObserver kernel,
        IServiceProvider? plain = null,
        ILogger<ToolCapabilitySource>? logger = null)
        : this(kernel, plain, resolveSource: null, logger) { }

    internal ToolCapabilitySource(
        IBrainObserver kernel,
        IServiceProvider? plain,
        Func<Type, NeuronId, IToolSource>? resolveSource,
        ILogger<ToolCapabilitySource>? logger = null)
    {
        this.kernel = kernel;
        this.plain = plain;
        this.resolveSource = resolveSource;
        _log = (ILogger?)logger ?? NullLogger<ToolCapabilitySource>.Instance;
    }

    private static readonly FrozenDictionary<string, Type> KnownPlainSources = new Dictionary<string, Type>(StringComparer.Ordinal)
    {
        [typeof(IToolSource).FullName!] = typeof(IToolSource),
        [typeof(IMcpToolConnection).FullName!] = typeof(IMcpToolConnection),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public async Task<IReadOnlyList<NeuronType>> Read(string brainId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        if (IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId() != brainId)
        {
            throw new UnauthorizedAccessException($"Tools are read for the caller's own brain, not '{brainId}'.");
        }
        List<NeuronType> capabilities = [];
        foreach (var source in (await kernel.Types(ct)).Where(type => type.Kind == TypeKind.Neuron))
        {
            var contract = (plain is null && resolveSource is null) ? null : ResolvePlainSource(source.Name);
            if (contract is null) { continue; }
            await CollectInstanceCapabilitiesAsync(source, contract, capabilities, ct).ConfigureAwait(false);
        }
        return capabilities;
    }

    internal static Type? ResolvePlainSource(string name)
        => KnownPlainSources.TryGetValue(name, out var type) && PlainNeuronContracts.Is(type) ? type : null;

    internal static NeuronType Capability(string key, string contract, string title, ToolDescriptor tool)
    {
        var description = tool.Description.Length <= MaxDescription ? tool.Description : tool.Description[..MaxDescription];
        return new NeuronType(
            $"tool:{key}/{tool.Name}", "tools", $"{title}: {tool.Title}", description,
            [$"Task<ToolResult> Run(\"{tool.Name}\", arguments) \u2014 call this source's Tools() for the full input schema before supplying arguments."],
            contract, key, tool.Name);
    }

    private async Task CollectInstanceCapabilitiesAsync(BrainType source, Type contract, List<NeuronType> capabilities, CancellationToken ct)
    {
        var instances = new List<BrainInstance>();
        await foreach (var instance in kernel.Instances(source.Alias, ct))
        {
            instances.Add(instance);
        }

        if (instances.Count == 0) { return; }

        var batches = new NeuronType[]?[instances.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, instances.Count),
            new ParallelOptions
            {
                MaxDegreeOfParallelism = MaxDiscoveryConcurrency,
                CancellationToken = ct,
            },
            async (index, token) =>
            {
                var instance = instances[index];
                try
                {
                    var neuronId = PlainNeuronContracts.IdOf(contract, instance.Key);
                    var tools = resolveSource is not null
                        ? resolveSource(contract, neuronId)
                        : (IToolSource)SiloNeurons.Get(plain!, contract, neuronId);
                    var set = await tools.Tools(token).WaitAsync(token);
                    batches[index] = [.. set.Tools.Take(MaxTools).Select(tool => Capability(instance.Key, source.Name, set.Title, tool))];
                }
                catch (Exception error) when (error is not OperationCanceledException || !token.IsCancellationRequested)
                {
                    WarnSkippingFailingSource(_log, error);
                }
            }).ConfigureAwait(false);

        foreach (var batch in batches)
        {
            if (batch is not null) { capabilities.AddRange(batch); }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipping failing tool capability source.")]
    private static partial void WarnSkippingFailingSource(ILogger logger, Exception exception);
}
