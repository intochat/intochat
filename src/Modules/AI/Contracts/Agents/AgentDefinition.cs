using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.AI.Agents;

// Contexts are IAgentContext neuron keys the agent reads at the start of every turn.
// The callable tool surface is never stored here: it is derived per turn from the live brain catalog through the kernel
// access oracle for the stamped caller, confined to room-safe contracts by the thread posture.
public sealed record AgentDefinition
{
    public string DisplayName { get; init; } = "Assistant";
    public string Description { get; init; } = "";
    public string Instructions { get; init; } = "";
    public ModelSelection? Model { get; init; }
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
    /// Optional canonical tool-source keys (e.g. "{brain}/connection/mcp/treg") exposed directly as scoped tools
    /// without granting meta discovery tools. Null means no explicit tool sources.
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
    /// Optional acting-app identity (e.g. <c>script.scrum-master</c>) that answers turns for this seat externally
    /// instead of calling an LLM. Validated via <c>ActingApp</c>; seating a responder requires an in-person owner call.
    /// </summary>
    public string? Responder { get; init; }
}
