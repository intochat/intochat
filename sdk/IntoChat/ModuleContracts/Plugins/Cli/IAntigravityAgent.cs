using System.ComponentModel;
using DigitalBrain;
using IntoChat.Contracts;

namespace IntoChat.Modules.Cli;

public sealed record AgentTurn(
    string Prompt,
    string? Model = null,
    string? Effort = null,
    string? WorkingDirectory = null,
    int TimeoutSeconds = 180);

public sealed record AgentUsage(
    long InputTokens,
    long OutputTokens,
    long TotalTokens);

public sealed record AgentReply(
    string Text,
    string? ConversationId,
    int ExitCode,
    string StandardError,
    int ElapsedMs,
    AgentUsage? Usage = null)
{
    public bool Succeeded => ExitCode == 0;
}

[Signal("agent.external-replied")]
public sealed record ExternalAgentReplied(
    string Agent,
    string? ConversationId,
    int ExitCode,
    int ElapsedMs,
    bool Succeeded) : Signal;

public interface IExternalAgent
{
    Task<AgentReply> RunTurnAsync(AgentTurn turn, string? conversationId = null, CancellationToken ct = default);
}

public readonly record struct AntigravityStreamChunk(string? TextDelta, AgentReply? FinalReply);

public interface IAntigravityStreamPool : IAsyncDisposable
{
    Task<AgentReply> RunTurnAsync(AgentTurn turn, string? conversationId, Action<string>? onDelta = null, CancellationToken ct = default);

    IAsyncEnumerable<AntigravityStreamChunk> StreamTurnAsync(AgentTurn turn, string? conversationId, CancellationToken ct = default);

    Task EvictSessionAsync(string? conversationId);
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IAntigravityAgent
{
    const string TypeName = "antigravity";
    const string DefaultKey = "agent/antigravity";

    [Orleans.ResponseTimeout("00:05:00")]
    Task<AgentReply> Ask(AgentTurn turn, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    Task<string?> CurrentConversationId(CancellationToken ct = default) => Task.FromResult<string?>(null);

    [Description("Delegate a task or question to the Antigravity agent CLI (agy). Accepts model names: neon, carbon, helium (or full IDs like gemini-4-neon-low, gemini-4-carbon-low, gemini-helium-low; hydrogen is forbidden by R4 policy) and optional effort (low, medium, high, xhigh).")]
    [Orleans.ResponseTimeout("00:05:00")]
    Task<AgentReply> AskPrompt(
        [Description("The prompt or task to send to Antigravity.")] string prompt,
        [Description("Optional model: neon (default gemini-4-neon-low), carbon, helium, or an exact agy model ID.")] string? model = null,
        [Description("Optional reasoning effort: low, medium, high, xhigh.")] string? effort = null,
        [Description("Optional working directory path.")] string? workingDirectory = null,
        CancellationToken ct = default);

    [Description("Reset the Antigravity agent conversation session so the next prompt starts fresh.")]
    Task ResetSession(CancellationToken ct = default);
}
