using System.Text.Json.Serialization;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;

namespace IntoChat.Sdk.AI.Models
{
    [GenerateSerializer]
    [JsonPolymorphic(TypeDiscriminatorPropertyName = "$provider")]
    [JsonDerivedType(typeof(OpenAI.OpenAIInferenceOptions), "openai")]
    [JsonDerivedType(typeof(Ollama.OllamaInferenceOptions), "ollama")]
    public abstract record ProviderInferenceOptions;
}

namespace IntoChat.Sdk.AI.Models.Ollama
{
    [GenerateSerializer, Alias("ai.inference.ollama")]
    public sealed record OllamaInferenceOptions(
        [property: Id(0)] int? ContextWindowTokens = null,
        [property: Id(1)] bool? Think = null) : ProviderInferenceOptions;
}

namespace IntoChat.Sdk.AI.Models.OpenAI
{
    [GenerateSerializer, Alias("ai.inference.openai")]
    public sealed record OpenAIInferenceOptions(
        [property: Id(0)] bool? ParallelToolCalls = null) : ProviderInferenceOptions;
}
