using System.Text.Json.Serialization;
using DigitalBrain;
using IntoChat.Contracts;

namespace IntoChat.Modules.AI.SystemOne
{
    [NeuronAlias("ai.systemone"), DefaultNeuronType("ai.systemone")]
    public interface ISystemOne
    {
        static string Key(string brainId) => $"{brainId}/main";
        [Orleans.Concurrency.AlwaysInterleave] Task<SystemOneResult> Ask(SystemOneRequest request, CancellationToken ct = default);
        [Orleans.Concurrency.AlwaysInterleave] Task<ConversationRouteDecision> RouteConversationAsync(ConversationRouteRequest request, CancellationToken ct = default);
    }

    public sealed record ConversationRouteRequest(string ConversationKey, string UserMessage, string[] AvailableAgents);
    public sealed record ConversationRouteDecision(string RouteKind, string? TargetAgent = null, double Confidence = 1.0, string Model = "venn-local");
    public sealed record SystemOneRequest(string State, Dictionary<string, SystemOneQuestion> Questions, string? Model = null);
    public sealed record SystemOneResult(string Model, Dictionary<string, SystemOneAnswer> Answers, int InputTokens = 0, int OutputTokens = 0);

    [JsonPolymorphic, JsonDerivedType(typeof(Choice), "choice"), JsonDerivedType(typeof(Score), "score"), JsonDerivedType(typeof(Noul), "noul")]
    public abstract record SystemOneQuestion
    {
        public sealed record Choice(string Instructions, Dictionary<string, string?> Criteria) : SystemOneQuestion;
        public sealed record Score(string Instructions, string[] Criteria) : SystemOneQuestion;
        public sealed record Noul(string Instructions) : SystemOneQuestion;
    }

    [JsonPolymorphic, JsonDerivedType(typeof(Choice), "choice"), JsonDerivedType(typeof(Score), "score"), JsonDerivedType(typeof(Noul), "noul")]
    public abstract record SystemOneAnswer
    {
        public sealed record Choice(string Value, Dictionary<string, double> Probabilities, double Confidence) : SystemOneAnswer;
        public sealed record Score(double Value, Dictionary<string, double> Probabilities, double Confidence) : SystemOneAnswer;
        public sealed record Noul(double Value) : SystemOneAnswer;
    }
}

namespace IntoChat.Modules.AI.SystemOne.Signals
{
    [Signal("ai.systemone-decided")]
    public sealed record SystemOneDecided(string RequestSummary, Dictionary<string, SystemOneAnswer> Answers, double Confidence) : Signal;
}
