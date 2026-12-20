using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.ComponentModel;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Web;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal static class AgentTools
{
    public const string SearchName = NeuronSurfaceTools.SearchName;

    private readonly record struct CoreToolKey(string Contract, string Method);
    private static readonly ConcurrentDictionary<Type, (ToolSchema Schema, bool IsCore)[]> CompiledContractSchemas = new();

    private static readonly FrozenSet<string> MemoryScopedContracts = new[]
    {
        typeof(IBrainMemory).FullName!,
        typeof(IMemory).FullName!,
        typeof(ISessionJournal).FullName!,
        typeof(IWorkingMemory).FullName!,
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<CoreToolKey> CoreToolMethods = new CoreToolKey[]
    {
        new(typeof(IBrainMemory).FullName!, nameof(IBrainMemory.SearchMemory)),
        new(typeof(IBrainMemory).FullName!, nameof(IBrainMemory.ReadMemoryDetail)),
        new(typeof(IBrainMemory).FullName!, nameof(IBrainMemory.RememberFactOrRule)),
        new(typeof(IBrainMemory).FullName!, nameof(IBrainMemory.PersonBrief)),
        new(typeof(IPersonalMemory).FullName!, nameof(IPersonalMemory.Search)),
        new(typeof(IPersonalMemory).FullName!, nameof(IPersonalMemory.PersonBrief)),
        new(typeof(IWebRead).FullName!, nameof(IWebRead.Read)),
        new(typeof(IWebSearch).FullName!, nameof(IWebSearch.Search)),
        new(typeof(ISkill).FullName!, nameof(ISkill.Read)),
        new(typeof(IFocus).FullName!, nameof(IFocus.Point)),
        new(typeof(ITasks).FullName!, nameof(ITasks.List)),
        new(typeof(ITasks).FullName!, nameof(ITasks.Create)),
        new(typeof(IInoWorkbench).FullName!, nameof(IInoWorkbench.DelegateMission)),
    }.ToFrozenSet();

    public static IReadOnlyList<AIFunction> Meta(EdgeAuthority? edge, NeuronSurface surface, string conversation) =>
    [
        AIFunctionFactory.Create(
            ([Description("What you want to do.")] string query, CancellationToken ct) =>
                Marked(edge, conversation, async () => await surface.Search(query, ct).ConfigureAwait(false)),
            NeuronSurfaceTools.SearchName,
            NeuronSurfaceTools.SearchDescription),
        AIFunctionFactory.Create(
            ([Description("Optional full contract type name to list one type only.")] string? contract = null, CancellationToken ct = default) =>
                Marked(edge, conversation, async () => await surface.List(contract, ct).ConfigureAwait(false)),
            NeuronSurfaceTools.ListName,
            NeuronSurfaceTools.ListDescription),
        AIFunctionFactory.Create(
            (
                [Description("Full contract type name or alias from neurons_list.")] string contract,
                [Description("Target neuron key (e.g. '{brain}/main', '{brain}/apps/markdraw').")] string key,
                [Description("Method name on the contract.")] string method,
                [Description("JSON object of named arguments omitting CancellationToken (defaults to '{}').")] string arguments = "{}",
                CancellationToken ct = default) =>
                Marked(edge, conversation, async () => (object?)await surface.Call(contract, key, method, string.IsNullOrWhiteSpace(arguments) ? "{}" : arguments, ct).ConfigureAwait(false) ?? new { ok = true }),
            NeuronSurfaceTools.CallName,
            NeuronSurfaceTools.CallDescription),
        AIFunctionFactory.Create(
            () => Marked(edge, conversation, () => Task.FromResult<object>(Describe(edge?.Current))),
            NeuronSurfaceTools.ContextName,
            NeuronSurfaceTools.ContextDescription),
    ];

    internal static Caller? AgentCaller(EdgeAuthority? edge, string conversation)
    {
        var stamped = edge?.Current;
        return stamped?.For is { } person ? edge!.Agent(person, stamped.Brain, conversation) : null;
    }

    public static IReadOnlyList<ContractTool> For(EdgeAuthority? edge, NeuronSurface surface, IReadOnlyList<Type> contracts, string conversation, string? memoryScopeKey = null)
    {
        var caller = AgentCaller(edge, conversation);
        if (caller is null)
        {
            return [];
        }

        var tools = new List<ContractTool>();
        foreach (var contract in contracts)
        {
            var compiled = CompiledContractSchemas.GetOrAdd(contract, CompileContractSchemas);
            foreach (var (schema, isCore) in compiled)
            {
                tools.Add(new ContractTool(Scoped(schema, memoryScopeKey), edge, surface, conversation, isCore));
            }
        }

        return tools;
    }

    private static (ToolSchema Schema, bool IsCore)[] CompileContractSchemas(Type contract)
    {
        if (NeuronContractDiscovery.IsAuthorityOrInternal(contract))
        {
            return [];
        }

        var callableMethods = NeuronContractDiscovery.Describe(contract).Methods.Select(static m => m.Name).ToHashSet(StringComparer.Ordinal);
        return [.. ToolSchemas.Of(contract)
            .Where(s => callableMethods.Contains(s.Method))
            .Select(static s => (s, IsCoreTool(s.Contract, s.Method)))];
    }

    internal static ToolSchema Scoped(ToolSchema schema, string? memoryScopeKey)
        => memoryScopeKey is not null
            && schema.DefaultKey is not null
            && Memory.MemoryScope.TryParseKey(memoryScopeKey, out var scope)
            && scope.IsAgentAssignable
            && MemoryScopedContracts.Contains(schema.Contract)
                ? schema with { DefaultKey = memoryScopeKey }
                : schema;

    public static IReadOnlyList<OperationTool> AllInstalledOperations(
        EdgeAuthority? edge,
        INeuronProxies proxies,
        string conversation,
        ILogger? logger = null)
        => AllInstalledOperations(edge, proxies, conversation, ComponentManifests.All, logger);

    internal static IReadOnlyList<OperationTool> AllInstalledOperations(
        EdgeAuthority? edge,
        INeuronProxies proxies,
        string conversation,
        IEnumerable<ComponentManifest> manifests,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(proxies);
        ArgumentNullException.ThrowIfNull(manifests);
        return CollectOperationTools(edge, proxies, conversation, manifests, allowedApps: null, logger);
    }

    public static IReadOnlyList<OperationTool> Operations(
        EdgeAuthority? edge,
        INeuronProxies proxies,
        string conversation,
        IReadOnlyList<string> appIds,
        ILogger? logger = null)
        => Operations(edge, proxies, conversation, appIds, ComponentManifests.All, logger);

    internal static IReadOnlyList<OperationTool> Operations(
        EdgeAuthority? edge,
        INeuronProxies proxies,
        string conversation,
        IReadOnlyList<string> appIds,
        IEnumerable<ComponentManifest> manifests,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(proxies);
        ArgumentNullException.ThrowIfNull(appIds);
        ArgumentNullException.ThrowIfNull(manifests);
        var allowed = BuildAllowedAppSet(appIds);
        return allowed.Count == 0 ? [] : CollectOperationTools(edge, proxies, conversation, manifests, allowed, logger);
    }

    internal static async Task<object> Marked(EdgeAuthority? edge, string conversation, Func<Task<object>> action)
    {
        var caller = edge?.Current ?? throw new UnauthorizedAccessException("An agent tool call needs the stamped caller of its turn.");
        var person = caller.For ?? throw new UnauthorizedAccessException("An agent acts only for a person.");
        using var asAgent = edge.Enter(edge.Agent(person, caller.Brain, conversation));
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (Exception error) when (error is ArgumentException or KeyNotFoundException or UnauthorizedAccessException or InvalidOperationException or RuleViolationException)
        {
            return new { isError = true, message = error.Message };
        }
    }

    private static bool IsCoreTool(string contract, string methodName)
        => CoreToolMethods.Contains(new CoreToolKey(contract, methodName));

    private static HashSet<string> BuildAllowedAppSet(IReadOnlyList<string> appIds)
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in appIds)
        {
            var normalized = ToolPolicy.NormalizeAppId(raw);
            if (normalized.Length > 0)
            {
                allowed.Add(normalized);
            }
        }

        return allowed;
    }

    private static IReadOnlyList<OperationTool> CollectOperationTools(
        EdgeAuthority? edge,
        INeuronProxies proxies,
        string conversation,
        IEnumerable<ComponentManifest> manifests,
        HashSet<string>? allowedApps,
        ILogger? logger)
    {
        var tools = new List<OperationTool>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var manifest in manifests.OrderBy(static m => m.Id.Value, StringComparer.Ordinal))
        {
            if (!manifest.Id.Value.StartsWith("app.", StringComparison.Ordinal) || manifest.Operations.Length == 0)
            {
                continue;
            }

            if (allowedApps is not null && !allowedApps.Contains(manifest.Id.Value["app.".Length..]))
            {
                continue;
            }

            foreach (var op in manifest.Operations)
            {
                var tool = new OperationTool(manifest.Id, op, manifest.Face?.Title, edge, proxies, conversation, logger);
                if (seenNames.Add(tool.Name))
                {
                    tools.Add(tool);
                }
            }
        }

        return tools;
    }

    private static object Describe(Caller? caller) => new
    {
        actor = caller?.Actor.GetType().Name,
        actsFor = CallerRules.ActsFor(caller),
        brain = caller?.Brain.Value,
        conversation = caller?.Conversation,
    };
}
