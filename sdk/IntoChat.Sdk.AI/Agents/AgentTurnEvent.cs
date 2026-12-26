using GiTurnReceipt = IntoChat.Sdk.AI.Knowledge.GiTurnReceipt;
using System.Text.Json.Serialization;
using IntoChat.Sdk.AI.Inference;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.AI.Resonance;

namespace IntoChat.Sdk.AI.Agents;

public enum AgentFailure { Unknown = 0, NoProvider = 1, ProviderRejectedKey = 2, ProviderUnavailable = 3, ToolFailed = 4, TimedOut = 5 }

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$event")]
[JsonDerivedType(typeof(Started), "started")]
[JsonDerivedType(typeof(ModelSelected), "model-selected")]
[JsonDerivedType(typeof(TextChunk), "text")]
[JsonDerivedType(typeof(ToolStarted), "tool-started")]
[JsonDerivedType(typeof(ToolCompleted), "tool-completed")]
[JsonDerivedType(typeof(ToolFailed), "tool-failed")]
[JsonDerivedType(typeof(Completed), "completed")]
[JsonDerivedType(typeof(Finished), "finished")]
[JsonDerivedType(typeof(TurnFailed), "failed")]
public abstract record AgentTurnEvent
{
    public sealed record Started(string RunId) : AgentTurnEvent;
    public sealed record ModelSelected(ResolvedModel Model, ModelDescriptor Descriptor) : AgentTurnEvent;
    public sealed record TextChunk(string Content) : AgentTurnEvent;
    public sealed record ToolStarted(string CallId, string Name, string Arguments) : AgentTurnEvent;
    public sealed record ToolCompleted(string CallId, string Name, string Result) : AgentTurnEvent;
    public sealed record ToolFailed(string CallId, string Name, string Code = "tool_failed", string Message = "The tool call failed.") : AgentTurnEvent;
    public sealed record Completed(IReadOnlyList<AiMessage> Messages, AgentUsage? Usage) : AgentTurnEvent
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public GiTurnReceipt? GiReceipt { get; init; }
    }
    public sealed record Finished : AgentTurnEvent;
    public sealed record TurnFailed(string Message, bool Cancelled = false) : AgentTurnEvent { public AgentFailure Failure { get; init; } }
}
