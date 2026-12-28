using System.Numerics.Tensors;
using System.Text;
using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Telemetry;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Assistant.Internal.Tools;

/// <summary>
/// Single unified MAF <see cref="AIContextProvider"/> replacing both <c>CapabilityBelt</c> and
/// unfiltered <c>OsCapabilityContextProvider</c>. Selects up to 12 tools (pinned core tools +
/// <c>discover_tools</c> + top semantic matches via SIMD <see cref="TensorPrimitives.CosineSimilarity"/>),
/// achieving &gt;= 70% tool-schema token reduction on large MCP tool catalogs.
/// </summary>
internal sealed class SemanticToolContextProvider(
    ToolEmbeddingCache cache,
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
    ISoftwareContractDispatcher? contractDispatcher = null,
    INeuronProxies? neuronProxies = null) : AIContextProvider
{
    public const int MaxSelectedTools = 12;
    public const float MinSimilarityThreshold = 0.28f;
    public const int EstimatedTokensPerToolSchema = 165;

    private static readonly HashSet<string> PinnedCoreToolNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "window_open",
        "discover_tools",
        "brain_neurons_search",
        "brain_neuron_call",
        "orchestration_active",
    };

    private readonly HashSet<string> _sessionDiscoveredToolNames = new(StringComparer.OrdinalIgnoreCase);
    private List<AITool>? _cachedAllTools;
    private IList<AITool>? _cachedSelection;
    private string? _cachedSelectionQuery;

    protected override async ValueTask<AIContext> ProvideAIContextAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
    {
        if (!authority.IsOwnerTrusted)
        {
            return new AIContext();
        }

        var query = context.AIContext?.Messages?.LastOrDefault(static m => m.Role == ChatRole.User)?.Text ?? turnPrompt;
        var selected = await SelectToolsForQueryAsync(query, cancellationToken);
        return new AIContext { Tools = selected };
    }

    internal async Task<IList<AITool>> SelectToolsForQueryAsync(string? query, CancellationToken ct = default)
    {
        if (_cachedSelection is not null && string.Equals(_cachedSelectionQuery, query, StringComparison.Ordinal))
        {
            return _cachedSelection;
        }

        var allTools = await CollectAuthorizedToolsAsync(ct);
        if (string.IsNullOrWhiteSpace(query) || allTools.Count <= MaxSelectedTools)
        {
            _cachedSelection = allTools;
            _cachedSelectionQuery = query;
            return allTools;
        }

        var pinned = new List<AITool>(5);
        var pinnedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tool in allTools)
        {
            if (pinned.Count >= 5)
            {
                break;
            }

            if (PinnedCoreToolNames.Contains(tool.Name) || _sessionDiscoveredToolNames.Contains(tool.Name))
            {
                if (pinnedNames.Add(tool.Name))
                {
                    pinned.Add(tool);
                }
            }
        }

        var queryVec = await cache.EmbedQueryAsync(query, ct);
        var scored = new List<(AITool Tool, float Score)>(allTools.Count);
        foreach (var tool in allTools)
        {
            if (pinnedNames.Contains(tool.Name))
            {
                continue;
            }

            var toolVec = await cache.GetToolVectorAsync(tool, ct);
            var score = TensorPrimitives.CosineSimilarity(queryVec.Span, toolVec.Span);
            if (!float.IsNaN(score) && score >= MinSimilarityThreshold)
            {
                scored.Add((tool, score));
            }
        }

        var dynamicBudget = Math.Max(0, MaxSelectedTools - pinned.Count);
        var topDynamic = scored
            .OrderByDescending(static x => x.Score)
            .Take(dynamicBudget)
            .Select(static x => x.Tool);

        var selected = new List<AITool>(MaxSelectedTools);
        selected.AddRange(pinned);
        selected.AddRange(topDynamic);

        var dropped = Math.Max(0, allTools.Count - selected.Count);
        if (dropped > 0)
        {
            IntoChatTelemetry.AiToolBeltTokensSaved.Add(dropped * EstimatedTokensPerToolSchema);
        }

        _cachedSelection = selected;
        _cachedSelectionQuery = query;
        return selected;
    }

    private async Task<List<AITool>> CollectAuthorizedToolsAsync(CancellationToken ct)
    {
        if (_cachedAllTools is not null)
        {
            return _cachedAllTools;
        }

        var tools = new List<AITool>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(AITool tool)
        {
            if (enterprisePolicy is { IsActive: true } && !enterprisePolicy.IsCommandAllowed(tool.Name))
            {
                return;
            }

            if (seen.Add(tool.Name))
            {
                tools.Add(tool);
            }
        }

        TryAdd(new WindowOpenAIFunction(brain, signalSink, conversationSink, leaseBroker));
        TryAdd(new DiscoverToolsAIFunction(this));

        if (contractDispatcher is not null)
        {
            TryAdd(DigitalBrainToolFunctions.CreateNeuronsSearch(contractDispatcher));
            TryAdd(DigitalBrainToolFunctions.CreateNeuronCall(contractDispatcher, brain));
        }

        if (neuronProxies is not null)
        {
            TryAdd(DigitalBrainToolFunctions.CreateOrchestrationActive(neuronProxies, brain));
            TryAdd(DigitalBrainToolFunctions.CreateOrchestrationSteer(neuronProxies, brain));
            TryAdd(DigitalBrainToolFunctions.CreateModelTransfersList(neuronProxies, brain));
            TryAdd(DigitalBrainToolFunctions.CreateModelTransferControl(neuronProxies, brain));
            TryAdd(DigitalBrainToolFunctions.CreateNotificationsList(neuronProxies, brain));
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
            foreach (var software in mcpToolProvider.ListMcpSoftware())
            {
                try
                {
                    var mcpTools = await mcpToolProvider.ListToolsAsync(software.Id, ct: ct);
                    foreach (var toolInfo in mcpTools)
                    {
                        var fn = new RedactingTelemetryAIFunction(new McpSoftwareAIFunction(mcpToolProvider, software.Id, toolInfo), brain);
                        TryAdd(fn);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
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

        _cachedAllTools = tools;
        return tools;
    }

    private async Task<string> DiscoverToolsAsync(string query, CancellationToken ct)
    {
        var allTools = await CollectAuthorizedToolsAsync(ct);
        var queryVec = await cache.EmbedQueryAsync(query, ct);
        var matches = new List<(string Name, string Description, float Score)>();

        foreach (var tool in allTools)
        {
            var vec = await cache.GetToolVectorAsync(tool, ct);
            var score = TensorPrimitives.CosineSimilarity(queryVec.Span, vec.Span);
            if (!float.IsNaN(score) && score >= 0.20f)
            {
                matches.Add((tool.Name, tool.Description, score));
            }
        }

        var top = matches.OrderByDescending(static x => x.Score).Take(6).ToArray();
        var added = false;
        foreach (var m in top)
        {
            added |= _sessionDiscoveredToolNames.Add(m.Name);
        }

        if (added)
        {
            _cachedSelection = null;
        }

        return top.Length == 0
            ? "No matching tools found."
            : string.Join("\n", top.Select(static m => $"- {m.Name}: {m.Description}"));
    }

    private sealed class DiscoverToolsAIFunction(SemanticToolContextProvider owner) : AIFunction
    {
        private static readonly JsonElement Schema = JsonDocument.Parse(
            """
            {
              "type": "object",
              "properties": {
                "query": {
                  "type": "string",
                  "description": "Capability or domain to search for across authorized IntoChat OS and MCP tools."
                }
              },
              "required": ["query"]
            }
            """).RootElement.Clone();

        public override string Name => "discover_tools";
        public override string Description => "Search and activate additional authorized IntoChat OS or MCP tools by capability description.";
        public override JsonElement JsonSchema => Schema;

        protected override async ValueTask<object?> InvokeCoreAsync(
            AIFunctionArguments arguments,
            CancellationToken cancellationToken)
        {
            var query = arguments.TryGetValue("query", out var q) ? q?.ToString()?.Trim() : null;
            if (string.IsNullOrWhiteSpace(query))
            {
                return "Missing required parameter 'query'.";
            }

            return await owner.DiscoverToolsAsync(query, cancellationToken);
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
                "appId": {
                  "type": "string",
                  "description": "IntoChat OS app ID (e.g. gridcraft, figcraft, settings, files, notes, tasks, devtools). Optional when documentPath is provided."
                },
                "documentPath": {
                  "type": "string",
                  "description": "Optional local or leased file path to open in the associated IntoChat app (e.g. Book1.xlsx)."
                }
              }
            }
            """).RootElement.Clone();

        public override string Name => "window_open";
        public override string Description => "Open a native IntoChat OS application window or open a local/leased file (such as .xlsx in GridCraft or .figcraft in FigCraft).";
        public override JsonElement JsonSchema => Schema;

        protected override async ValueTask<object?> InvokeCoreAsync(
            AIFunctionArguments arguments,
            CancellationToken cancellationToken)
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
                    using var errMs = new MemoryStream();
                    using (var errWriter = new Utf8JsonWriter(errMs))
                    {
                        errWriter.WriteStartObject();
                        errWriter.WriteString("kind", "window_open_error");
                        errWriter.WriteString("error", "file_not_found");
                        errWriter.WriteString("path", docPath);
                        errWriter.WriteEndObject();
                    }

                    return Encoding.UTF8.GetString(errMs.ToArray());
                }

                if (leaseBroker is not null)
                {
                    try
                    {
                        _ = await leaseBroker.AuthorizePathAsync(brain, null, docPath, writeAccess: false, cancellationToken);
                    }
                    catch (ConfinementDenied)
                    {
                        needsLeaseFolder = Path.GetDirectoryName(Path.GetFullPath(docPath)) ?? docPath;
                    }
                }
            }

            var signal = new WindowOpenRequested(appId, docPath, PopOut: true);

            if (signalSink is not null)
            {
                await signalSink.PublishAsync(
                    new NeuronId(brain, IAiAsk.TypeName, ChatDefaults.DefaultAgentId),
                    signal,
                    ephemeral: true,
                    cancellationToken);

                if (conversationSink is { } convTarget)
                {
                    await signalSink.PublishAsync(
                        convTarget,
                        signal,
                        ephemeral: true,
                        cancellationToken);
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
                    writer.WriteString("message", $"Opened {appId}; folder '{needsLeaseFolder}' requires one-click owner access approval in the window before the file loads.");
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
        private static readonly JsonElement DefaultSchema =
            JsonDocument.Parse("""{"type":"object","properties":{}}""").RootElement.Clone();

        private readonly JsonElement _schema = ParseSchema(descriptor.ParametersSchemaJson);

        public override string Name => descriptor.Name;
        public override string Description => descriptor.Description;
        public override JsonElement JsonSchema => _schema;

        protected override async ValueTask<object?> InvokeCoreAsync(
            AIFunctionArguments arguments,
            CancellationToken cancellationToken)
        {
            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                foreach (var (k, v) in arguments)
                {
                    if (v is JsonElement el)
                    {
                        writer.WritePropertyName(k);
                        el.WriteTo(writer);
                    }
                    else
                    {
                        writer.WriteString(k, v?.ToString() ?? string.Empty);
                    }
                }

                writer.WriteEndObject();
            }

            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(ms.ToArray()));
            return await contributor.InvokeAsync(brain, descriptor.Name, doc.RootElement, cancellationToken);
        }

        private static JsonElement ParseSchema(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return DefaultSchema;
            }

            try
            {
                using var doc = JsonDocument.Parse(raw);
                return doc.RootElement.Clone();
            }
            catch (JsonException)
            {
                return DefaultSchema;
            }
        }
    }

    private sealed class McpSoftwareAIFunction(
        ISoftwareMcpToolProvider provider,
        SoftwareId softwareId,
        SoftwareMcpToolInfo info) : AIFunction
    {
        private static readonly JsonElement DefaultSchema =
            JsonDocument.Parse("""{"type":"object","properties":{}}""").RootElement.Clone();

        private readonly JsonElement _schema = ParseSchema(info.InputSchemaJson);

        public override string Name => info.Name;
        public override string Description => info.Description;
        public override JsonElement JsonSchema => _schema;

        protected override async ValueTask<object?> InvokeCoreAsync(
            AIFunctionArguments arguments,
            CancellationToken cancellationToken)
        {
            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                foreach (var (k, v) in arguments)
                {
                    if (v is JsonElement el)
                    {
                        writer.WritePropertyName(k);
                        el.WriteTo(writer);
                    }
                    else
                    {
                        writer.WriteString(k, v?.ToString() ?? string.Empty);
                    }
                }

                writer.WriteEndObject();
            }

            var result = await provider.InvokeToolAsync(
                softwareId,
                info.Name,
                Encoding.UTF8.GetString(ms.ToArray()),
                ct: cancellationToken);
            return result.Succeeded ? result.Content : $"Error: {result.Error ?? result.Content}";
        }

        private static JsonElement ParseSchema(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return DefaultSchema;
            }

            try
            {
                using var doc = JsonDocument.Parse(raw);
                return doc.RootElement.Clone();
            }
            catch (JsonException)
            {
                return DefaultSchema;
            }
        }
    }
}
