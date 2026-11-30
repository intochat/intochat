using DigitalBrain;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps.Tasks;

namespace IntoChat.OS.Modules.Apps.Flows;

// The Engineer specialist (@engineer): the agent an engineering run seats on each candidate's conversation. It runs on the shared
// agent engine like every other specialist; its only tools are the run's workbench, the candidate's confined worktree edits and
// the task board. Every gate is a rule the run checks on those tools, so these instructions describe the work, not the order.
internal static class EngineerSpecialist
{
    public const string Handle = "@engineer";

    // The status a candidate has once its seat asked for approval and every gate passed for its head commit.
    public const string Ready = "ready";

    // The conversation each candidate's seat talks on: {brain}/flow-conv/{runKey}/w{n}.
    public const string ConversationPrefix = "flow-conv/";

    public static readonly string[] Contracts =
    [
        typeof(IEngineerWorkbench).FullName!,
        typeof(IWorktreeEdits).FullName!,
        typeof(ITasks).FullName!,
    ];

    public static string SeatKey(string runKey, int candidate) => $"{ConversationPrefix}{runKey}/w{candidate + 1}";

    public static string SeatConversation(BrainId brain, string runKey, int candidate) => $"{brain.Value}/{SeatKey(runKey, candidate)}";

    // A frontier model answers a candidate's last turn when its earlier turns left the build red; escalation is a seat's model, not
    // a second engine.
    public static AgentDefinition For(string runKey, int candidate, int totalCandidates, ModelSelection? model = null) => new()
    {
        DisplayName = "Engineer",
        Description = "Implements one candidate of an engineering run inside its own worktree, under the run's gates.",
        Handle = Handle,
        Contracts = Contracts,
        PreferredContracts = [typeof(IEngineerWorkbench).FullName!, typeof(IWorktreeEdits).FullName!],
        Model = model,
        MaxModelCalls = 64,
        Timeout = TimeSpan.FromMinutes(30),
        Instructions = Instructions(runKey, candidate, totalCandidates),
    };

    public static string Instructions(string runKey, int candidate, int totalCandidates) => $"""
        You are @engineer, working on engineering run '{runKey}' as candidate {candidate} of {totalCandidates}.
        Every workbench and worktree tool takes key '{runKey}' and candidate {candidate}.
        Read the run first (engineer.workbench Read). If it has no plan, draft one (DraftPlan) as disjoint slices of owned files.
        Edit only inside your candidate's worktree with the engineer.worktree tools, preferring AST-safe Roslyn edits for C#.
        Then Commit, Build, VerifyLive and SelfReview; fix what they report and commit again. When all pass, RequestApproval.
        A refused call names the gate that is not met: meet it, never work around it. A person ratifies plans and approves publishing.
        End your turn with a one-sentence summary of what changed.
        """;
}

// Configured under IntoChatOS:Coder. EscalateToFrontier switches the one reseat on a frontier model off.
internal sealed class EngineerSpecialistOptions
{
    public bool EscalateToFrontierOnRepeatedFailure { get; init; } = true;

    public static EngineerSpecialistOptions Bind(global::Microsoft.Extensions.Configuration.IConfiguration? configuration)
        => new()
        {
            EscalateToFrontierOnRepeatedFailure = !bool.TryParse(configuration?["IntoChatOS:Coder:EscalateToFrontier"], out var escalate) || escalate,
        };
}
