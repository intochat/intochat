using System.Collections.Concurrent;
using System.Net;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Secrets;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed record SlotProxyApiRoute(
    string HostKey,
    Uri UpstreamBaseUri,
    VaultSecretRef SecretRef,
    string HeaderName = "Authorization",
    string HeaderValuePrefix = "Bearer ");

/// <summary>
/// Bridges human-presence <see cref="ICredentialVault"/> (<see cref="CredentialVaultProvider.PinVault"/>)
/// credentials to compartment slots without ever exposing plaintext tokens inside slot environment variables
/// or slot filesystems:
/// <list type="bullet">
/// <item>Unlocks Git/GitHub `:3129` reverse proxy credentials in orchestrator daemon RAM via <c>auth_unlock</c>.</item>
/// <item>Runs a host-gateway token-injecting reverse proxy for non-GitHub HTTPS APIs (such as <c>openrouter.ai</c>).</item>
/// </list>
/// </summary>
internal sealed class SlotProxyAuthBridge : IAsyncDisposable
{
    public const int DefaultProxyPort = 5390;
    public const string DefaultBindHost = "0.0.0.0";
    public const string SlotTokenHeader = "X-IntoChat-Slot-Token";
    public const string EgressClientName = "devbox.slot-proxy";

    private static readonly string[] SecretEnvSubstrings =
    [
        "TOKEN",
        "SECRET",
        "API_KEY",
        "APIKEY",
        "PASSWORD",
        "PASSWD",
        "PRIVATE_KEY",
        "AUTHORIZATION",
        "GH_TOKEN",
        "GITHUB_TOKEN",
        "OPENROUTER",
        "PIN_VAULT",
        "MASTERKEY",
        "CUSTODY",
    ];

    private static readonly HashSet<string> HopByHopHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Connection",
        "Keep-Alive",
        "Proxy-Authenticate",
        "Proxy-Authorization",
        "TE",
        "Trailers",
        "Transfer-Encoding",
        "Upgrade",
        "Host",
    };

    private static readonly HashSet<string> StrippedClientAuthHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Authorization",
        "Cookie",
        "X-Api-Key",
        "Proxy-Authorization",
        "X-Auth-Token",
        SlotTokenHeader,
    };

    private readonly IEnumerable<ICredentialVault> _vaults;
    private readonly ExternalSecretResolver? _externalSecretResolver;
    private readonly IOrchestratorSlotOperations? _orchestratorOps;
    private readonly IEgress? _egress;
    private readonly Func<HttpMessageInvoker>? _upstreamClientFactory;
    private readonly ILogger _logger;
    private readonly string _defaultBindHost;
    private readonly int _configuredProxyPort;
    private readonly string? _gitForgeSecretRef;
    private readonly ConcurrentDictionary<string, SlotProxyApiRoute> _routes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _slotProxyTokens = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _proxyLifecycleGate = new(1, 1);

    private WebApplication? _proxyApp;
    private string? _listeningUrl;

    public SlotProxyAuthBridge(
        IEnumerable<ICredentialVault> vaults,
        IOrchestratorSlotOperations? orchestratorOps = null,
        ExternalSecretResolver? externalSecretResolver = null,
        IEgress? egress = null,
        Func<HttpMessageInvoker>? upstreamClientFactory = null,
        IConfiguration? configuration = null,
        ILogger<SlotProxyAuthBridge>? logger = null)
    {
        _vaults = vaults ?? [];
        _orchestratorOps = orchestratorOps;
        _externalSecretResolver = externalSecretResolver;
        _egress = egress;
        _upstreamClientFactory = upstreamClientFactory;
        _logger = (ILogger?)logger ?? NullLogger<SlotProxyAuthBridge>.Instance;

        var configuredBind = configuration?["IntoChatOS:DevContainers:HostGatewayBindAddress"];
        _defaultBindHost = string.IsNullOrWhiteSpace(configuredBind) ? DefaultBindHost : configuredBind.Trim();

        var portRaw = configuration?["IntoChatOS:DevContainers:HostGatewayProxyPort"]
            ?? configuration?["IntoChatOS:DevContainers:ProxyPort"];
        _configuredProxyPort = int.TryParse(portRaw, out var parsedPort) && parsedPort > 0
            ? parsedPort
            : DefaultProxyPort;

        _gitForgeSecretRef = configuration?["IntoChatOS:DevContainers:GitForgeSecretRef"];

        var openRouterRef = configuration?["IntoChatOS:DevContainers:OpenRouterSecretRef"]
            ?? "pinvault://openrouter-api-key";
        if (Uri.TryCreate("https://openrouter.ai", UriKind.Absolute, out var openRouterUri))
        {
            RegisterRoute(new SlotProxyApiRoute(
                HostKey: "openrouter.ai",
                UpstreamBaseUri: openRouterUri,
                SecretRef: new VaultSecretRef(openRouterRef)));
        }
    }

    public string? ProxyBaseUrl => _listeningUrl;

    public void RegisterRoute(SlotProxyApiRoute route)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (route.UpstreamBaseUri.Scheme != Uri.UriSchemeHttps)
        {
            throw new SecurityException($"Slot reverse proxy upstream '{route.UpstreamBaseUri}' must use HTTPS.");
        }

        _routes[route.HostKey.Trim().ToLowerInvariant()] = route;
    }

    /// <summary>
    /// Resolves a credential from <see cref="ICredentialVault"/> (<see cref="CredentialVaultProvider.PinVault"/> preferred)
    /// and pushes it into orchestrator daemon RAM via <c>auth_unlock</c> for the slot <c>:3129</c> Git proxy.
    /// Zero tokens enter slot environment variables or filesystems.
    /// </summary>
    public async Task<OrchestratorAuthUnlockResponse> UnlockGitProxyAsync(
        string? key,
        string? project,
        VaultSecretRef secretRef,
        string kind = "forge",
        CancellationToken ct = default)
    {
        if (_orchestratorOps is null)
        {
            throw new InvalidOperationException("Orchestrator operations are not configured for Git auth_unlock.");
        }

        if (string.IsNullOrWhiteSpace(key) && string.IsNullOrWhiteSpace(project))
        {
            throw new ArgumentException("Either key or project must be supplied for auth_unlock.");
        }

        var token = await ResolveSecretAsync(secretRef, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new SecurityException($"Credential '{secretRef}' is not unlocked or unavailable in PinVault.");
        }

        return await _orchestratorOps.AuthUnlockAsync(key, project, kind, token, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Issues or rotates a per-slot host-gateway proxy authentication token (sent via <c>X-IntoChat-Slot-Token</c>
    /// or <c>Proxy-Authorization</c>) without embedding any API or GitHub secret inside slot env.
    /// </summary>
    public string IssueSlotProxyToken(string slotId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
        var normalizedSlotId = slotId.Trim();
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        _slotProxyTokens[normalizedSlotId] = token;
        return token;
    }

    public bool RevokeSlotProxyToken(string slotId)
        => !string.IsNullOrWhiteSpace(slotId) && _slotProxyTokens.TryRemove(slotId.Trim(), out _);

    public async Task<string?> PrepareSlotOnAcquireAsync(string slotId, string? project, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
        var token = IssueSlotProxyToken(slotId);
        await TryEnsureProxyStartedAsync(ct).ConfigureAwait(false);
        await TryUnlockGitForgeForSlotAsync(project, ct).ConfigureAwait(false);
        return token;
    }

    internal async Task TryUnlockGitForgeForSlotAsync(string? project, CancellationToken ct = default)
    {
        if (_orchestratorOps is null)
        {
            return;
        }

        VaultSecretRef? candidateRef = null;
        if (!string.IsNullOrWhiteSpace(_gitForgeSecretRef))
        {
            candidateRef = new VaultSecretRef(_gitForgeSecretRef.Trim());
        }
        else
        {
            foreach (var vault in _vaults)
            {
                if (vault.Provider != CredentialVaultProvider.PinVault)
                {
                    continue;
                }

                try
                {
                    var items = await vault.ListItemsAsync(cancellationToken: ct).ConfigureAwait(false);
                    var forgeItem = items.FirstOrDefault(static item =>
                        item.Id.Contains("github", StringComparison.OrdinalIgnoreCase)
                        || item.Id.Contains("forge", StringComparison.OrdinalIgnoreCase)
                        || item.Id.Contains("git", StringComparison.OrdinalIgnoreCase));
                    if (forgeItem is not null)
                    {
                        candidateRef = new VaultSecretRef($"pinvault://{forgeItem.Id}");
                        break;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogDebug(ex, "Skipping PinVault item discovery during slot Git forge unlock.");
                }
            }

            candidateRef ??= new VaultSecretRef("pinvault://github-pat");
        }

        try
        {
            var resolved = await ResolveSecretAsync(candidateRef.Value, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                await _orchestratorOps.AuthUnlockAsync(
                    key: "origin",
                    project: string.IsNullOrWhiteSpace(project) ? null : project.Trim(),
                    kind: "forge",
                    token: resolved,
                    ct: ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Git forge auth_unlock skipped for slot project '{Project}'.", project);
        }
    }

    public async Task<string?> TryEnsureProxyStartedAsync(CancellationToken ct = default)
    {
        if (_proxyApp is not null && !string.IsNullOrWhiteSpace(_listeningUrl))
        {
            return _listeningUrl;
        }

        try
        {
            return await StartProxyAsync(_configuredProxyPort, _defaultBindHost, ct).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Configured slot proxy port {Port} was unavailable on {BindHost}; falling back to ephemeral loopback/host-gateway port.", _configuredProxyPort, _defaultBindHost);
            return await StartProxyAsync(0, _defaultBindHost, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Starts the host-gateway token-injecting reverse proxy for allowlisted non-GitHub HTTPS APIs (e.g. <c>openrouter.ai</c>).
    /// Binds <see cref="DefaultBindHost"/> (<c>0.0.0.0</c>) by default so container slots reach it via <c>host.docker.internal</c>.
    /// </summary>
    public async Task<string> StartProxyAsync(int? port = null, string? bindHost = null, CancellationToken ct = default)
    {
        if (_proxyApp is not null && !string.IsNullOrWhiteSpace(_listeningUrl))
        {
            return _listeningUrl;
        }

        await _proxyLifecycleGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_proxyApp is not null && !string.IsNullOrWhiteSpace(_listeningUrl))
            {
                return _listeningUrl;
            }

            var effectivePort = port ?? _configuredProxyPort;
            var effectiveBindHost = string.IsNullOrWhiteSpace(bindHost) ? _defaultBindHost : bindHost.Trim();

            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls($"http://{effectiveBindHost}:{effectivePort}");

            var app = builder.Build();
            app.Map("/{**catchAll}", HandleProxyRequestAsync);

            await app.StartAsync(ct).ConfigureAwait(false);
            var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
            _listeningUrl = addresses?.Addresses.FirstOrDefault() ?? $"http://{effectiveBindHost}:{effectivePort}";
            _proxyApp = app;
            return _listeningUrl;
        }
        finally
        {
            _proxyLifecycleGate.Release();
        }
    }

    internal async Task HandleProxyRequestAsync(HttpContext context)
    {
        var ct = context.RequestAborted;
        if (!IsAuthorizedSlotRequest(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsync("Valid per-slot proxy authentication token is required.", ct).ConfigureAwait(false);
            return;
        }

        if (!TryResolveTargetRoute(context.Request, out var route, out var upstreamRelativePath))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsync("Target host is not allowlisted for host-gateway proxy injection.", ct).ConfigureAwait(false);
            return;
        }

        var token = await ResolveSecretAsync(route.SecretRef, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsync($"Credential '{route.SecretRef}' is locked or missing in vault.", ct).ConfigureAwait(false);
            return;
        }

        var upstreamUri = BuildUpstreamUri(route.UpstreamBaseUri, upstreamRelativePath, context.Request.QueryString.Value);
        using var outRequest = new HttpRequestMessage(new HttpMethod(context.Request.Method), upstreamUri);

        if (context.Request.ContentLength > 0 || context.Request.Headers.ContainsKey("Transfer-Encoding"))
        {
            outRequest.Content = new StreamContent(context.Request.Body);
            if (!string.IsNullOrWhiteSpace(context.Request.ContentType))
            {
                outRequest.Content.Headers.TryAddWithoutValidation("Content-Type", context.Request.ContentType);
            }
        }

        foreach (var header in context.Request.Headers)
        {
            if (HopByHopHeaders.Contains(header.Key)
                || StrippedClientAuthHeaders.Contains(header.Key)
                || string.Equals(header.Key, "X-IntoChat-Target-Host", StringComparison.OrdinalIgnoreCase)
                || string.Equals(header.Key, "Content-Type", StringComparison.OrdinalIgnoreCase)
                || string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            _ = outRequest.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
        }

        // Inject vault credential ONLY on the outbound TLS request; never expose to slot env or response.
        outRequest.Headers.TryAddWithoutValidation(route.HeaderName, route.HeaderValuePrefix + token);

        using var client = _upstreamClientFactory is not null
            ? _upstreamClientFactory()
            : _egress?.Client(EgressClientName)
                ?? throw new InvalidOperationException("IEgress is required for host-gateway reverse proxy upstream requests.");
        try
        {
            using var upstreamResponse = await client.SendAsync(outRequest, ct).ConfigureAwait(false);
            context.Response.StatusCode = (int)upstreamResponse.StatusCode;

            foreach (var header in upstreamResponse.Headers)
            {
                if (!HopByHopHeaders.Contains(header.Key))
                {
                    context.Response.Headers[header.Key] = header.Value.ToArray();
                }
            }

            foreach (var header in upstreamResponse.Content.Headers)
            {
                if (!HopByHopHeaders.Contains(header.Key))
                {
                    context.Response.Headers[header.Key] = header.Value.ToArray();
                }
            }

            await upstreamResponse.Content.CopyToAsync(context.Response.Body, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning("Host-gateway proxy upstream call failed for '{HostKey}': {Message}", route.HostKey, RedactSecret(ex.Message, token));
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
            await context.Response.WriteAsync($"Upstream proxy request failed: {RedactSecret(ex.Message, token)}", ct).ConfigureAwait(false);
        }
    }

    internal async ValueTask<string?> ResolveSecretAsync(VaultSecretRef reference, CancellationToken ct)
    {
        if (reference.TryParsePinVault(out _))
        {
            foreach (var vault in _vaults)
            {
                if (vault.Provider == CredentialVaultProvider.PinVault
                    && await vault.ResolveAsync(reference, ct).ConfigureAwait(false) is { Length: > 0 } pinValue)
                {
                    return pinValue;
                }
            }
        }

        foreach (var vault in _vaults)
        {
            if (await vault.ResolveAsync(reference, ct).ConfigureAwait(false) is { Length: > 0 } resolved)
            {
                return resolved;
            }
        }

        if (_externalSecretResolver is not null)
        {
            return await _externalSecretResolver(reference.Uri, ct).ConfigureAwait(false);
        }

        return null;
    }

    /// <summary>
    /// Scrubs any credential-bearing keys from slot container environment dictionaries so zero tokens
    /// ever enter slot <c>env</c> or filesystems.
    /// </summary>
    public static Dictionary<string, string> BuildSanitizedSlotEnvironment(IReadOnlyDictionary<string, string>? requestedEnv)
    {
        var sanitized = new Dictionary<string, string>(StringComparer.Ordinal);
        if (requestedEnv is null)
        {
            return sanitized;
        }

        foreach (var (key, value) in requestedEnv)
        {
            if (IsSecretEnvVariable(key))
            {
                continue;
            }

            sanitized[key] = value;
        }

        return sanitized;
    }

    internal static bool IsSecretEnvVariable(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var upper = name.ToUpperInvariant();
        return SecretEnvSubstrings.Any(sub => upper.Contains(sub, StringComparison.Ordinal));
    }

    private bool IsAuthorizedSlotRequest(HttpRequest request)
    {
        if (_slotProxyTokens.IsEmpty)
        {
            return false;
        }

        string? supplied = null;
        if (request.Headers.TryGetValue(SlotTokenHeader, out var slotHeader)
            && !string.IsNullOrWhiteSpace(slotHeader.ToString()))
        {
            supplied = slotHeader.ToString().Trim();
        }
        else if (request.Headers.TryGetValue("Proxy-Authorization", out var proxyAuth)
            && !string.IsNullOrWhiteSpace(proxyAuth.ToString()))
        {
            var raw = proxyAuth.ToString().Trim();
            supplied = raw.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                ? raw["Bearer ".Length..].Trim()
                : raw;
        }

        if (string.IsNullOrWhiteSpace(supplied))
        {
            return false;
        }

        var suppliedBytes = Encoding.UTF8.GetBytes(supplied);
        foreach (var activeToken in _slotProxyTokens.Values)
        {
            var expectedBytes = Encoding.UTF8.GetBytes(activeToken);
            if (suppliedBytes.Length == expectedBytes.Length
                && CryptographicOperations.FixedTimeEquals(suppliedBytes, expectedBytes))
            {
                return true;
            }
        }

        return false;
    }

    private bool TryResolveTargetRoute(HttpRequest request, out SlotProxyApiRoute route, out string relativePath)
    {
        route = null!;
        relativePath = "/";

        var rawPath = request.Path.Value ?? "/";
        if (request.Headers.TryGetValue("X-IntoChat-Target-Host", out var headerHost)
            && !string.IsNullOrWhiteSpace(headerHost.ToString()))
        {
            var key = headerHost.ToString().Trim().ToLowerInvariant();
            if (_routes.TryGetValue(key, out route!))
            {
                relativePath = rawPath;
                return true;
            }
        }

        // Path-prefixed routing: /proxy/<host>/<rest>
        const string prefix = "/proxy/";
        if (rawPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            var remainder = rawPath[prefix.Length..];
            var slash = remainder.IndexOf('/');
            var hostSegment = (slash >= 0 ? remainder[..slash] : remainder).Trim().ToLowerInvariant();
            if (_routes.TryGetValue(hostSegment, out route!))
            {
                relativePath = slash >= 0 ? remainder[slash..] : "/";
                return true;
            }
        }

        return false;
    }

    private static Uri BuildUpstreamUri(Uri baseUri, string relativePath, string? queryString)
    {
        var cleanPath = string.IsNullOrWhiteSpace(relativePath) ? "/" : relativePath;
        if (!cleanPath.StartsWith('/'))
        {
            cleanPath = "/" + cleanPath;
        }

        var baseStr = baseUri.ToString().TrimEnd('/');
        return new Uri(baseStr + cleanPath + (queryString ?? string.Empty), UriKind.Absolute);
    }

    private static string RedactSecret(string text, string secret)
        => string.IsNullOrEmpty(text) || string.IsNullOrEmpty(secret)
            ? text
            : text.Replace(secret, "[REDACTED]", StringComparison.Ordinal);

    public async ValueTask DisposeAsync()
    {
        _slotProxyTokens.Clear();
        if (_proxyApp is not null)
        {
            await _proxyApp.StopAsync(CancellationToken.None).ConfigureAwait(false);
            await _proxyApp.DisposeAsync().ConfigureAwait(false);
            _proxyApp = null;
            _listeningUrl = null;
        }

        _proxyLifecycleGate.Dispose();
    }
}

internal sealed class SlotProxyAuthBridgeHostedService(
    SlotProxyAuthBridge bridge,
    IConfiguration? configuration = null) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var explicitAutoStart = configuration?["IntoChatOS:DevContainers:AutoStartProxy"];
        if (string.Equals(explicitAutoStart, "false", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var orchestratorConfigured = string.Equals(explicitAutoStart, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(configuration?["IntoChatOS:DevContainers:DefaultPlacement"], nameof(DevBoxPlacementKind.OrchestratedSlot), StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrWhiteSpace(configuration?["IntoChatOS:DevContainers:SocketPath"])
            || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DEVCONTAINER_ORCHESTRATOR_SOCKET"));
        if (!orchestratorConfigured)
        {
            return;
        }

        _ = await bridge.TryEnsureProxyStartedAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task StopAsync(CancellationToken cancellationToken)
        => bridge.DisposeAsync().AsTask();
}
