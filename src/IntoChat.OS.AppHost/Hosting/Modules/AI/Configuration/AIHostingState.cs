using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices.Aspire.Hosting;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.AI.Aspire.Hosting;

internal sealed class AIHostingState(
    IntoChatOSBuilder brain,
    IResourceBuilder<IntoChatOSModuleResource> module) : IntoChatOSModuleProjection
{
    internal const string OllamaImageTag = "0.40.6";

    private static readonly Lazy<bool> NvidiaGpuAvailable = new(static () => NvidiaSmi.Query().Length > 0);
    private readonly HashSet<ModelId> _models = [];
    private readonly HashSet<AiProvider> _requestedProviders = [];
    private readonly Dictionary<ModelId, IResourceBuilder<OllamaModelResource>> _ollamaModels = [];
    private readonly Dictionary<(Where Map, ModelRole Role), ModelId> _roles = [];
    private IResourceBuilder<OllamaResource>? _ollama;

    internal bool EnableSensitiveData { get; set; }
    internal string? Reasoning { get; set; }
    internal string? AzureFoundryEndpoint { get; set; }

    internal void AddModel(ModelCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (!_models.Add(card.Id))
        {
            return;
        }

        _requestedProviders.Add(card.Provider);
        if (card.Provider == AiProvider.Ollama)
        {
            _ollamaModels[card.Id] = EnsureOllama().AddModel(brain.ResourceName(OllamaResourceName(card.Id.Value)), card.Id.Value);
        }
    }

    internal void SetRoles(AIRoleOptions roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        var map = roles.ToRoleMap();
        foreach (var (role, id) in map.Device)
        {
            _roles[(Where.Device, role)] = id;
        }

        foreach (var (role, id) in map.Cloud)
        {
            _roles[(Where.Cloud, role)] = id;
            if (KnownModels.Find(id.Value) is { } card)
            {
                _requestedProviders.Add(card.Provider);
            }
        }
    }

    public override void Apply<TResource>(IResourceBuilder<TResource> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ApplyTelemetryAndModels(builder);
        ApplyAiSettings(builder);
        ApplyKeyedProviderSecrets(builder);
        foreach (var ((where, role), modelId) in _roles)
        {
            builder.WithEnvironment(ModuleConfiguration.EnvironmentName(AIKeys.Role(where, role)), modelId.Value);
        }
    }

    internal IResourceBuilder<OllamaModelResource> AddOllamaBackingModel(string id)
        => EnsureOllama().AddModel(brain.ResourceName(OllamaResourceName(id)), id);

    internal IResourceBuilder<OllamaResource> EnsureOllama()
        => _ollama ??= AddOllama();

    internal static bool IsHostOllamaListening(string endpoint)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
        {
            return false;
        }

        // On Windows, TcpClient.ConnectAsync("localhost", port) attempts IPv6 ::1 first and can
        // exceed a short timeout before falling back to 127.0.0.1 where native Ollama listens.
        var host = string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            ? System.Net.IPAddress.Loopback.ToString()
            : uri.Host;

        try
        {
            using var tcp = new System.Net.Sockets.TcpClient();
            return tcp.ConnectAsync(host, uri.Port).Wait(TimeSpan.FromMilliseconds(500)) && tcp.Connected;
        }
        catch (Exception error) when (error is System.Net.Sockets.SocketException or AggregateException or ObjectDisposedException)
        {
            return false;
        }
    }

    private void ApplyTelemetryAndModels<TResource>(IResourceBuilder<TResource> builder) where TResource : IResourceWithEnvironment
    {
        var sensitiveFlag = EnableSensitiveData ? "true" : "false";
        builder.WithEnvironment(AIHostingExtensions.EnableSensitiveDataEnvironmentKey, sensitiveFlag)
            .WithEnvironment("OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT", sensitiveFlag);
        if (_ollama is not null && _ollamaModels.Count == 0)
        {
            builder.WithAnnotation(new WaitAnnotation(_ollama.Resource, WaitType.WaitUntilHealthy, exitCode: 0))
                .WithEnvironment(ModuleConfiguration.EnvironmentName(DevicesHostingExtensions.OllamaEndpointKey), _ollama.Resource.UriExpression);
        }

        foreach (var (modelId, resource) in _ollamaModels)
        {
            builder.WithAnnotation(new WaitAnnotation(resource.Resource, WaitType.WaitUntilHealthy, exitCode: 0))
                .WithEnvironment(ModuleConfiguration.EnvironmentName(DevicesHostingExtensions.OllamaEndpointKey), resource.Resource.Parent.UriExpression)
                .WithEnvironment(ModuleConfiguration.EnvironmentName(AIKeys.OllamaModels, $"{modelId.Value}:Model"), resource.Resource.ModelName);
        }
    }

    private void ApplyAiSettings<TResource>(IResourceBuilder<TResource> builder) where TResource : IResourceWithEnvironment
    {
        if (!string.IsNullOrWhiteSpace(Reasoning))
        {
            builder.WithEnvironment(ModuleConfiguration.EnvironmentName(ModuleConfiguration.ModuleOptionsSection("ai"), nameof(AIOptions.Reasoning)), Reasoning.Trim());
        }

        if (!string.IsNullOrWhiteSpace(AzureFoundryEndpoint))
        {
            builder.WithEnvironment(ModuleConfiguration.EnvironmentName(AIKeys.AzureFoundryEndpoint), AzureFoundryEndpoint.Trim());
        }
    }

    private void ApplyKeyedProviderSecrets<TResource>(IResourceBuilder<TResource> builder) where TResource : IResourceWithEnvironment
    {
        var isPublish = brain.ApplicationBuilder.ExecutionContext.IsPublishMode;
        (AiProvider Provider, string Id)[] keyedProviders = [(AiProvider.OpenAI, "openai"), (AiProvider.OpenRouter, "openrouter")];
        foreach (var (provider, providerId) in keyedProviders)
        {
            if (isPublish && !_requestedProviders.Contains(provider))
            {
                continue;
            }

            var param = brain.ApplicationBuilder.AddOptionalParameter($"{providerId}-api-key", secret: true);
            builder.WithEnvironment(ModuleConfiguration.EnvironmentName(IntegrationSchema.Key(providerId, "ApiKey")), param);
            if (providerId == "openai")
            {
                builder.WithEnvironment("OpenAI__ApiKey", param);
            }
        }
    }

    private static string OllamaResourceName(string id)
        => id.ToLowerInvariant().Replace(':', '-').Replace('.', '-').Replace('/', '-');

    private IResourceBuilder<OllamaResource> AddOllama()
    {
        var ollama = brain.ApplicationBuilder
            .AddOllama(brain.ChildName("ai", "ollama", brain.ResourceName("ollama")))
            .WithImageTag(OllamaImageTag);
        if (NvidiaGpuAvailable.Value)
        {
            ollama = ollama.WithGPUSupport();
        }

        return OllamaContainerOptions.Bind(brain.ApplicationBuilder.Configuration).ApplyTo(ollama)
            .WithEndpoint("http", static e => e.Port = 11434)
            .WithDataVolume(ResourceNames.LegacyDataVolume(brain.ApplicationBuilder, ResourceNames.LegacyResource("ollama"), suffix: "ollama"))
            .WithLifetime(ContainerLifetime.Persistent)
            .WithLegacyContainerCleanup(brain.ApplicationBuilder)
            .WithOpenWebUI(static openwebui => openwebui.WithLifetime(ContainerLifetime.Persistent))
            .WithParentRelationship(module);
    }
}

internal sealed class VoiceToTextHostingState(IntoChatOSBuilder brain) : IntoChatOSModuleProjection
{
    private ModelCard? _card;

    internal void SetModel(ModelCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (_card is not null && _card.Id != card.Id)
        {
            throw new InvalidOperationException($"Voice-to-text is already configured on brain '{brain.Name}' as '{_card.Id}'. Configure ModelRole.Hear once.");
        }

        _card = card;
    }

    public override void Apply<TResource>(IResourceBuilder<TResource> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (_card is null || _card.Where != Where.Device) { return; }

        var config = brain.ApplicationBuilder.Configuration;
        var devicesSection = ModuleConfiguration.ModuleSection("devices");
        if (!LocalRunDefaults.IsEnabled(config, "devices") || config.GetValue<bool>(devicesSection + ":ReplaceOptions")) { return; }

        var modelId = _card.Id.Value;
        var prefix = ModuleConfiguration.EnvironmentName(DevicesHostingExtensions.PrefetchSectionKey) + "__";
        builder.WithEnvironment(context => AppendPrefetchModel(context.EnvironmentVariables, prefix, modelId));
    }

    private static void AppendPrefetchModel(IDictionary<string, object> environmentVariables, string prefix, string modelId)
    {
        if (environmentVariables.Any(kv => kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && string.Equals(kv.Value?.ToString(), modelId, StringComparison.OrdinalIgnoreCase))) { return; }

        var index = 0;
        while (environmentVariables.ContainsKey($"{prefix}{index}")) { index++; }
        environmentVariables[$"{prefix}{index}"] = modelId;
    }
}
