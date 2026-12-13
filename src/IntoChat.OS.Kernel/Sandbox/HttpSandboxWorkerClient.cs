using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json.Serialization.Metadata;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Kernel.Sandbox;

/// <summary>
/// AOT-safe HTTP client for communicating with a remote or confined <c>IntoChat.OS.Sandbox</c> worker.
/// Uses the shared source-generated <see cref="SandboxWireJsonContext"/> metadata for all request/response payloads.
/// </summary>
internal sealed class HttpSandboxWorkerClient(
    IHttpClientFactory httpClientFactory,
    IOptions<SandboxOptions> options,
    IServiceProvider services,
    ILogger logger,
    int maxAttempts = HttpSandboxWorkerClient.DefaultMaxAttempts,
    TimeSpan? retryDelay = null) : IDisposable
{
    internal const int DefaultMaxAttempts = 20;

    private readonly int _maxAttempts = Math.Max(1, maxAttempts);
    private readonly TimeSpan _retryDelay = retryDelay ?? TimeSpan.FromMilliseconds(500);
    private readonly ConcurrentDictionary<string, HttpClient> _unixClients = new(StringComparer.Ordinal);
    private int _disposed;

    public Task<DeployAppResponse> DeployAsync(
        string workerBaseUrl,
        DeployAppRequest request,
        CancellationToken cancellationToken = default,
        string? enrollKeyOverride = null)
        => PostAsync(
            workerBaseUrl,
            "/apps/deploy",
            request,
            SandboxWireJsonContext.Default.DeployAppRequest,
            SandboxWireJsonContext.Default.DeployAppResponse,
            enrollKeyOverride,
            cancellationToken);

    public Task<DispatchAppResponse> DispatchAsync(
        string workerBaseUrl,
        DispatchAppRequest request,
        CancellationToken cancellationToken = default,
        string? enrollKeyOverride = null)
        => PostAsync(
            workerBaseUrl,
            "/apps/dispatch",
            request,
            SandboxWireJsonContext.Default.DispatchAppRequest,
            SandboxWireJsonContext.Default.DispatchAppResponse,
            enrollKeyOverride,
            cancellationToken);

    public Task<UnloadAppResponse> UnloadAsync(
        string workerBaseUrl,
        UnloadAppRequest request,
        CancellationToken cancellationToken = default,
        string? enrollKeyOverride = null)
        => PostAsync(
            workerBaseUrl,
            "/apps/unload",
            request,
            SandboxWireJsonContext.Default.UnloadAppRequest,
            SandboxWireJsonContext.Default.UnloadAppResponse,
            enrollKeyOverride,
            cancellationToken);

    internal string? ResolveKernelCallbackUrl()
    {
        if (!string.IsNullOrWhiteSpace(options.Value.KernelCallbackUrl))
        {
            return options.Value.KernelCallbackUrl.Trim().TrimEnd('/');
        }

        // In external container mode, the container orchestrator (Aspire / compose) supplies
        // SANDBOX_KERNEL_URL pointing to the container-reachable tunnel endpoint; overriding it
        // with Kernel's internal loopback Kestrel address breaks callbacks from Linux containers.
        if (!string.IsNullOrWhiteSpace(options.Value.Url))
        {
            return null;
        }

        if (services.GetService<SandboxEdgeUnixSocketHost>() is { ActiveUnixCallbackUri: { Length: > 0 } edgeUdsUri })
        {
            return edgeUdsUri;
        }

        var server = services.GetService<IServer>();
        var addresses = server?.Features.Get<IServerAddressesFeature>()?.Addresses;
        if (addresses is not null)
        {
            foreach (var raw in addresses)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                if (UnixSocketReadinessProbe.TryExtractSocketPath(raw, out var udsPath))
                {
                    return UnixSocketReadinessProbe.ToUnixUri(udsPath);
                }

                var normalized = raw
                    .Replace("://0.0.0.0:", "://127.0.0.1:", StringComparison.Ordinal)
                    .Replace("://[::]:", "://127.0.0.1:", StringComparison.Ordinal)
                    .Replace("://+:", "://127.0.0.1:", StringComparison.Ordinal)
                    .Replace("://*:", "://127.0.0.1:", StringComparison.Ordinal);

                if (Uri.TryCreate(normalized, UriKind.Absolute, out var uri)
                    && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                    && uri.Port > 0)
                {
                    return uri.ToString().TrimEnd('/');
                }
            }
        }

        return null;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        foreach (var pair in _unixClients)
        {
            if (_unixClients.TryRemove(pair.Key, out var client))
            {
                client.Dispose();
            }
        }
    }

    private (HttpClient Client, Uri Endpoint) ResolveClientAndEndpoint(string workerBaseUrl, string path)
    {
        if (UnixSocketReadinessProbe.TryExtractSocketPath(workerBaseUrl, out var socketPath))
        {
            var client = _unixClients.GetOrAdd(socketPath, UnixSocketReadinessProbe.CreateUnixHttpClient);
            return (client, new Uri("http://localhost" + path, UriKind.Absolute));
        }

        return (
            httpClientFactory.CreateClient("SandboxWorker"),
            new Uri(workerBaseUrl.TrimEnd('/') + path, UriKind.Absolute));
    }

    private async Task<TResponse> PostAsync<TRequest, TResponse>(
        string workerBaseUrl,
        string path,
        TRequest payload,
        JsonTypeInfo<TRequest> requestTypeInfo,
        JsonTypeInfo<TResponse> responseTypeInfo,
        string? enrollKeyOverride,
        CancellationToken cancellationToken)
    {
        var (client, endpoint) = ResolveClientAndEndpoint(workerBaseUrl, path);
        var effectiveEnrollKey = enrollKeyOverride ?? options.Value.EnrollKey;

        for (var attempt = 1; ; attempt++)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = JsonContent.Create(payload, requestTypeInfo),
            };

            if (!string.IsNullOrWhiteSpace(effectiveEnrollKey))
            {
                message.Headers.TryAddWithoutValidation("X-Sandbox-Enroll-Key", effectiveEnrollKey);
            }

            HttpResponseMessage response;
            try
            {
                response = await client.SendAsync(message, cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException error) when (attempt < _maxAttempts && !cancellationToken.IsCancellationRequested)
            {
                logger.LogDebug(
                    error,
                    "Sandbox worker '{Path}' not reachable yet (attempt {Attempt}/{MaxAttempts}); retrying.",
                    path,
                    attempt,
                    _maxAttempts);
                await Task.Delay(_retryDelay, cancellationToken).ConfigureAwait(false);
                continue;
            }

            using (response)
            {
                if (!response.IsSuccessStatusCode)
                {
                    var detail = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    throw new InvalidOperationException(
                        $"Sandbox worker '{path}' returned {(int)response.StatusCode} ({response.ReasonPhrase}): {detail}");
                }

                var parsed = await response.Content.ReadFromJsonAsync(responseTypeInfo, cancellationToken)
                    .ConfigureAwait(false);
                return parsed ?? throw new InvalidOperationException($"Sandbox worker '{path}' returned an empty body.");
            }
        }
    }
}
