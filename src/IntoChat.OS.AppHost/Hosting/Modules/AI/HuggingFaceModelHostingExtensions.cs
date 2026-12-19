using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace IntoChat.OS.AppHost.Hosting.Modules.AI;

public static class HuggingFaceModelHostingExtensions
{
    public const string Caramel2Repo = "naklecha/caramel-2";

    public static IResourceBuilder<OllamaModelResource> AddIntoChatHuggingFaceModel(
        this IResourceBuilder<OllamaResource> ollama,
        string name,
        string huggingFaceRepo)
    {
        ArgumentNullException.ThrowIfNull(ollama);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(huggingFaceRepo);

        return ollama.AddHuggingFaceModel(name, huggingFaceRepo);
    }

    public static IResourceBuilder<ContainerResource> AddCaramel2TtsSidecar(
        this IDistributedApplicationBuilder builder,
        string name = "caramel2-tts",
        int port = 8892)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder
            .AddContainer(name, "python", "3.11-slim")
            .WithEnvironment("HF_MODEL_REPO", Caramel2Repo)
            .WithEnvironment("PORT", port.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .WithHttpEndpoint(port: port, targetPort: port, name: "http");
    }
}
