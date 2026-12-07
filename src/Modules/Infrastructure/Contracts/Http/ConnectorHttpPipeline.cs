using System.Text.Json;
using DigitalBrain.Capabilities.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Infrastructure.Contracts.Http;

/// <summary>
/// Shared HTTP delegating handler that enforces a hard response-body byte budget across all external connectors,
/// replacing per-plugin bounded response wrappers (e.g. GitHub/Linear).
/// </summary>
public sealed class BoundedResponseDelegatingHandler : DelegatingHandler
{
    public const int DefaultMaxBytes = 131_072; // 128 KiB
    private readonly int _maxBytes;
    private readonly bool _ownsInner;

    public BoundedResponseDelegatingHandler(int maxBytes = DefaultMaxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        _maxBytes = maxBytes;
        _ownsInner = true;
    }

    public BoundedResponseDelegatingHandler(HttpMessageHandler inner, bool ownsInner, int maxBytes = DefaultMaxBytes)
        : base(inner)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        _maxBytes = maxBytes;
        _ownsInner = ownsInner;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        try
        {
            if (response.Content.Headers.ContentLength is { } contentLength && contentLength > _maxBytes)
            {
                throw new InvalidOperationException($"External connector response exceeded maximum budget of {_maxBytes} bytes.");
            }

            await response.Content.LoadIntoBufferAsync(_maxBytes, cancellationToken).ConfigureAwait(false);
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    protected override void Dispose(bool disposing) => base.Dispose(disposing && _ownsInner);
}

/// <summary>
/// Unified <see cref="IEgress"/>-compliant HTTP client registration for external service plugins.
/// </summary>
public static class ConnectorHttpHosting
{
    public static IHttpClientBuilder AddConnectorHttpClient(
        this IServiceCollection services,
        string name,
        EgressPolicy policy,
        TimeSpan? timeout = null,
        int maxResponseBytes = BoundedResponseDelegatingHandler.DefaultMaxBytes)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxResponseBytes);

        return services.AddEgressClient(name, policy)
            .ConfigureHttpClient(client => client.Timeout = timeout ?? TimeSpan.FromSeconds(20))
            .AddHttpMessageHandler(() => new BoundedResponseDelegatingHandler(maxResponseBytes));
    }
}

/// <summary>
/// Shared <see cref="JsonElement"/> extraction helpers used across external connector APIs (GitHub, Linear, etc.).
/// </summary>
public static class ConnectorJson
{
    public static string? OptionalString(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object
        && json.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    public static string? NestedString(JsonElement json, string parent, string name) =>
        json.ValueKind == JsonValueKind.Object
        && json.TryGetProperty(parent, out var found)
        && found.ValueKind == JsonValueKind.Object
            ? OptionalString(found, name)
            : null;

    public static DateTimeOffset? Timestamp(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object
        && json.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
        && value.TryGetDateTimeOffset(out var timestamp)
            ? timestamp
            : null;

    public static string[] ExtractDistinctStrings(JsonElement array, string objectPropertyName)
    {
        if (array.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return array.EnumerateArray()
            .Select(item => item.ValueKind == JsonValueKind.String ? item.GetString() : OptionalString(item, objectPropertyName))
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Select(static s => s!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
