using System.Collections.Immutable;
using IntoChat.Brains;
using IntoChat.Capabilities.Http;
using IntoChat.Host.Http;
using IntoChat.Modules.AI.Models.AzureFoundry;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Options;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.Modules.AI.Models;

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
    private readonly IOptionsMonitor<AiRuntimeOptions>? _options;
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
        IOptionsMonitor<AiRuntimeOptions> options,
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

    internal async Task<ProviderReadiness> ReadReadinessAsync(IAiCredentials credentials, CancellationToken ct)
    {
        var configured = ImmutableHashSet.CreateBuilder<AiProvider>();
        foreach (var provider in LocalRuntimeInventory.CloudChatProviders)
        {
            if (HasHostChatClient && provider is AiProvider.Antigravity or AiProvider.ClaudeCli or AiProvider.CodexCli) { continue; }
            if (await ProviderFactoryRegistry.IsConfiguredAsync(provider, credentials, ct).ConfigureAwait(false))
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
        if (resolved.Provider == AiProvider.Host) { return ResolveHostChatClient(services, brainId); }
        if (resolved.Provider == AiProvider.Device)
        {
            var (deviceClient, reason) = await _inventory.TryCreateDeviceRouteClientAsync(brainId, resolved, ct).ConfigureAwait(false);
            return deviceClient ?? throw new DeviceUnavailableException(reason ?? "offline");
        }

        var pinned = PinResolvedOptions(await BuildNonHostInnerClientAsync(services, brainId, resolved, ct).ConfigureAwait(false), resolved);
        ct.ThrowIfCancellationRequested();
        var needsToolRecovery = resolved.Provider is AiProvider.ClaudeCli or AiProvider.CodexCli;
        return BuildChatPipeline(services, !invokesTools || resolved.Capabilities.HasFlag(Abilities.Tools),
            resolved.Provider.ToString(), pinned, invokesTools, invokesTools, needsToolRecovery, _loggerFactory);
    }

    internal static IChatClient BuildChatPipeline(
        IServiceProvider provider,
        bool supportsTools,
        string telemetryName,
        IChatClient innerClient,
        bool rejectUnsupportedTools = false,
        bool useFunctionInvocation = true,
        bool useToolCallRecovery = false,
        ILoggerFactory? loggerFactory = null)
    {
        var configuration = provider.GetService<IOptions<AiRuntimeOptions>>()?.Value;
        var resolvedLoggerFactory = loggerFactory ?? provider.GetService<ILoggerFactory>() ?? global::Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance;
        var pipeline = new ChatClientBuilder(innerClient);
        if (!supportsTools)
        {
            pipeline = pipeline.Use(async (messages, options, next, cancellationToken) =>
            {
                if (options?.Tools is { Count: > 0 })
                {
                    if (rejectUnsupportedTools) { throw new InvalidOperationException("The pinned model does not declare tool support."); }
                    options = options.Clone();
                    options.Tools = null;
                    options.ToolMode = null;
                }
                await next(messages, options, cancellationToken).ConfigureAwait(false);
            });
        }
        if (useToolCallRecovery) { pipeline = pipeline.Use(inner => new Agents.ToolCallRecoveryChatClient(inner)); }
        if (useFunctionInvocation) { pipeline = pipeline.UseFunctionInvocation(); }
        return pipeline
            .UseOpenTelemetry(
                loggerFactory: resolvedLoggerFactory,
                sourceName: $"IntoChat.Modules.AI.{telemetryName}",
                configure: t => t.EnableSensitiveData = configuration?.EnableSensitiveTelemetry ?? false)
            .Build(provider);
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

    internal AiRuntimeOptions CurrentOptions()
    {
        if (_options is not null) { return _options.CurrentValue; }
        if (_configuration is null) { return new AiRuntimeOptions(); }
        return _configuration.GetModuleOptions<AiRuntimeOptions>(AIModule.ModuleName);
    }

    internal EgressHost CurrentEgressHost()
        => _services?.GetService<EgressHost>()
            ?? (_configuration is not null ? EgressHosting.HostOf(_configuration) : EgressHost.Hosted);

    private static IChatClient ResolveHostChatClient(IServiceProvider services, string? brainId)
    {
        if (services.GetService<IChatClient>() is { } hostClient) { return new NonDisposingChatClient(hostClient); }
        if (services.GetService<IModelInference>() is { } hostInference) { return new InferenceChatClient(hostInference, null, brainId); }
        throw new NoProviderConfiguredException("No AI provider is configured.");
    }
}
