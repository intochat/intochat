using ModelRole = IntoChat.Sdk.AI.Models.ModelRole;
using System.Globalization;
using IntoChat.Aspire.Hosting;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;

namespace IntoChat.AppHost;

public sealed class DigitalBrainAspireCockpit(
    IDistributedApplicationBuilder builder,
    string name,
    AIProfile initialProfile,
    IntoChatOSHostingOptions? hosting = null)
{
    private IResourceBuilder<IntoChatOSResource>? _os;
    private AIProfile _profile = initialProfile;

    public string Name { get; } = name;
    public IResourceBuilder<IntoChatOSResource> Os => _os ??= builder.AddIntoChatOS(Name, _profile, hosting);
    public AIProfile EffectiveProfile => _profile;
    public ModelCard? FastModel { get; private set; }
    public ModelCard? BalancedModel { get; private set; }
    public ModelCard? ReasoningModel { get; private set; }
    public ModelCard? CompassModel { get; private set; }

    public DigitalBrainAspireCockpit WithFast(ModelCard model) => SetModel(model, ModelRole.Fast, m => FastModel = m);
    public DigitalBrainAspireCockpit WithBalanced(ModelCard model) => SetModel(model, ModelRole.Chat, m => BalancedModel = m);
    public DigitalBrainAspireCockpit WithReasoning(ModelCard model) => SetModel(model, ModelRole.Think, m => ReasoningModel = m);
    public DigitalBrainAspireCockpit WithCompass(ModelCard embeddingModel) => SetModel(embeddingModel, ModelRole.Embed, m => CompassModel = m);

    private DigitalBrainAspireCockpit SetModel(ModelCard model, ModelRole role, Action<ModelCard> assign)
    {
        if (_os is not null)
        {
            throw new InvalidOperationException($"Configure AI model roles before accessing '{nameof(Os)}'.");
        }

        assign(model);
        _profile = _profile.With(role, model);
        return this;
    }
}

public static class FluentCockpitHostingExtensions
{
    public static DigitalBrainAspireCockpit AddDigitalBrain(
        this IDistributedApplicationBuilder builder,
        string name,
        AIProfile? baseProfile = null,
        IntoChatOSHostingOptions? hosting = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new DigitalBrainAspireCockpit(builder, name, baseProfile ?? AIProfile.SovereignJarvis, hosting);
    }

    public static IResourceBuilder<ExecutableResource> AddExplicitPeerFriendBrain(
        this IDistributedApplicationBuilder builder,
        string name = "peer-friend",
        int httpPort = 5320,
        int meshPort = 7444)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var peerHome = Path.Combine(Path.GetTempPath(), $"intochat-aspire-{name}");
        return builder.AddExecutable(name, "dotnet", Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "os", "IntoChat.Kernel")), ["run", "--project", "IntoChat.Kernel.csproj", "--no-launch-profile"])
            .WithHttpEndpoint(port: httpPort, name: "http", env: "PORT")
            .WithEnvironment("ASPNETCORE_URLS", string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{httpPort}"))
            .WithEnvironment("IntoChatOS__Topology", "local")
            .WithEnvironment("IntoChatOS__Home", peerHome)
            .WithSovereignMesh(meshPort: meshPort)
            .WithEnvironment("IntoChatOS__Software__intochat__assistant__EnableSensitiveTelemetry", builder.ExecutionContext.IsRunMode ? "true" : "false")
            .WithEnvironment("OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT", builder.ExecutionContext.IsRunMode ? "true" : "false")
            .WithOtlpExporter()
            .WithExplicitStart();
    }
}
