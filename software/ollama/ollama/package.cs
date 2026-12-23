using IntoChat.Software;

namespace IntoChat.Software.Ollama.Ollama;

[SoftwarePackage("ollama", "ollama", "0.6.0")]
public sealed class OllamaPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("ollama", "ollama"), "0.6.0")
    {
        Title = "Ollama Local LLM Runtime",
        Description = "Local model inference server for offline System-2 reasoning and embeddings.",
        Isolation = SoftwareIsolation.DevContainer,
        AllowOsNativeFallback = true,
        OciImage = "ollama/ollama:0.40.6",
        Hosting = new SoftwareHosting(
            ResourceName: "ollama",
            Endpoints: [new("http", TargetPort: 11434, HostPort: 11434)],
            Volumes: [new("intochat-ollama-models", "/root/.ollama")],
            ExplicitStart: true),
        ProvidesNeuronAliases = ["IOllama"],
    };
}
