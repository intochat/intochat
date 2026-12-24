using System.Text.Json.Serialization;

namespace IntoChat.Modules.AI.Models
{
    [JsonPolymorphic(TypeDiscriminatorPropertyName = "$provider")]
    [JsonDerivedType(typeof(OpenAI.OpenAIInferenceOptions), "openai")]
    [JsonDerivedType(typeof(Ollama.OllamaInferenceOptions), "ollama")]
    public abstract record ProviderInferenceOptions;
}

namespace IntoChat.Modules.AI.Models.Ollama
{
    public sealed record OllamaInferenceOptions(int? ContextWindowTokens = null, bool? Think = null) : ProviderInferenceOptions;
}

namespace IntoChat.Modules.AI.Models.OpenAI
{
    public sealed record OpenAIInferenceOptions(bool? ParallelToolCalls = null) : ProviderInferenceOptions;
}
