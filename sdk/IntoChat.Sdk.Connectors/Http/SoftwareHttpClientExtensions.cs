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
}

public sealed record SecretHeaderBinding(string HeaderName, string SecretKey, string? Scheme = null)
{
    public static SecretHeaderBinding Bearer(string secretKey) => new("Authorization", secretKey, "Bearer");
    public static SecretHeaderBinding Header(string headerName, string secretKey) => new(headerName, secretKey);
    public static SecretHeaderBinding Slot(string secretKey) => new("X-IntoChat-Secret-Slot", secretKey);
    public static SecretHeaderBinding DeviceLink(string slotName) => new("X-IntoChat-Device-Token", slotName);
}

internal sealed class SecretSlotAuthHandler(SecretHeaderBinding binding, ICallerAmbient? callerAmbient = null) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!request.Headers.Contains(binding.HeaderName))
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
    public static IHttpClientBuilder AddSoftwareHttpClient(
        this IServiceCollection services,
        string name,
        EgressPolicy policy,
        SecretHeaderBinding? auth = null,
        HttpResilienceProfile resilience = HttpResilienceProfile.Standard,
        Action<HttpClient>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(policy);

        var builder = services.AddEgressClient(name, policy)
            .ConfigureHttpClient(client =>
            {
                client.Timeout = resilience == HttpResilienceProfile.Streaming
                    ? Timeout.InfiniteTimeSpan
                    : HostBoundHttp.Timeout;
                configure?.Invoke(client);
            });

        return AttachPipeline(builder, auth, resilience);
    }

    public static IHttpClientBuilder AddSoftwareHttpClient<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TClient>(
        this IServiceCollection services,
        SoftwareId owner,
        EgressPolicy policy,
        SecretHeaderBinding? auth = null,
        HttpResilienceProfile resilience = HttpResilienceProfile.Standard,
        Action<HttpClient>? configure = null)
        where TClient : class
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(policy);

        var builder = services.AddHttpClient<TClient>($"{owner.FullName}:{typeof(TClient).Name}", client =>
            {
                client.Timeout = resilience == HttpResilienceProfile.Streaming
                    ? Timeout.InfiniteTimeSpan
                    : HostBoundHttp.Timeout;
                configure?.Invoke(client);
            })
            .WithEgress(policy);

        return AttachPipeline(builder, auth, resilience);
    }

    public static IHttpClientBuilder AddSoftwareHttpClient<TClient, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>(
        this IServiceCollection services,
        SoftwareId owner,
        EgressPolicy policy,
        SecretHeaderBinding? auth = null,
        HttpResilienceProfile resilience = HttpResilienceProfile.Standard,
        Action<HttpClient>? configure = null)
        where TClient : class
        where TImplementation : class, TClient
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(policy);

        var builder = services.AddHttpClient<TClient, TImplementation>($"{owner.FullName}:{typeof(TImplementation).Name}", client =>
            {
                client.Timeout = resilience == HttpResilienceProfile.Streaming
                    ? Timeout.InfiniteTimeSpan
                    : HostBoundHttp.Timeout;
                configure?.Invoke(client);
            })
            .WithEgress(policy);

        return AttachPipeline(builder, auth, resilience);
    }

    private static IHttpClientBuilder AttachPipeline(
        IHttpClientBuilder builder,
        SecretHeaderBinding? auth,
        HttpResilienceProfile resilience)
    {
        if (auth is not null)
        {
            builder.AddHttpMessageHandler(sp => new SecretSlotAuthHandler(auth, sp.GetService<ICallerAmbient>()));
        }

        builder.AddHttpMessageHandler(() => new PollyHttpResilienceHandler(resilience));
        return builder;
    }
}
