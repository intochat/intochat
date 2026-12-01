using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.AI.Agents;

// Contracts are full type names of the neuron contracts the model may act on.
// Contexts are IAgentContext neuron keys the agent reads at the start of every turn.
public sealed record AgentDefinition
{
    public string DisplayName { get; init; } = "Assistant";
    public string Description { get; init; } = "";
    public string Instructions { get; init; } = "";
    public ModelSelection? Model { get; init; }
    public string[] Contracts { get; init; } = [];
    public string[] Capabilities { get; init; } = [];
    public string[] RoutingExamples { get; init; } = [];
    public int MaxModelCalls { get; init; } = 16;
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(2);
    public int MaxHistoryMessages { get; init; } = 256;
    public int CompactionThreshold { get; init; } = 40;
    public int CompactionRecentWindow { get; init; } = 20;
    public bool UseModelSummarizer { get; init; }
    public InferenceOptions? Options { get; init; }
    public string[] Contexts { get; init; } = [];
    public bool IncludeComponentOperations { get; init; }
    /// <summary>
    /// Optional app IDs whose component operations are always exposed when <see cref="IncludeComponentOperations"/>
    /// is enabled, in addition to apps currently open in the workspace. Null means no always-on operation apps.
    /// </summary>
    public string[]? OperationApps { get; init; }
    /// <summary>
    /// Optional canonical tool-source keys (e.g. "{brain}/connection/mcp/treg") exposed directly as scoped tools
    /// without granting <see cref="Contracts"/> or meta discovery tools. Null uses the legacy <see cref="Contracts"/> path.
    /// </summary>
    public string[]? ToolSources { get; init; }
    /// <summary>
    /// Optional isolated bot memory scope key (e.g. <c>memory/bots/{appId}</c>). When set, memory recall and episode
    /// persistence are strictly confined to that bot's isolated memory neuron and never touch host memory or other bots.
    /// </summary>
    public string? MemoryScopeKey { get; init; }
    /// <summary>
    /// Optional normalized <c>@handle</c> (e.g. <c>@architect</c>, <c>@coder</c>) used for Squad <c>@mention</c> routing and participant chips.
    /// </summary>
    public string? Handle { get; init; }
    /// <summary>
    /// Optional contracts whose tools are always offered when the turn's tool router narrows the set. A preference only ranks:
    /// every contract in <see cref="Contracts"/> stays callable.
    /// </summary>
    public string[]? PreferredContracts { get; init; }
    /// <summary>
    /// Optional acting-app identity (e.g. <c>script.scrum-master</c>) that answers turns for this seat externally
    /// instead of calling an LLM. Validated via <c>ActingApp</c>; seating a responder requires an in-person owner call.
    /// </summary>
    public string? Responder { get; init; }
}
