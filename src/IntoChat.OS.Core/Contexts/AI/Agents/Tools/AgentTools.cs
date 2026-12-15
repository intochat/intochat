using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reflection;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.AI.Memory;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

// The model's actions: meta discovery tools (neurons_search, neurons_list, neurons_context) plus one typed
// ContractTool per callable method of every contract the stamped caller may call. Each call runs as the agent for the person.
internal static class AgentTools
{
    public const string SearchName = NeuronSurfaceTools.SearchName;

    private static readonly ConcurrentDictionary<string, bool> MemoryScopedContracts = new(StringComparer.Ordinal);

    private readonly record struct CoreToolKey(string Contract, string Method);

    private static readonly ConcurrentDictionary<CoreToolKey, bool> CoreToolMethods = new();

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

    // The caller a tool acts as: the stamped caller's person acting as the agent for this conversation. It is never the raw
    // edge person, so person-only and internal contract operations never enter the agent's tool surface.
    internal static Caller? AgentCaller(EdgeAuthority? edge, string conversation)
    {
        var stamped = edge?.Current;
        return stamped?.For is { } person ? edge!.Agent(person, stamped.Brain, conversation) : null;
    }

    // An agent with its own memory scope reads and writes memory there: its memory tools are keyed to that scope, never chosen by the model.
    // Methods the caller may not call (for example [Internal] orchestration methods) are not offered as tools.
    public static IReadOnlyList<ContractTool> For(EdgeAuthority? edge, NeuronSurface surface, IReadOnlyList<Type> contracts, string conversation, string? memoryScopeKey = null)
    {
        var caller = AgentCaller(edge, conversation);
        var tools = new List<ContractTool>();
        foreach (var contract in contracts)
        {
            // Authority contracts (secrets, confirmations, identity, internal) are never offered as agent tools: the same
            // metadata-based helper the sandbox discovery uses decides.
            if (IntoChat.OS.Host.Surface.NeuronContractDiscovery.IsAuthorityOrInternal(contract))
            {
                continue;
            }

            foreach (var schema in ToolSchemas.Of(contract))
            {
                if (!IsCallable(caller, contract, schema.Method))
                {
                    continue;
                }

                tools.Add(new ContractTool(Scoped(schema, memoryScopeKey), edge, surface, conversation, IsCoreTool(contract, schema.Method)));
            }
        }
        return tools;
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron contract interfaces and methods are preserved at compile time by AotPreservationGenerator.")]
    private static bool IsCoreTool(Type contract, string methodName)
        => CoreToolMethods.GetOrAdd(new CoreToolKey(contract.FullName ?? contract.Name, methodName), key => contract
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Any(method => !method.IsSpecialName
                && string.Equals(method.Name, key.Method, StringComparison.Ordinal)
                && method.IsDefined(typeof(CoreToolAttribute), inherit: false)));

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron contract interfaces and methods are preserved at compile time by AotPreservationGenerator.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Neuron contract aliases are preserved at compile time by AotPreservationGenerator.")]
    private static bool IsCallable(Caller? caller, Type contract, string methodName)
    {
        if (caller is null)
        {
            return false;
        }

        var alias = contract.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias
            ?? contract.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type;
        var type = string.IsNullOrWhiteSpace(alias) || alias.Contains('/', StringComparison.Ordinal) ? contract.Name : alias;
        var target = new NeuronId(caller.Brain, type, "tool");
        var overloads = contract.GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Where(method => !method.IsSpecialName && string.Equals(method.Name, methodName, StringComparison.Ordinal))
            .ToArray();
        return overloads.Length > 0 && overloads.All(method => AccessQuery.CanCall(caller, target, contract, method));
    }

    internal static ToolSchema Scoped(ToolSchema schema, string? memoryScopeKey)
        => memoryScopeKey is not null
            && schema.DefaultKey is not null
            && IntoChat.OS.Modules.AI.Memory.MemoryScope.TryParseKey(memoryScopeKey, out var scope)
            && scope.IsAgentAssignable
            && IsMemoryScoped(schema.Contract)
                ? schema with { DefaultKey = memoryScopeKey }
                : schema;

    // The contracts whose operation keys follow the agent's assigned memory scope are marked [MemoryScoped] on the interface.
    private static bool IsMemoryScoped(string contractFullName)
        => MemoryScopedContracts.GetOrAdd(contractFullName, static name
            => LoadedContracts.TryFind(name) is { } contract && contract.IsDefined(typeof(MemoryScopedAttribute), inherit: false));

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

        var tools = new List<OperationTool>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var manifest in manifests.OrderBy(static m => m.Id.Value, StringComparer.Ordinal))
        {
            if (!manifest.Id.Value.StartsWith("app.", StringComparison.Ordinal) || manifest.Operations.Length == 0)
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

        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in appIds)
        {
            var normalized = ToolPolicy.NormalizeAppId(raw);
            if (normalized.Length > 0)
            {
                allowed.Add(normalized);
            }
        }

        if (allowed.Count == 0)
        {
            return [];
        }

        var tools = new List<OperationTool>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var manifest in manifests.OrderBy(static m => m.Id.Value, StringComparer.Ordinal))
        {
            if (!manifest.Id.Value.StartsWith("app.", StringComparison.Ordinal) || manifest.Operations.Length == 0)
            {
                continue;
            }

            var appId = manifest.Id.Value["app.".Length..];
            if (!allowed.Contains(appId))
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

    // What the model may know about whom it acts as: never a stamp it could replay.
    private static object Describe(Caller? caller) => new
    {
        actor = caller?.Actor.GetType().Name,
        actsFor = CallerRules.ActsFor(caller),
        brain = caller?.Brain.Value,
        conversation = caller?.Conversation,
    };

    // The model acts as the agent for the person the turn runs for: a grant-checked caller of its own, whose denials come back to
    // it as error results. A turn with no person behind it has no agent to act as and is refused.
    internal static async Task<object> Marked(EdgeAuthority? edge, string conversation, Func<Task<object>> action)
    {
        var caller = edge?.Current ?? throw new UnauthorizedAccessException("An agent tool call needs the stamped caller of its turn.");
        var person = caller.For ?? throw new UnauthorizedAccessException("An agent acts only for a person.");
        using var asAgent = edge.Enter(edge.Agent(person, caller.Brain, conversation));
        try { return await action().ConfigureAwait(false); }
        catch (Exception error) when (error is ArgumentException or KeyNotFoundException or UnauthorizedAccessException or InvalidOperationException or DigitalBrain.Rules.RuleViolationException)
        { return new { isError = true, message = error.Message }; }
    }
}
