using IntoChat.Sdk.AI.Models;
namespace IntoChat.Sdk.AI;

public enum AiProvider
{
    OpenAI,
    Anthropic,
    Google,
    XAI,
    Ollama,
    FoundryLocal,
    OpenRouter,
    TypeSafe,
    Host,
    OpenAICompatible,
    SherpaOnnx,
    Device,
    AzureFoundry,
    LlamaCpp,
    Antigravity,
    ClaudeCli,
    CodexCli,
    // 17 retired (previously GeminiCli) — never reuse this value.
}
