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

public sealed partial class ToolCapabilitySource(
    IBrainObserver kernel,
    IServiceProvider? plain = null,
    ILogger<ToolCapabilitySource>? logger = null) : IRuntimeCapabilitySource
{
    internal const int MaxTools = 200;
    internal const int MaxDescription = 1000;
    internal const int MaxConcurrency = 8;

    private readonly ILogger _log = (ILogger?)logger ?? NullLogger<ToolCapabilitySource>.Instance;
    private readonly Func<Type, NeuronId, IToolSource>? _resolveSource;

    internal ToolCapabilitySource(
        IBrainObserver kernel,
        Func<Type, NeuronId, IToolSource> resolveSource,
        ILogger<ToolCapabilitySource>? logger = null)
        : this(kernel, plain: null, logger: logger)
    {
        _resolveSource = resolveSource;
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

        List<(BrainType Source, Type Contract)> eligible = [];
        foreach (var source in (await kernel.Types(ct).ConfigureAwait(false)).Where(static type => type.Kind == TypeKind.Neuron))
        {
            var contract = plain is null && _resolveSource is null ? null : ResolvePlainSource(source.Name);
            if (contract is null) { continue; }
            eligible.Add((source, contract));
        }

        if (eligible.Count == 0)
        {
            return [];
        }

        using var gate = new SemaphoreSlim(MaxConcurrency, MaxConcurrency);

        var instanceTasks = new Task<List<BrainInstance>>[eligible.Count];
        for (var i = 0; i < eligible.Count; i++)
        {
            var source = eligible[i].Source;
            instanceTasks[i] = ListContractInstancesAsync(source.Alias, gate, ct);
        }

        var instancesByContract = await Task.WhenAll(instanceTasks).ConfigureAwait(false);

        List<(BrainType Source, Type Contract, BrainInstance Instance)> targets = [];
        for (var i = 0; i < eligible.Count; i++)
        {
            var (source, contract) = eligible[i];
            foreach (var instance in instancesByContract[i])
            {
                targets.Add((source, contract, instance));
            }
        }

        if (targets.Count == 0)
        {
            return [];
        }

        var toolTasks = new Task<ToolSet?>[targets.Count];
        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            toolTasks[i] = ReadInstanceToolsAsync(target.Contract, target.Instance.Key, gate, ct);
        }

        var toolSets = await Task.WhenAll(toolTasks).ConfigureAwait(false);

        List<NeuronType> capabilities = [];
        for (var i = 0; i < targets.Count; i++)
        {
            if (toolSets[i] is not { } set)
            {
                continue;
            }

            var target = targets[i];
            capabilities.AddRange(set.Tools.Take(MaxTools).Select(tool => Capability(target.Instance.Key, target.Source.Name, set.Title, tool)));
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

    private async Task<List<BrainInstance>> ListContractInstancesAsync(string alias, SemaphoreSlim gate, CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            List<BrainInstance> instances = [];
            await foreach (var instance in kernel.Instances(alias, ct).ConfigureAwait(false))
            {
                instances.Add(instance);
            }

            return instances;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<ToolSet?> ReadInstanceToolsAsync(Type contract, string key, SemaphoreSlim gate, CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var id = PlainNeuronContracts.IdOf(contract, key);
            var tools = _resolveSource is not null
                ? _resolveSource(contract, id)
                : (IToolSource)SiloNeurons.Get(plain!, contract, id);
            return await tools.Tools(ct).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            WarnSkippingFailingSource(_log, error);
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipping failing tool capability source.")]
    private static partial void WarnSkippingFailingSource(ILogger logger, Exception exception);
}
