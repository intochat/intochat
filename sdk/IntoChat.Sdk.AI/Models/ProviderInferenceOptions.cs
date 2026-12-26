using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.AI.Models
{
    [JsonPolymorphic(TypeDiscriminatorPropertyName = "$provider")]
    [JsonDerivedType(typeof(OpenAI.OpenAIInferenceOptions), "openai")]
    [JsonDerivedType(typeof(Ollama.OllamaInferenceOptions), "ollama")]
    public abstract record ProviderInferenceOptions;
}

namespace IntoChat.Sdk.AI.Models.Ollama
{
    public sealed record OllamaInferenceOptions(int? ContextWindowTokens = null, bool? Think = null) : ProviderInferenceOptions;
}

namespace IntoChat.Sdk.AI.Models.OpenAI
{
    public sealed record OpenAIInferenceOptions(bool? ParallelToolCalls = null) : ProviderInferenceOptions;
}
