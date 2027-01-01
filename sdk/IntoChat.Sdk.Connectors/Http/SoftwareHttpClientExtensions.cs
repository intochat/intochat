using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Headers;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using Microsoft.Extensions.DependencyInjection;
using Polly;
using Polly.Retry;

namespace IntoChat.Sdk.Connectors.Http;

public enum HttpResilienceProfile
{
    Standard = 0,
    Streaming = 1,
    None = 2,
}

public interface IConnectionTokenProvider
{
    ValueTask<string?> ResolveAccessTokenAsync(
        BrainId brain,
        string connectorId,
        string[]? requiredScopes,
        bool forceRefresh,
        CancellationToken ct = default);
}

public sealed record SecretHeaderBinding(
    string HeaderName,
    string SecretKey,
    string? Scheme = null,
    string? ConnectorId = null,
    string[]? RequiredScopes = null)
{
    public bool IsConnection => !string.IsNullOrWhiteSpace(ConnectorId);

    public static SecretHeaderBinding Bearer(string secretKey) => new("Authorization", secretKey, "Bearer");
    public static SecretHeaderBinding Header(string headerName, string secretKey) => new(headerName, secretKey);
    public static SecretHeaderBinding Slot(string secretKey) => new("X-IntoChat-Secret-Slot", secretKey);
    public static SecretHeaderBinding DeviceLink(string slotName) => new("X-IntoChat-Device-Token", slotName);
    public static SecretHeaderBinding Connection(string connectorId, string[]? requiredScopes = null)
        => new("Authorization", $"connection:{connectorId}", "Bearer", connectorId, requiredScopes);
}

internal sealed class AllowedEgressSniHandler(IReadOnlyList<string> allowedSniHosts) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Options.Set(SoftwareHttpClientExtensions.AllowedEgressSniHostsOptionKey, allowedSniHosts);
        return base.SendAsync(request, cancellationToken);
    }
}

internal sealed class ConnectionOAuthDelegatingHandler(
    SecretHeaderBinding binding,
    IConnectionTokenProvider? tokenProvider = null,
    ICallerAmbient? callerAmbient = null) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var brainId = callerAmbient?.Current?.Brain ?? new BrainId("owner");
        if (tokenProvider is not null && !string.IsNullOrWhiteSpace(binding.ConnectorId))
        {
            var token = await tokenProvider
                .ResolveAccessTokenAsync(brainId, binding.ConnectorId, binding.RequiredScopes, forceRefresh: false, cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                var refreshed = await tokenProvider
                    .ResolveAccessTokenAsync(brainId, binding.ConnectorId, binding.RequiredScopes, forceRefresh: true, cancellationToken)
                    .ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(refreshed))
                {
                    response.Dispose();
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", refreshed);
                    return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
                }
            }

            return response;
        }

        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SecretSlotAuthHandler(SecretHeaderBinding binding, ICallerAmbient? callerAmbient = null) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // Never send Ring-0 secret slots over cleartext non-loopback HTTP (e.g., private LAN Spark clusters).
        var transportPermitsSecret = request.RequestUri is null
            || string.Equals(request.RequestUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || request.RequestUri.IsLoopback;

        if (transportPermitsSecret && !request.Headers.Contains(binding.HeaderName))
        {
            var brain = callerAmbient?.Current?.Brain.Value;
            if (string.IsNullOrWhiteSpace(brain)) { brain = "owner"; }
            var secretUri = $"secret://{brain}/{binding.SecretKey}";
            if (string.Equals(binding.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secretUri);
            }
            else
            {
                _ = request.Headers.TryAddWithoutValidation(binding.HeaderName, secretUri);
            }
        }

        return base.SendAsync(request, cancellationToken);
    }
}

internal sealed class PollyHttpResilienceHandler : DelegatingHandler
{
    private readonly ResiliencePipeline<HttpResponseMessage> _pipeline;

    public PollyHttpResilienceHandler(HttpResilienceProfile profile)
    {
        _pipeline = new ResiliencePipelineBuilder<HttpResponseMessage>()
            .AddRetry(new RetryStrategyOptions<HttpResponseMessage>
            {
                MaxRetryAttempts = 2,
                Delay = TimeSpan.FromMilliseconds(200),
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                ShouldHandle = args => ValueTask.FromResult(ShouldRetry(args.Outcome, profile)),
                OnRetry = args =>
                {
                    args.Outcome.Result?.Dispose();
                    return ValueTask.CompletedTask;
                },
            })
            .Build();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => await _pipeline.ExecuteAsync(
            async ct => await base.SendAsync(request, ct).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);

    private static bool ShouldRetry(Outcome<HttpResponseMessage> outcome, HttpResilienceProfile profile)
    {
        if (outcome.Exception is HttpRequestException)
        {
            return true;
        }

        if (outcome.Result is not { } response)
        {
            return false;
        }

        if (profile == HttpResilienceProfile.Streaming && response.RequestMessage?.Method != HttpMethod.Get)
        {
            return false;
        }

        return response.StatusCode is HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;
    }
}

public static class SoftwareHttpClientExtensions
{
    public static readonly HttpRequestOptionsKey<IReadOnlyList<string>> AllowedEgressSniHostsOptionKey =
        new("IntoChat.AllowedEgressSniHosts");

    public static IHttpClientBuilder AddSoftwareHttpClient(
        this IServiceCollection services,
        string name,
        EgressPolicy policy,
        SecretHeaderBinding? auth = null,
        HttpResilienceProfile resilience = HttpResilienceProfile.Standard,
        Action<HttpClient>? configure = null,
        IReadOnlyList<string>? allowedSniHosts = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(policy);

        var builder = services.AddEgressClient(name, policy)
            .ConfigureHttpClient(client =>
            {
                client.Timeout = resilience is HttpResilienceProfile.Streaming or HttpResilienceProfile.None
                    ? Timeout.InfiniteTimeSpan
                    : HostBoundHttp.Timeout;
                configure?.Invoke(client);
            });

        return AttachPipeline(builder, auth, resilience, allowedSniHosts);
    }

    public static IHttpClientBuilder AddSoftwareHttpClient<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TClient>(
        this IServiceCollection services,
        SoftwareId owner,
        EgressPolicy policy,
        SecretHeaderBinding? auth = null,
        HttpResilienceProfile resilience = HttpResilienceProfile.Standard,
        Action<HttpClient>? configure = null,
        IReadOnlyList<string>? allowedSniHosts = null)
        where TClient : class
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(policy);

        var builder = services.AddHttpClient<TClient>($"{owner.FullName}:{typeof(TClient).Name}", client =>
            {
                client.Timeout = resilience is HttpResilienceProfile.Streaming or HttpResilienceProfile.None
                    ? Timeout.InfiniteTimeSpan
                    : HostBoundHttp.Timeout;
                configure?.Invoke(client);
            })
            .WithEgress(policy);

        return AttachPipeline(builder, auth, resilience, allowedSniHosts);
    }

    public static IHttpClientBuilder AddSoftwareHttpClient<TClient, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>(
        this IServiceCollection services,
        SoftwareId owner,
        EgressPolicy policy,
        SecretHeaderBinding? auth = null,
        HttpResilienceProfile resilience = HttpResilienceProfile.Standard,
        Action<HttpClient>? configure = null,
        IReadOnlyList<string>? allowedSniHosts = null)
        where TClient : class
        where TImplementation : class, TClient
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(policy);

        var builder = services.AddHttpClient<TClient, TImplementation>($"{owner.FullName}:{typeof(TImplementation).Name}", client =>
            {
                client.Timeout = resilience is HttpResilienceProfile.Streaming or HttpResilienceProfile.None
                    ? Timeout.InfiniteTimeSpan
                    : HostBoundHttp.Timeout;
                configure?.Invoke(client);
            })
            .WithEgress(policy);

        return AttachPipeline(builder, auth, resilience, allowedSniHosts);
    }

    private static IHttpClientBuilder AttachPipeline(
        IHttpClientBuilder builder,
        SecretHeaderBinding? auth,
        HttpResilienceProfile resilience,
        IReadOnlyList<string>? allowedSniHosts)
    {
        if (allowedSniHosts is { Count: > 0 })
        {
            builder.AddHttpMessageHandler(() => new AllowedEgressSniHandler(allowedSniHosts));
        }

        if (auth is not null)
        {
            builder.ConfigurePrimaryHttpMessageHandler(static () => new SocketsHttpHandler { AllowAutoRedirect = false });
            if (auth.IsConnection)
            {
                builder.AddHttpMessageHandler(sp => new ConnectionOAuthDelegatingHandler(
                    auth,
                    sp.GetService<IConnectionTokenProvider>(),
                    sp.GetService<ICallerAmbient>()));
            }
            else
            {
                builder.AddHttpMessageHandler(sp => new SecretSlotAuthHandler(auth, sp.GetService<ICallerAmbient>()));
            }
        }

        if (resilience != HttpResilienceProfile.None)
        {
            builder.AddHttpMessageHandler(() => new PollyHttpResilienceHandler(resilience));
        }

        return builder;
    }
}
