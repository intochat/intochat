using System.Collections.Concurrent;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Secrets;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed class SlotProxyVaultHelper(
    IEnumerable<ICredentialVault> vaults,
    IOrchestratorSlotOperations? orchestratorOps,
    ExternalSecretResolver? externalSecretResolver,
    string? gitForgeSecretRef,
    ILogger? logger)
{
    private static readonly string[] SecretEnvSubstrings =
    [
        "TOKEN", "SECRET", "API_KEY", "APIKEY", "PASSWORD", "PASSWD",
        "PRIVATE_KEY", "AUTHORIZATION", "GH_TOKEN", "GITHUB_TOKEN",
        "OPENROUTER", "PIN_VAULT", "MASTERKEY", "CUSTODY",
    ];

    private readonly ConcurrentDictionary<string, string> _slotProxyTokens = new(StringComparer.Ordinal);

    public string IssueToken(string slotId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        _slotProxyTokens[slotId.Trim()] = token;
        return token;
    }

    public bool RevokeToken(string slotId)
        => !string.IsNullOrWhiteSpace(slotId) && _slotProxyTokens.TryRemove(slotId.Trim(), out _);

    public bool IsAuthorized(HttpRequest request)
    {
        if (_slotProxyTokens.IsEmpty) { return false; }
        var supplied = ExtractSuppliedToken(request);
        if (string.IsNullOrWhiteSpace(supplied)) { return false; }
        var suppliedBytes = Encoding.UTF8.GetBytes(supplied);
        foreach (var activeToken in _slotProxyTokens.Values)
        {
            var expectedBytes = Encoding.UTF8.GetBytes(activeToken);
            if (suppliedBytes.Length == expectedBytes.Length && CryptographicOperations.FixedTimeEquals(suppliedBytes, expectedBytes))
            {
                return true;
            }
        }
        return false;
    }

    private static string? ExtractSuppliedToken(HttpRequest request)
    {
        if (request.Headers.TryGetValue(SlotProxyAuthBridge.SlotTokenHeader, out var slotHeader) && !string.IsNullOrWhiteSpace(slotHeader.ToString()))
        {
            return slotHeader.ToString().Trim();
        }
        if (request.Headers.TryGetValue("Proxy-Authorization", out var proxyAuth) && !string.IsNullOrWhiteSpace(proxyAuth.ToString()))
        {
            var raw = proxyAuth.ToString().Trim();
            return raw.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? raw["Bearer ".Length..].Trim() : raw;
        }
        return null;
    }

    public async Task<OrchestratorAuthUnlockResponse> UnlockGitProxyAsync(
        string? key, string? project, VaultSecretRef secretRef, string kind, CancellationToken ct)
    {
        if (orchestratorOps is null) { throw new InvalidOperationException("Orchestrator operations are not configured for Git auth_unlock."); }
        if (string.IsNullOrWhiteSpace(key) && string.IsNullOrWhiteSpace(project)) { throw new ArgumentException("Either key or project must be supplied for auth_unlock."); }
        var token = await ResolveSecretAsync(secretRef, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token)) { throw new SecurityException($"Credential '{secretRef}' is not unlocked or unavailable in PinVault."); }
        return await orchestratorOps.AuthUnlockAsync(key, project, kind, token, ct).ConfigureAwait(false);
    }

    public async Task TryUnlockGitForgeForSlotAsync(string? project, CancellationToken ct)
    {
        if (orchestratorOps is null) { return; }
        var candidateRef = await DiscoverForgeSecretRefAsync(ct).ConfigureAwait(false);
        try
        {
            var resolved = await ResolveSecretAsync(candidateRef, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                await orchestratorOps.AuthUnlockAsync("origin", string.IsNullOrWhiteSpace(project) ? null : project.Trim(), "forge", resolved, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogDebug(ex, "Git forge auth_unlock skipped for slot project '{Project}'.", project);
        }
    }

    private async Task<VaultSecretRef> DiscoverForgeSecretRefAsync(CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(gitForgeSecretRef)) { return new VaultSecretRef(gitForgeSecretRef.Trim()); }
        foreach (var vault in vaults.Where(static v => v.Provider == CredentialVaultProvider.PinVault))
        {
            try
            {
                var items = await vault.ListItemsAsync(cancellationToken: ct).ConfigureAwait(false);
                var found = items.FirstOrDefault(static item =>
                    item.Id.Contains("github", StringComparison.OrdinalIgnoreCase)
                    || item.Id.Contains("forge", StringComparison.OrdinalIgnoreCase)
                    || item.Id.Contains("git", StringComparison.OrdinalIgnoreCase));
                if (found is not null) { return new VaultSecretRef($"pinvault://{found.Id}"); }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogDebug(ex, "Skipping PinVault item discovery during slot Git forge unlock.");
            }
        }
        return new VaultSecretRef("pinvault://github-pat");
    }

    public async ValueTask<string?> ResolveSecretAsync(VaultSecretRef reference, CancellationToken ct)
    {
        if (reference.TryParsePinVault(out _))
        {
            foreach (var vault in vaults.Where(static v => v.Provider == CredentialVaultProvider.PinVault))
            {
                if (await vault.ResolveAsync(reference, ct).ConfigureAwait(false) is { Length: > 0 } pinValue) { return pinValue; }
            }
        }
        foreach (var vault in vaults)
        {
            if (await vault.ResolveAsync(reference, ct).ConfigureAwait(false) is { Length: > 0 } resolved) { return resolved; }
        }
        return externalSecretResolver is not null ? await externalSecretResolver(reference.Uri, ct).ConfigureAwait(false) : null;
    }

    public static Dictionary<string, string> BuildSanitizedSlotEnvironment(IReadOnlyDictionary<string, string>? requestedEnv)
    {
        var sanitized = new Dictionary<string, string>(StringComparer.Ordinal);
        if (requestedEnv is null) { return sanitized; }
        foreach (var (key, value) in requestedEnv)
        {
            if (!IsSecretEnvVariable(key)) { sanitized[key] = value; }
        }
        return sanitized;
    }

    internal static bool IsSecretEnvVariable(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) { return false; }
        var upper = name.ToUpperInvariant();
        return SecretEnvSubstrings.Any(sub => upper.Contains(sub, StringComparison.Ordinal));
    }
}

internal sealed class SlotProxyAuthBridgeHostedService(
    SlotProxyAuthBridge bridge,
    IConfiguration? configuration = null) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var explicitAutoStart = configuration?["IntoChatOS:DevContainers:AutoStartProxy"];
        if (string.Equals(explicitAutoStart, "false", StringComparison.OrdinalIgnoreCase)) { return; }
        var configured = string.Equals(explicitAutoStart, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(configuration?["IntoChatOS:DevContainers:DefaultPlacement"], nameof(DevBoxPlacementKind.OrchestratedSlot), StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrWhiteSpace(configuration?["IntoChatOS:DevContainers:SocketPath"])
            || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DEVCONTAINER_ORCHESTRATOR_SOCKET"));
        if (!configured) { return; }
        _ = await bridge.TryEnsureProxyStartedAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task StopAsync(CancellationToken cancellationToken) => bridge.DisposeAsync().AsTask();
}
