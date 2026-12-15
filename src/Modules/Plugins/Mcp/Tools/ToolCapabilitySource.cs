using System.Collections.Frozen;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Contracts;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.Google.Gmail;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Microsoft.Playwright;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Tools;

// A brain's tools as capabilities: every existing instance of a kernel neuron type that is a tool
// source, asked for its live tools, each one bound to its source's key and called as Run(tool, arguments).
// Lists are clipped so one misbehaving source cannot flood search.
public sealed partial class ToolCapabilitySource(
    IBrainObserver kernel,
    IServiceProvider? plain = null,
    ILogger<ToolCapabilitySource>? logger = null) : IRuntimeCapabilitySource
{
    internal const int MaxTools = 200;
    internal const int MaxDescription = 1000;

    private readonly ILogger _log = (ILogger?)logger ?? NullLogger<ToolCapabilitySource>.Instance;

    // A source is a plain contract deriving IToolSource (06-06d), listed by the kernel's instance directory and reached through
    // the plain-neuron seam. Static registry keeps lookup AOT-safe without Assembly.GetType reflection.
    private static readonly FrozenDictionary<string, Type> KnownPlainSources = new Dictionary<string, Type>(StringComparer.Ordinal)
    {
        [typeof(IToolSource).FullName!] = typeof(IToolSource),
        [typeof(IMcpToolConnection).FullName!] = typeof(IMcpToolConnection),
        [typeof(IGmail).FullName!] = typeof(IGmail),
        [typeof(IPageTools).FullName!] = typeof(IPageTools),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public async Task<IReadOnlyList<NeuronType>> Read(string brainId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        if (BrainScope.CurrentId() != brainId) { throw new UnauthorizedAccessException($"Tools are read for the caller's own brain, not '{brainId}'."); }
        List<NeuronType> capabilities = [];
        foreach (var source in (await kernel.Types(ct)).Where(type => type.Kind == DigitalBrain.Kernel.TypeKind.Neuron))
        {
            var contract = plain is null ? null : ResolvePlainSource(source.Name);
            if (contract is null) { continue; }
            await foreach (var instance in kernel.Instances(source.Alias, ct))
            {
                ToolSet set;
                // One source that cannot answer drops out of search; the others stay.
                try
                {
                    var tools = (IToolSource)SiloNeurons.Get(plain!, contract, instance.Key);
                    set = await tools.Tools(ct).WaitAsync(ct);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    Warn_Skipping_failing_tool_capability_sou(_log, error);
                    continue;
                }
                capabilities.AddRange(set.Tools.Take(MaxTools).Select(tool => Capability(instance.Key, source.Name, set.Title, tool)));
            }
        }
        return capabilities;
    }

    // The plain contract of that name when it is a registered tool source, else null.
    internal static Type? ResolvePlainSource(string name)
        => KnownPlainSources.TryGetValue(name, out var type) && PlainNeuronContracts.Is(type) ? type : null;

    internal static NeuronType Capability(string key, string contract, string title, ToolDescriptor tool)
    {
        var description = tool.Description.Length <= MaxDescription ? tool.Description : tool.Description[..MaxDescription];
        return new NeuronType(
            $"tool:{key}/{tool.Name}", "tools", $"{title}: {tool.Title}", description,
            [$"Task<ToolResult> Run(\"{tool.Name}\", arguments) — call this source's Tools() for the full input schema before supplying arguments."],
            contract, key, tool.Name);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipping failing tool capability source.")]
    private static partial void Warn_Skipping_failing_tool_capability_sou(ILogger logger, Exception exception);
}
