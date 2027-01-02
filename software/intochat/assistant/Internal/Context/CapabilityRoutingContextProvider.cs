using System.Text;
using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Capabilities;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Software.Assistant.Internal.Capabilities;
using IntoChat.Software.Assistant.Internal.Tools;
using IntoChat.Telemetry;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Assistant.Internal.Context;

/// <summary>
/// Plane-C MAF <see cref="AIContextProvider"/> backed by hybrid vector + lexical search
/// (<see cref="CapabilityIndex"/>). Materializes ONLY matched typed tools above threshold
/// (zero <c>Count &lt;= 12</c> bypass and zero hardcoded <c>DiscoveryOnly</c> lists).
/// </summary>
internal sealed class CapabilityRoutingContextProvider(
    CompositeEmbeddingGenerator embedder,
    BrainId brain,
    AgentTurnAuthority authority,
    IGrainSignalSink? signalSink,
    IEnumerable<ISoftwareToolContributor> contributors,
    NeuronId? conversationSink = null,
    ISoftwareMcpToolProvider? mcpToolProvider = null,
    ILocalFolderLeaseBroker? leaseBroker = null,
    AiEnterprisePolicy? enterprisePolicy = null,
    IReadOnlyList<AITool>? additionalTools = null,
    string? turnPrompt = null,
    INeuronProxies? neuronProxies = null,
    IFastCdcInformationStore? casStore = null,
    IStorageMounts? storageMounts = null,
    TimeProvider? clock = null) : AIContextProvider
{
    public const int MaxSelectedTools = 12;
    public const float MinSimilarityThreshold = 0.25f;
    public const int EstimatedTokensPerToolSchema = 165;
    public const string StateKey = "intochat.context.capability-routing";
    public const string DiscoveredToolsStateKey = "intochat.capability.discovered-tools";
    public const string TurnPromptStateKey = "intochat.capability.turn-prompt";

    private static readonly string[] s_stateKeys = [DiscoveredToolsStateKey, TurnPromptStateKey, StateKey];

    private readonly AsyncLocal<AgentSession?> _activeSession = new();
    private Dictionary<string, AITool>? _toolCatalog;

    public override IReadOnlyList<string> StateKeys => s_stateKeys;

    public static void BindTurnContext(AgentSession session, string? prompt)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!string.IsNullOrWhiteSpace(prompt))
        {
            session.StateBag.SetValue(TurnPromptStateKey, prompt, AgentAbstractionsJsonUtilities.DefaultOptions);
        }
    }

    protected override async ValueTask<AIContext> ProvideAIContextAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
    {
        if (!authority.IsOwnerTrusted)
        {
            return new AIContext();
        }

        _activeSession.Value = context.Session;
        var discoveredToolNames = ReadDiscoveredToolNames(context.Session);

        string? boundPrompt = null;
        if (context.Session is not null)
        {
            _ = context.Session.StateBag.TryGetValue(TurnPromptStateKey, out boundPrompt, AgentAbstractionsJsonUtilities.DefaultOptions);
        }

        var query = context.AIContext?.Messages?.LastOrDefault(static m => m.Role == ChatRole.User)?.Text ?? boundPrompt ?? turnPrompt;
        var selected = await SelectToolsForQueryAsync(query, cancellationToken, discoveredToolNames);
        var custodyInstructions = await BuildFilesystemCustodyInstructionsAsync(cancellationToken);
        return new AIContext
        {
            Instructions = custodyInstructions,
            Tools = selected,
        };
    }

    private static HashSet<string> ReadDiscoveredToolNames(AgentSession? session)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (session is not null
            && session.StateBag.TryGetValue<List<string>>(
                DiscoveredToolsStateKey,
                out var persisted,
                AgentAbstractionsJsonUtilities.DefaultOptions)
            && persisted is { Count: > 0 })
        {
            foreach (var name in persisted)
            {
                if (!string.IsNullOrWhiteSpace(name))
                {
                    result.Add(name);
                }
            }
        }

        return result;
    }

    private async Task<string?> BuildFilesystemCustodyInstructionsAsync(CancellationToken ct)
    {
        if (leaseBroker is null)
        {
            return null;
        }

        try
        {
            var scope = await leaseBroker.GetScopeAsync(brain, ct);
            var roots = await leaseBroker.ListRootsAsync(brain, ct);
            if (scope == LocalAccessScope.FullLocal)
            {
                var drives = roots.Length > 0 ? string.Join(", ", roots) : "all ready local drives";
                return $"Local filesystem custody: Full Local PC Access ({drives}). HardDenyList always blocks ~/.intochat, secrets, and credential stores.";
            }

            var allowed = roots.Length > 0 ? string.Join(", ", roots) : "none";
            return $"Local filesystem custody: Selected Folders Only. Allowed folders: [{allowed}]. If the owner asks to access a file or folder outside these paths, call 'request_folder_access' to ask the owner's confirmation before accessing it.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    internal async Task<IList<AITool>> SelectToolsForQueryAsync(
        string? query,
        CancellationToken ct = default,
        IReadOnlySet<string>? discoveredToolNames = null)
    {
        var catalog = await BuildCatalogAsync(ct);
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var descriptors = BuildDescriptors(catalog);
        var hits = await CapabilityIndex.ScoreInMemoryAsync(
            descriptors,
            query,
            embedder,
            queryEmbedding: null,
            top: MaxSelectedTools - 1,
            minScore: MinSimilarityThreshold,
            ct: ct);

        var selected = new List<AITool>(MaxSelectedTools);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var discoveredSet = discoveredToolNames ?? ReadDiscoveredToolNames(_activeSession.Value);

        foreach (var discovered in discoveredSet)
        {
            if (selected.Count >= MaxSelectedTools - 1)
            {
                break;
            }

            if (catalog.TryGetValue(discovered, out var tool) && seen.Add(tool.Name))
            {
                selected.Add(tool);
            }
        }

        foreach (var hit in hits)
        {
            if (selected.Count >= MaxSelectedTools - 1)
            {
                break;
            }

            if (catalog.TryGetValue(hit.Capability.Id, out var tool) && seen.Add(tool.Name))
            {
                selected.Add(tool);
            }
        }

        // Only attach search_capabilities when at least one capability matched (keeps pure greetings at 0 tools!).
        if (selected.Count > 0 && catalog.TryGetValue("search_capabilities", out var searchTool) && seen.Add(searchTool.Name))
        {
            selected.Add(searchTool);
        }

        var dropped = Math.Max(0, catalog.Count - selected.Count);
        if (dropped > 0)
        {
            IntoChatTelemetry.AiToolBeltTokensSaved.Add(dropped * EstimatedTokensPerToolSchema);
        }

        return selected;
    }

    private async Task<Dictionary<string, AITool>> BuildCatalogAsync(CancellationToken ct)
    {
        if (_toolCatalog is not null)
        {
            return _toolCatalog;
        }

        var map = new Dictionary<string, AITool>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(AITool tool)
        {
            if (enterprisePolicy is { IsActive: true } && !enterprisePolicy.IsCommandAllowed(tool.Name))
            {
                return;
            }

            map.TryAdd(tool.Name, tool);
        }

        TryAdd(new WindowOpenAIFunction(brain, signalSink, conversationSink, leaseBroker));
        if (leaseBroker is not null)
        {
            TryAdd(DigitalBrainToolFunctions.CreateRequestFolderAccess(brain, leaseBroker));
        }
        TryAdd(new SearchCapabilitiesAIFunction(this));

        if (neuronProxies is not null)
        {
            TryAdd(DigitalBrainToolFunctions.CreateModelsActive(neuronProxies, brain));
            TryAdd(DigitalBrainToolFunctions.CreateGenerateImage(neuronProxies, brain, casStore, storageMounts, clock));
            TryAdd(DigitalBrainToolFunctions.CreateSettingsUpdate(neuronProxies, brain));
            TryAdd(DigitalBrainToolFunctions.CreateOrchestrationActive(neuronProxies, brain));
            TryAdd(DigitalBrainToolFunctions.CreateOrchestrationSteer(neuronProxies, brain));
            TryAdd(DigitalBrainToolFunctions.CreateOrchestrationSpawn(neuronProxies, brain, conversationSink?.Key));
            TryAdd(DigitalBrainToolFunctions.CreateModelTransfersList(neuronProxies, brain));
            TryAdd(DigitalBrainToolFunctions.CreateModelTransferControl(neuronProxies, brain));
            TryAdd(DigitalBrainToolFunctions.CreateNotificationsList(neuronProxies, brain));
            TryAdd(DigitalBrainToolFunctions.CreateAgentList(neuronProxies, brain));
            TryAdd(DigitalBrainToolFunctions.CreateAgentCreate(neuronProxies, brain));
            TryAdd(DigitalBrainToolFunctions.CreateAgentDelegate(neuronProxies, brain, conversationSink?.Key));
        }

        foreach (var contributor in contributors)
        {
            foreach (var desc in contributor.DescribeTools())
            {
                TryAdd(new ContributedSoftwareAIFunction(brain, contributor, desc));
            }
        }

        if (mcpToolProvider is not null)
        {
            var discovered = await McpToolDiscovery.ListToolsBoundedAsync(mcpToolProvider, ct: ct);
            foreach (var (softwareId, mcpTools, _) in discovered)
            {
                if (mcpTools is null)
                {
                    continue;
                }

                foreach (var toolInfo in mcpTools)
                {
                    var fn = new RedactingTelemetryAIFunction(new McpSoftwareAIFunction(mcpToolProvider, softwareId, toolInfo), brain);
                    TryAdd(fn);
                }
            }
        }

        if (additionalTools is not null)
        {
            foreach (var extra in additionalTools)
            {
                TryAdd(extra);
            }
        }

        _toolCatalog = map;
        return map;
    }

    private static List<CapabilityDescriptor> BuildDescriptors(Dictionary<string, AITool> catalog)
    {
        var builtIns = CapabilityIndex.GetBuiltInDescriptors().ToDictionary(static c => c.Id, StringComparer.OrdinalIgnoreCase);
        var list = new List<CapabilityDescriptor>(catalog.Count);
        foreach (var tool in catalog.Values)
        {
            if (string.Equals(tool.Name, "search_capabilities", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (builtIns.TryGetValue(tool.Name, out var known))
            {
                list.Add(known);
            }
            else
            {
                list.Add(new CapabilityDescriptor(
                    Id: tool.Name,
                    Kind: CapabilityKind.Tool,
                    DisplayName: tool.Name,
                    Description: tool.Description,
                    Capabilities: tool.Name.Split(['_', '-', '.'], StringSplitOptions.RemoveEmptyEntries),
                    RoutingExamples: []));
            }
        }

        return list;
    }

    private async Task<string> SearchCapabilitiesAsync(string query, CancellationToken ct)
    {
        var catalog = await BuildCatalogAsync(ct);
        var descriptors = BuildDescriptors(catalog);
        var hits = await CapabilityIndex.ScoreInMemoryAsync(descriptors, query, embedder, top: 6, minScore: 0.20f, ct: ct);
        if (_activeSession.Value is { } session && hits.Length > 0)
        {
            var discovered = ReadDiscoveredToolNames(session);
            foreach (var hit in hits)
            {
                discovered.Add(hit.Capability.Id);
            }

            session.StateBag.SetValue(
                DiscoveredToolsStateKey,
                new List<string>(discovered),
                AgentAbstractionsJsonUtilities.DefaultOptions);
        }

        return hits.Length == 0
            ? "No matching capabilities found."
            : string.Join("\n", hits.Select(static h => $"- {h.Capability.Id}: {h.Capability.Description}"));
    }

    private sealed class SearchCapabilitiesAIFunction(CapabilityRoutingContextProvider owner) : AIFunction
    {
        private static readonly JsonElement Schema = JsonDocument.Parse(
            """
            {
              "type": "object",
              "properties": {
                "query": {
                  "type": "string",
                  "description": "Capability or app action to search for."
                }
              },
              "required": ["query"]
            }
            """).RootElement.Clone();

        public override string Name => "search_capabilities";
        public override string Description => "Search IntoChat apps, specialists, and actions when you need a capability not currently loaded.";
        public override JsonElement JsonSchema => Schema;

        protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
        {
            var query = arguments.TryGetValue("query", out var q) ? q?.ToString()?.Trim() : null;
            return string.IsNullOrWhiteSpace(query)
                ? "Missing required parameter 'query'."
                : await owner.SearchCapabilitiesAsync(query, cancellationToken);
        }
    }

    private sealed class WindowOpenAIFunction(
        BrainId brain,
        IGrainSignalSink? signalSink,
        NeuronId? conversationSink,
        ILocalFolderLeaseBroker? leaseBroker) : AIFunction
    {
        private static readonly JsonElement Schema = JsonDocument.Parse(
            """
            {
              "type": "object",
              "properties": {
                "appId": { "type": "string", "description": "IntoChat app ID (e.g. gridcraft, figcraft, settings, files, notes, tasks)." },
                "documentPath": { "type": "string", "description": "Optional local file path to open in the associated app." }
              }
            }
            """).RootElement.Clone();

        public override string Name => "window_open";
        public override string Description => "Open a native IntoChat application window or open a local file (such as .xlsx in GridCraft or .figcraft in FigCraft).";
        public override JsonElement JsonSchema => Schema;

        protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
        {
            var appId = arguments.TryGetValue("appId", out var a) ? a?.ToString()?.Trim() : null;
            var docPath = arguments.TryGetValue("documentPath", out var d) ? d?.ToString()?.Trim()
                : arguments.TryGetValue("path", out var p) ? p?.ToString()?.Trim()
                : null;

            FileAssociation? assoc = null;
            if (string.IsNullOrWhiteSpace(appId) && !string.IsNullOrWhiteSpace(docPath))
            {
                assoc = FileAssociationCatalog.Resolve(docPath);
                appId = assoc.AppId;
            }

            if (string.IsNullOrWhiteSpace(appId))
            {
                return "Missing required parameter 'appId' or 'documentPath'.";
            }

            assoc ??= !string.IsNullOrWhiteSpace(docPath) ? FileAssociationCatalog.Resolve(docPath) : null;
            string? needsLeaseFolder = null;
            if (!string.IsNullOrWhiteSpace(docPath) && Path.IsPathRooted(docPath))
            {
                if (!File.Exists(docPath))
                {
                    return $$"""{"kind":"window_open_error","error":"file_not_found","path":"{{docPath}}"}""";
                }

                if (leaseBroker is not null)
                {
                    try { _ = await leaseBroker.AuthorizePathAsync(brain, null, docPath, writeAccess: false, cancellationToken); }
                    catch (ConfinementDenied) { needsLeaseFolder = Path.GetDirectoryName(Path.GetFullPath(docPath)) ?? docPath; }
                }
            }

            var signal = new WindowOpenRequested(appId, docPath, PopOut: true);
            if (signalSink is not null)
            {
                await signalSink.PublishAsync(new NeuronId(brain, IAiAsk.TypeName, ChatDefaults.DefaultAgentId), signal, ephemeral: true, cancellationToken);
                if (conversationSink is { } convTarget)
                {
                    await signalSink.PublishAsync(convTarget, signal, ephemeral: true, cancellationToken);
                }
            }

            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                writer.WriteString("kind", needsLeaseFolder is not null ? "window_open_needs_lease" : "window_open");
                writer.WriteString("appId", appId);
                if (!string.IsNullOrWhiteSpace(docPath))
                {
                    writer.WriteString("documentPath", docPath);
                    writer.WriteString("path", docPath);
                    writer.WriteString("fileName", Path.GetFileName(docPath));
                }

                if (needsLeaseFolder is not null)
                {
                    writer.WriteString("folder", needsLeaseFolder);
                }

                if (assoc is not null)
                {
                    writer.WriteString("brandAsset", assoc.IconAsset);
                }

                writer.WriteEndObject();
            }

            return Encoding.UTF8.GetString(ms.ToArray());
        }
    }

    private sealed class ContributedSoftwareAIFunction(
        BrainId brain,
        ISoftwareToolContributor contributor,
        SoftwareToolDescriptor descriptor) : AIFunction
    {
        private static readonly JsonElement DefaultSchema = JsonDocument.Parse("""{"type":"object","properties":{}}""").RootElement.Clone();
        private readonly JsonElement _schema = ParseSchema(descriptor.ParametersSchemaJson);

        public override string Name => descriptor.Name;
        public override string Description => descriptor.Description;
        public override JsonElement JsonSchema => _schema;

        protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
        {
            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                foreach (var (k, v) in arguments)
                {
                    writer.WritePropertyName(k);
                    switch (v)
                    {
                        case null:
                            writer.WriteNullValue();
                            break;
                        case JsonElement el:
                            el.WriteTo(writer);
                            break;
                        case bool b:
                            writer.WriteBooleanValue(b);
                            break;
                        case int i:
                            writer.WriteNumberValue(i);
                            break;
                        case long l:
                            writer.WriteNumberValue(l);
                            break;
                        case double d:
                            writer.WriteNumberValue(d);
                            break;
                        case decimal m:
                            writer.WriteNumberValue(m);
                            break;
                        default:
                            writer.WriteStringValue(v.ToString() ?? string.Empty);
                            break;
                    }
                }

                writer.WriteEndObject();
            }

            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(ms.ToArray()));
            return await contributor.InvokeAsync(brain, descriptor.Name, doc.RootElement, cancellationToken);
        }

        private static JsonElement ParseSchema(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) { return DefaultSchema; }
            try { using var doc = JsonDocument.Parse(raw); return doc.RootElement.Clone(); }
            catch (JsonException) { return DefaultSchema; }
        }
    }

    private sealed class McpSoftwareAIFunction(
        ISoftwareMcpToolProvider provider,
        SoftwareId softwareId,
        SoftwareMcpToolInfo info) : AIFunction
    {
        private static readonly JsonElement DefaultSchema = JsonDocument.Parse("""{"type":"object","properties":{}}""").RootElement.Clone();
        private readonly JsonElement _schema = ParseSchema(info.InputSchemaJson);

        public override string Name => info.Name;
        public override string Description => info.Description;
        public override JsonElement JsonSchema => _schema;

        protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
        {
            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                foreach (var (k, v) in arguments)
                {
                    writer.WritePropertyName(k);
                    switch (v)
                    {
                        case null:
                            writer.WriteNullValue();
                            break;
                        case JsonElement el:
                            el.WriteTo(writer);
                            break;
                        case bool b:
                            writer.WriteBooleanValue(b);
                            break;
                        case int i:
                            writer.WriteNumberValue(i);
                            break;
                        case long l:
                            writer.WriteNumberValue(l);
                            break;
                        case double d:
                            writer.WriteNumberValue(d);
                            break;
                        case decimal m:
                            writer.WriteNumberValue(m);
                            break;
                        default:
                            writer.WriteStringValue(v.ToString() ?? string.Empty);
                            break;
                    }
                }

                writer.WriteEndObject();
            }

            var result = await provider.InvokeToolAsync(softwareId, info.Name, Encoding.UTF8.GetString(ms.ToArray()), ct: cancellationToken);
            return result.Succeeded ? result.Content : $"Error: {result.Error ?? result.Content}";
        }

        private static JsonElement ParseSchema(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) { return DefaultSchema; }
            try { using var doc = JsonDocument.Parse(raw); return doc.RootElement.Clone(); }
            catch (JsonException) { return DefaultSchema; }
        }
    }
}
