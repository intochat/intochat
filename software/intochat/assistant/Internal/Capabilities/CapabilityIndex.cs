using System.Numerics.Tensors;
using IntoChat.Invocation;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Capabilities;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Concurrency;

namespace IntoChat.Software.Assistant.Internal.Capabilities;

[StatelessWorker]
[GrainType(ICapabilityIndex.TypeName)]
internal sealed partial class CapabilityIndex(
    CompositeEmbeddingGenerator embedder,
    IEnumerable<ISoftwareToolContributor>? contributors = null,
    ISoftwareMcpToolProvider? mcpToolProvider = null,
    INeuronProxies? neuronProxies = null,
    ILogger<CapabilityIndex>? logger = null) : Grain, ICapabilityIndex
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "and", "are", "as", "at", "be", "by", "can", "do", "for", "from",
        "hello", "hey", "hi", "how", "i", "in", "is", "it", "me", "my", "of", "on",
        "or", "please", "tell", "that", "the", "this", "to", "what", "who", "with", "you", "your",
    };

    private static readonly CapabilityDescriptor[] BuiltInCapabilities =
    [
        new("models_active", CapabilityKind.Tool, "Active AI Model", "Check the currently active AI model, provider, and routing profile.", ["model", "provider", "routing"], ["Which model are you using?", "What AI provider is active?"]),
        new("generate_image", CapabilityKind.Tool, "Generate Image", "Generate an image, logo, icon, or illustration using the active IntoChat image model (e.g. FLUX.1-schnell) and display it in chat.", ["image", "generate", "logo", "draw", "picture", "art", "illustration", "icon", "photo", "flux", "render", "create", "visual", "graphic"], ["Generate a logo for IntoChat", "Draw an illustration"]),
        new("settings_update", CapabilityKind.Tool, "Update Preferences", "Change user preferences such as theme mode (light, dark, auto), assistant name, language, or display name.", ["settings", "theme", "dark", "light", "rename", "language"], ["Switch to dark mode", "Rename yourself to Nova", "Change language to German"]),
        new("model_transfers_list", CapabilityKind.Tool, "Model Downloads", "Check active, paused, ready, or failed local model downloads and transfers.", ["download", "downloads", "transfer", "model", "install", "progress"], ["Is anything downloading?", "Check model download progress"]),
        new("model_transfer_control", CapabilityKind.Tool, "Manage Model Downloads", "Install, pause, resume, or cancel a local on-device AI model download.", ["download", "install", "pause", "resume", "cancel", "model"], ["Download Qwen3 8B", "Pause the model download", "Cancel model download"]),
        new("orchestration_active", CapabilityKind.Tool, "Active Background Workflows", "List currently running or paused background workflows and delegated tasks.", ["orchestration", "workflow", "background", "running", "tasks", "status"], ["What tasks are running?", "Show active background workflows"]),
        new("orchestration_steer", CapabilityKind.Tool, "Control Background Workflows", "Pause, resume, cancel, or complete a running background workflow.", ["pause", "resume", "cancel", "stop", "workflow", "orchestration"], ["Pause the background task", "Cancel that workflow"]),
        new("orchestration_spawn", CapabilityKind.Tool, "Start Background Workflow", "Start a durable multi-step background workflow with live progress updates.", ["workflow", "background", "multi-step", "plan", "orchestrate"], ["Run a background workflow to audit the repo"]),
        new("notifications_list", CapabilityKind.Tool, "Notifications Inbox", "List recent notifications and alerts.", ["notifications", "alerts", "inbox", "unread"], ["Do I have any notifications?", "Check unread alerts"]),
        new("window_open", CapabilityKind.Tool, "Open App or File", "Open an IntoChat app window or open a local file such as .xlsx in GridCraft or .figcraft in FigCraft.", ["open", "launch", "window", "app", "file", "xlsx", "gridcraft", "figcraft", "settings", "notes", "tasks"], ["Open budget.xlsx in GridCraft", "Open Settings", "Launch Notes"]),
        new("agent_list", CapabilityKind.Agent, "List Specialist Agents", "List configured specialist agents and their roles.", ["agents", "specialists", "list"], ["What specialist agents do I have?"]),
        new("agent_create", CapabilityKind.Agent, "Create Specialist Agent", "Create or update a named specialist agent with custom instructions and tone.", ["create", "agent", "specialist", "define"], ["Create a code-reviewer specialist agent"]),
        new("agent_delegate", CapabilityKind.Agent, "Delegate to Specialist Agent", "Delegate a task to a named specialist agent synchronously or in the background.", ["delegate", "assign", "specialist", "agent", "subagent"], ["Delegate this review to the code-reviewer agent"]),
    ];

    public async Task<CapabilityDescriptor[]> ListAllAsync(CancellationToken ct = default)
    {
        var list = new List<CapabilityDescriptor>(BuiltInCapabilities);
        var seen = new HashSet<string>(BuiltInCapabilities.Select(static c => c.Id), StringComparer.OrdinalIgnoreCase);

        if (contributors is not null)
        {
            foreach (var contributor in contributors)
            {
                foreach (var desc in contributor.DescribeTools())
                {
                    if (seen.Add(desc.Name))
                    {
                        list.Add(new CapabilityDescriptor(
                            Id: desc.Name,
                            Kind: CapabilityKind.Software,
                            DisplayName: HumanizeName(desc.Name),
                            Description: desc.Description,
                            Capabilities: ExtractKeywords(desc.Name),
                            RoutingExamples: []));
                    }
                }
            }
        }

        if (mcpToolProvider is not null)
        {
            var discovered = await McpToolDiscovery.ListToolsBoundedAsync(mcpToolProvider, ct: ct);
            foreach (var (softwareId, tools, error) in discovered)
            {
                if (error is not null)
                {
                    if (logger is not null)
                    {
                        LogMcpToolDiscoveryFailed(logger, softwareId.ToString(), error);
                    }

                    continue;
                }

                if (tools is null)
                {
                    continue;
                }

                foreach (var tool in tools)
                {
                    if (seen.Add(tool.Name))
                    {
                        list.Add(new CapabilityDescriptor(
                            Id: tool.Name,
                            Kind: CapabilityKind.Mcp,
                            DisplayName: HumanizeName(tool.Name),
                            Description: tool.Description,
                            Capabilities: ExtractKeywords(tool.Name),
                            RoutingExamples: [],
                            SoftwareId: softwareId.ToString()));
                    }
                }
            }
        }

        if (neuronProxies is not null)
        {
            try
            {
                var brainId = ParseBrainId(this.GetPrimaryKeyString());
                var dir = neuronProxies.Get<IAgentDirectory>(new NeuronId(brainId, IAgentDirectory.TypeName, IAgentDirectory.DefaultKey));
                var agents = await dir.ListAsync(ct);
                foreach (var agent in agents)
                {
                    if (string.Equals(agent.Handle, IAgentDirectory.PrimaryAgentHandle, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var id = $"agent:{agent.Handle}";
                    if (seen.Add(id))
                    {
                        list.Add(new CapabilityDescriptor(
                            Id: id,
                            Kind: CapabilityKind.Agent,
                            DisplayName: agent.DisplayName,
                            Description: string.IsNullOrWhiteSpace(agent.Description) ? agent.Instructions : agent.Description,
                            Capabilities: ["agent", "specialist", agent.Handle ?? agent.DisplayName],
                            RoutingExamples: [$"Ask {agent.DisplayName} to help"]));
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (logger is not null)
                {
                    LogAgentDirectoryDiscoveryFailed(logger, ex);
                }
            }
        }

        return [.. list];
    }

    public async Task<CapabilityHit[]> HybridSearchAsync(
        string query,
        float[]? queryEmbedding = null,
        int top = 8,
        float minScore = 0.35f,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var queryTerms = Tokenize(query);
        if (queryTerms.Count == 0)
        {
            return [];
        }

        var all = await ListAllAsync(ct);
        return await ScoreInMemoryAsync(all, query, embedder, queryEmbedding, top, minScore, ct);
    }

    internal static async Task<CapabilityHit[]> ScoreInMemoryAsync(
        IReadOnlyList<CapabilityDescriptor> capabilities,
        string query,
        CompositeEmbeddingGenerator embedder,
        float[]? queryEmbedding = null,
        int top = 8,
        float minScore = 0.35f,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query) || capabilities.Count == 0)
        {
            return [];
        }

        var queryTerms = Tokenize(query);
        if (queryTerms.Count == 0)
        {
            return [];
        }

        var qVec = queryEmbedding ?? (embedder.HasModel ? await embedder.EmbedAsync(query, ct) : null);
        var hasRealEmbedding = qVec is { Length: > 0 } && !CompositeEmbeddingGenerator.IsZeroVector(qVec);

        float[]?[]? capVectors = null;
        if (hasRealEmbedding)
        {
            var keys = new string[capabilities.Count];
            var texts = new string[capabilities.Count];
            for (var i = 0; i < capabilities.Count; i++)
            {
                keys[i] = CacheKey(capabilities[i]);
                texts[i] = EmbeddingText(capabilities[i]);
            }

            capVectors = await embedder.GetOrEmbedBatchCachedAsync(keys, texts, ct);
        }

        var hits = new List<CapabilityHit>(capabilities.Count);
        for (var i = 0; i < capabilities.Count; i++)
        {
            var cap = capabilities[i];
            var capVec = capVectors?[i];
            var combined = ComputeCombinedScore(cap, queryTerms, hasRealEmbedding ? qVec : null, capVec);
            if (combined >= minScore)
            {
                hits.Add(new CapabilityHit(cap, combined));
            }
        }

        return hits
            .OrderByDescending(static h => h.Score)
            .ThenBy(static h => h.Capability.Id, StringComparer.Ordinal)
            .Take(Math.Max(1, top))
            .ToArray();
    }

    internal static CapabilityHit[] ScoreInMemory(
        IReadOnlyList<CapabilityDescriptor> capabilities,
        string query,
        float[]? queryEmbedding = null,
        int top = 8,
        float minScore = 0.35f,
        IReadOnlyDictionary<string, float[]>? capabilityEmbeddings = null)
    {
        if (string.IsNullOrWhiteSpace(query) || capabilities.Count == 0)
        {
            return [];
        }

        var queryTerms = Tokenize(query);
        if (queryTerms.Count == 0)
        {
            return [];
        }

        var hasRealEmbedding = queryEmbedding is { Length: > 0 }
            && !CompositeEmbeddingGenerator.IsZeroVector(queryEmbedding)
            && capabilityEmbeddings is { Count: > 0 };

        var hits = new List<CapabilityHit>(capabilities.Count);
        foreach (var cap in capabilities)
        {
            float[]? capVec = null;
            if (hasRealEmbedding)
            {
                capabilityEmbeddings!.TryGetValue(cap.Id, out capVec);
            }

            var score = ComputeCombinedScore(cap, queryTerms, hasRealEmbedding ? queryEmbedding : null, capVec);
            if (score >= minScore)
            {
                hits.Add(new CapabilityHit(cap, score));
            }
        }

        return hits
            .OrderByDescending(static h => h.Score)
            .ThenBy(static h => h.Capability.Id, StringComparer.Ordinal)
            .Take(Math.Max(1, top))
            .ToArray();
    }

    internal static CapabilityDescriptor[] GetBuiltInDescriptors() => BuiltInCapabilities;

    internal static string CacheKey(CapabilityDescriptor cap) => $"{cap.Id}\n{cap.Description}";

    internal static string EmbeddingText(CapabilityDescriptor cap)
        => $"{cap.DisplayName}: {cap.Description} {string.Join(' ', cap.Capabilities)} {string.Join(' ', cap.RoutingExamples)}";

    internal static float ComputeCombinedScore(
        CapabilityDescriptor cap,
        HashSet<string> queryTerms,
        float[]? queryVec,
        float[]? capVec)
    {
        var lexicalScore = ScoreLexical(cap, queryTerms);
        if (queryVec is { Length: > 0 } && capVec is { Length: > 0 } && capVec.Length == queryVec.Length && !CompositeEmbeddingGenerator.IsZeroVector(capVec))
        {
            var vectorScore = TensorPrimitives.CosineSimilarity(queryVec, capVec);
            if (!float.IsNaN(vectorScore) && !float.IsInfinity(vectorScore) && vectorScore > 0f)
            {
                return (0.6f * vectorScore) + (0.4f * lexicalScore);
            }
        }

        return lexicalScore;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to discover MCP tools for software '{SoftwareId}' in CapabilityIndex.")]
    private static partial void LogMcpToolDiscoveryFailed(ILogger logger, string softwareId, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to list specialist agents from IAgentDirectory in CapabilityIndex.")]
    private static partial void LogAgentDirectoryDiscoveryFailed(ILogger logger, Exception exception);

    private static float ScoreLexical(CapabilityDescriptor cap, HashSet<string> queryTerms)
    {
        var haystack = $"{cap.Id} {cap.DisplayName} {cap.Description} {string.Join(' ', cap.Capabilities)} {string.Join(' ', cap.RoutingExamples)}"
            .ToLowerInvariant();
        var matches = 0;
        foreach (var term in queryTerms)
        {
            if (haystack.Contains(term, StringComparison.Ordinal))
            {
                matches++;
            }
        }

        var denom = Math.Min(queryTerms.Count, 4);
        return denom > 0 ? Math.Min(1.0f, (float)matches / denom) : 0f;
    }

    private static HashSet<string> Tokenize(string text)
    {
        var parts = text.ToLowerInvariant().Split(
            [' ', '\t', '\r', '\n', '.', ',', ':', ';', '!', '?', '"', '\'', '(', ')', '[', ']', '/', '\\', '_', '-'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in parts)
        {
            if (p.Length >= 2 && !StopWords.Contains(p))
            {
                set.Add(p);
            }
        }

        return set;
    }

    private static string[] ExtractKeywords(string name)
        => name.Split(['_', '-', '.'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string HumanizeName(string raw)
        => string.Join(' ', ExtractKeywords(raw).Select(static w => w.Length > 0 ? char.ToUpperInvariant(w[0]) + w[1..] : w));

    private static BrainId ParseBrainId(string primaryKey)
    {
        var slash = primaryKey.IndexOf('/');
        return new BrainId(slash > 0 ? primaryKey[..slash] : (string.IsNullOrWhiteSpace(primaryKey) ? "owner" : primaryKey));
    }
}
