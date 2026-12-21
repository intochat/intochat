using System.ClientModel;
using System.Collections.Immutable;
using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Modules.Options;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Modules.AI.Connections;
using IntoChat.OS.Modules.AI.Models.AzureFoundry;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenAI;

namespace IntoChat.OS.Modules.AI.Models;

internal sealed partial class ProviderClientBuilder
{
    internal const int DefaultOpenAiCompatibleMaxOutputTokens = 8_192;

    internal static bool UsesOpenAiCompatibleMaxTokensDefault(AiProvider provider) => provider is
        AiProvider.OpenRouter or
        AiProvider.OpenAICompatible or
        AiProvider.OpenAI or
        AiProvider.XAI or
        AiProvider.AzureFoundry;

    private readonly IServiceProvider? _services;
    private readonly IOptionsMonitor<AIOptions>? _options;
    private readonly IAiCredentials? _credentials;
    private readonly IConfiguration? _configuration;
    private readonly ProviderPublicEndpoints? _publicEndpoints;
    private readonly ILoggerFactory _loggerFactory;
    private readonly AzureFoundryProviderFactory _foundryFactory;
    private readonly LocalRuntimeInventory _inventory;
    private readonly VettedConnect.Resolver? _realtimeResolve;
    private readonly IRealtimeClientProvider? _realtimeProvider;

    internal ProviderClientBuilder(
        IServiceProvider services,
        IOptionsMonitor<AIOptions> options,
        LocalRuntimeInventory inventory,
        AzureFoundryProviderFactory? foundryFactory = null,
        ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(inventory);

        _services = services;
        _options = options;
        _inventory = inventory;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _foundryFactory = foundryFactory ?? new AzureFoundryProviderFactory();
        _realtimeProvider = services.GetService<IRealtimeClientProvider>();
    }

    internal ProviderClientBuilder(
        IAiCredentials credentials,
        IConfiguration configuration,
        LocalRuntimeInventory inventory,
        ProviderPublicEndpoints? publicEndpoints = null,
        ILoggerFactory? loggerFactory = null,
        AzureFoundryProviderFactory? foundryFactory = null,
        VettedConnect.Resolver? realtimeResolve = null,
        IServiceProvider? services = null,
        IRealtimeClientProvider? realtimeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(inventory);

        _services = services;
        _credentials = credentials;
        _configuration = configuration;
        _inventory = inventory;
        _publicEndpoints = publicEndpoints;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _foundryFactory = foundryFactory ?? new AzureFoundryProviderFactory();
        _realtimeResolve = realtimeResolve;
        _realtimeProvider = realtimeProvider ?? services?.GetService<IRealtimeClientProvider>();
    }

    internal IAiCredentials DeploymentCredentials => _credentials ?? _services!.GetRequiredService<IAiCredentials>();
    internal ProviderPublicEndpoints? PublicEndpoints => _publicEndpoints ?? _services?.GetService<ProviderPublicEndpoints>();
    internal IServiceProvider? Services => _services;
    internal LocalRuntimeInventory Inventory => _inventory;
    internal AzureFoundryProviderFactory FoundryFactory => _foundryFactory;
    internal VettedConnect.Resolver? RealtimeResolve => _realtimeResolve;
    internal IRealtimeClientProvider? RealtimeProvider => _realtimeProvider ?? _services?.GetService<IRealtimeClientProvider>();
    internal ILoggerFactory LoggerFactory => _loggerFactory;

    internal bool HasHostChatClient
        => _services?.GetService<IChatClient>() is not null and not RebuildingChatClient;

    internal IAiCredentials CredentialsFor(string? brainId)
        => brainId is not null && BrainScope.IsValidId(brainId) && _services?.GetService<BrainKeyAvailability>() is { } keys
            ? new BrainAwareCredentials(DeploymentCredentials, keys, brainId)
            : DeploymentCredentials;

    internal async Task<ProviderReadiness> ReadReadinessAsync(AIOptions configuration, IAiCredentials credentials, CancellationToken ct)
    {
        var configured = ImmutableHashSet.CreateBuilder<AiProvider>();
        foreach (var provider in LocalRuntimeInventory.CloudChatProviders)
        {
            if (HasHostChatClient && provider is AiProvider.Antigravity or AiProvider.ClaudeCli or AiProvider.CodexCli) { continue; }
            if (await ProviderFactoryRegistry.IsConfiguredAsync(provider, configuration, credentials, ct).ConfigureAwait(false))
            {
                configured.Add(provider);
            }
        }

        var typeSafeReady = await credentials.IsReady(AiIntegrations.TypeSafe.Id, ct).ConfigureAwait(false);
        return new ProviderReadiness(configured.ToImmutable(), typeSafeReady, HasHostChatClient);
    }

    internal async Task<IChatClient> CreateChatClientAsync(string? brainId, ResolvedModel resolved, CancellationToken ct, bool invokesTools = false)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        ModelDecisionPolicy.ValidateRevision(resolved);

        var services = _services ?? throw new InvalidOperationException("Creating chat clients requires an IServiceProvider.");
        _ = services.GetService<ProviderExecutionLimiter>()?.Bound(new ChatOptions { MaxOutputTokens = resolved.MaxOutputTokens });
        if (resolved.Provider == AiProvider.Host) { return ResolveHostChatClient(services, brainId); }
        if (resolved.Provider == AiProvider.Device)
        {
            var (deviceClient, reason) = await _inventory.TryCreateDeviceRouteClientAsync(brainId, resolved, ct).ConfigureAwait(false);
            return deviceClient ?? throw new DeviceUnavailableException(reason ?? "offline");
        }

        var pinned = PinResolvedOptions(await BuildNonHostInnerClientAsync(services, brainId, resolved, ct).ConfigureAwait(false), resolved);
        ct.ThrowIfCancellationRequested();
        return AIClients.BuildChatPipeline(services, !invokesTools || resolved.Capabilities.HasFlag(Abilities.Tools),
            resolved.Provider.ToString(), pinned, resolved.Provider.ToString(), resolved.Model, invokesTools, invokesTools, _loggerFactory);
    }

    internal Task<AudioClientResolution<ISpeechToTextClient>> CreateSpeechToTextResolutionAsync(
        string brain, ModelCard card, string telemetrySource, CancellationToken ct)
        => ProviderMediaClientBuilder.CreateSpeechToTextResolutionAsync(this, brain, card, telemetrySource, ct);

    internal Task<AudioClientResolution<ITextToSpeechClient>> CreateTextToSpeechResolutionAsync(
        string brain, ModelCard card, string telemetrySource, CancellationToken ct)
        => ProviderMediaClientBuilder.CreateTextToSpeechResolutionAsync(this, brain, card, telemetrySource, ct);

    internal Task<RealtimeClientResolution> CreateRealtimeResolutionAsync(
        string brain, ModelCard card, string telemetrySource, CancellationToken ct)
        => ProviderMediaClientBuilder.CreateRealtimeResolutionAsync(this, brain, card, telemetrySource, ct);

    internal AIOptions CurrentOptions()
    {
        if (_options is not null) { return _options.CurrentValue; }
        if (_configuration is null) { return new AIOptions(); }
        var opts = _configuration.GetModuleOptions<AIOptions>(AIModule.ModuleName);
        opts.EgressHost = EgressHosting.HostOf(_configuration);
        return opts;
    }

    private static IChatClient ResolveHostChatClient(IServiceProvider services, string? brainId)
    {
        if (services.GetService<IChatClient>() is { } hostClient) { return new NonDisposingChatClient(hostClient); }
        if (services.GetService<IModelInference>() is { } hostInference) { return new InferenceChatClient(hostInference, null, brainId); }
        throw new NoProviderConfiguredException("No AI provider is configured.");
    }
}
