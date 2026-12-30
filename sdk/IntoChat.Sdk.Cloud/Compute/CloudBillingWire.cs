using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Sdk.Cloud.Link;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Sdk.Cloud.Compute;

public sealed record CloudAccountUsageWire(
    string AccountId,
    string Tier,
    string SubscriptionStatus,
    long UsedMicros,
    long MonthlyAllowanceMicros,
    long RemainingMicros,
    bool SoftWarningReached,
    bool HardStopReached,
    DateTimeOffset PeriodStart,
    DateTimeOffset? CurrentPeriodEnd = null,
    bool HasBillingCustomer = false);

public sealed record CreateBillingCheckoutRequestWire(
    string Tier = "pro",
    string? SuccessUrl = null,
    string? CancelUrl = null);

public sealed record CreateBillingCheckoutResponseWire(
    string CheckoutUrl,
    string SessionId,
    string Tier);

public sealed record CreateBillingPortalRequestWire(
    string? ReturnUrl = null);

public sealed record CreateBillingPortalResponseWire(
    string PortalUrl);

public sealed record CloudBillingErrorWire(
    string Error,
    string? Code = null,
    string? UpgradeUrl = null,
    string? BillingAction = null);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(CloudAccountUsageWire))]
[JsonSerializable(typeof(CreateBillingCheckoutRequestWire))]
[JsonSerializable(typeof(CreateBillingCheckoutResponseWire))]
[JsonSerializable(typeof(CreateBillingPortalRequestWire))]
[JsonSerializable(typeof(CreateBillingPortalResponseWire))]
[JsonSerializable(typeof(CloudBillingErrorWire))]
public sealed partial class CloudBillingJsonContext : JsonSerializerContext;

public interface ICloudBillingClient
{
    ValueTask<CloudAccountUsageWire?> GetUsageAsync(CancellationToken ct = default);

    ValueTask<CreateBillingCheckoutResponseWire?> CreateCheckoutSessionAsync(
        string tier,
        string? successUrl = null,
        string? cancelUrl = null,
        CancellationToken ct = default);

    ValueTask<CreateBillingPortalResponseWire?> CreatePortalSessionAsync(
        string? returnUrl = null,
        CancellationToken ct = default);
}

public sealed class HttpCloudBillingClient : ICloudBillingClient, IDisposable
{
    public const string HttpClientName = "intochat.cloud.billing";

    private readonly IDeviceLinkCredentialsProvider? _credentials;
    private readonly IConfiguration? _configuration;
    private readonly HttpClient? _injectedHttpClient;
    private readonly IHttpClientFactory? _httpClientFactory;

    [ActivatorUtilitiesConstructor]
    public HttpCloudBillingClient(
        IDeviceLinkCredentialsProvider? credentials = null,
        IConfiguration? configuration = null,
        IHttpClientFactory? httpClientFactory = null,
        HttpClient? httpClient = null)
    {
        _credentials = credentials;
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
        _injectedHttpClient = httpClient;
    }

    public async ValueTask<CloudAccountUsageWire?> GetUsageAsync(CancellationToken ct = default)
    {
        var baseUri = ResolveBaseUri();
        if (baseUri is null)
        {
            return null;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, "billing/v1/usage"));
            if (!await TryAuthorizeAsync(request, ct).ConfigureAwait(false))
            {
                return null;
            }

            using var response = await GetHttpClient().SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return await response.Content
                .ReadFromJsonAsync(CloudBillingJsonContext.Default.CloudAccountUsageWire, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    public async ValueTask<CreateBillingCheckoutResponseWire?> CreateCheckoutSessionAsync(
        string tier,
        string? successUrl = null,
        string? cancelUrl = null,
        CancellationToken ct = default)
    {
        var baseUri = ResolveBaseUri();
        if (baseUri is null)
        {
            return null;
        }

        var normalizedTier = string.IsNullOrWhiteSpace(tier) ? "pro" : tier.Trim().ToLowerInvariant();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "billing/v1/checkout"))
            {
                Content = JsonContent.Create(
                    new CreateBillingCheckoutRequestWire(normalizedTier, successUrl, cancelUrl),
                    CloudBillingJsonContext.Default.CreateBillingCheckoutRequestWire),
            };
            if (!await TryAuthorizeAsync(request, ct).ConfigureAwait(false))
            {
                return null;
            }

            using var response = await GetHttpClient().SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return await response.Content
                .ReadFromJsonAsync(CloudBillingJsonContext.Default.CreateBillingCheckoutResponseWire, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    public async ValueTask<CreateBillingPortalResponseWire?> CreatePortalSessionAsync(
        string? returnUrl = null,
        CancellationToken ct = default)
    {
        var baseUri = ResolveBaseUri();
        if (baseUri is null)
        {
            return null;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "billing/v1/portal"))
            {
                Content = JsonContent.Create(
                    new CreateBillingPortalRequestWire(returnUrl),
                    CloudBillingJsonContext.Default.CreateBillingPortalRequestWire),
            };
            if (!await TryAuthorizeAsync(request, ct).ConfigureAwait(false))
            {
                return null;
            }

            using var response = await GetHttpClient().SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return await response.Content
                .ReadFromJsonAsync(CloudBillingJsonContext.Default.CreateBillingPortalResponseWire, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    public void Dispose() { }

    private HttpClient GetHttpClient()
        => _injectedHttpClient
            ?? _httpClientFactory?.CreateClient(HttpClientName)
            ?? throw new InvalidOperationException("HttpCloudBillingClient requires IHttpClientFactory or HttpClient.");

    private Uri? ResolveBaseUri()
    {
        var uri = _credentials?.TryGetServerUri();
        if (uri is null)
        {
            var raw = _configuration?["IntoChatOS:Cloud:BaseUrl"]
                ?? _configuration?["IntoChatOS:Cloud:ComputeBaseUrl"];
            if (!string.IsNullOrWhiteSpace(raw)
                && Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var parsed)
                && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps))
            {
                uri = parsed;
            }
        }

        if (uri is null)
        {
            return null;
        }

        var normalized = uri.AbsoluteUri.EndsWith('/') ? uri.AbsoluteUri : uri.AbsoluteUri + "/";
        return new Uri(normalized, UriKind.Absolute);
    }

    private async ValueTask<bool> TryAuthorizeAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (_credentials is not null
            && await _credentials.TryAuthorizeRequestAsync(request, ct).ConfigureAwait(false))
        {
            return true;
        }

        var token = _configuration?["IntoChatOS:Cloud:EntitlementToken"]
            ?? _configuration?["IntoChatOS:Cloud:SessionToken"];
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
            return true;
        }

        return false;
    }
}
