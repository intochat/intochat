using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Infrastructure.Workspace;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.Infrastructure.HostEdge;

internal sealed class HostEdgeRootResolver(
    IConsentedFolderRootProvider? rootProvider = null,
    ISessionRootLease? sessionLeases = null,
    IConfiguration? configuration = null)
{
    public IConfiguration? Configuration => configuration;

    public async Task<string[]> GetEffectiveRootsAsync(
        string brainId,
        string? conversationId,
        CancellationToken cancellationToken,
        bool writeAccess = false)
    {
        var persisted = rootProvider is not null && !string.IsNullOrWhiteSpace(brainId)
            ? await rootProvider.GetConsentedRootsAsync(brainId, cancellationToken).ConfigureAwait(false)
            : [];
        var leased = GetLeasedRoots(brainId, conversationId, writeAccess);
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        return [.. persisted.Concat(leased).Where(static r => !string.IsNullOrWhiteSpace(r)).Distinct(comparer)];
    }

    public async Task<string> ResolvePathAsync(
        string brainId,
        string? conversationId,
        string path,
        bool writeAccess,
        CancellationToken cancellationToken)
    {
        var roots = await GetEffectiveRootsAsync(brainId, conversationId, cancellationToken, writeAccess).ConfigureAwait(false);
        var resolved = HostEdgeStatePaths.ResolveConfined(roots, path, configuration);
        if (writeAccess)
        {
            await EnsureWriteAllowedAsync(brainId, conversationId, resolved, cancellationToken).ConfigureAwait(false);
        }

        return resolved;
    }

    public void ConsumeReadLeaseIfSingleUse(string brainId, string? conversationId, string resolvedPath)
    {
        if (sessionLeases is not null && !string.IsNullOrWhiteSpace(conversationId))
        {
            _ = sessionLeases.TryConsumeOnceLease(brainId, conversationId, resolvedPath);
        }
    }

    public async Task<string> ResolveWorkingDirectoryAsync(
        string brainId,
        string? conversationId,
        string? workingDirectory,
        CancellationToken cancellationToken)
    {
        var roots = await GetEffectiveRootsAsync(brainId, conversationId, cancellationToken, writeAccess: true).ConfigureAwait(false);
        if (roots.Length == 0)
        {
            throw new ConfinementDenied(ConfinementReason.Outside);
        }

        var target = string.IsNullOrWhiteSpace(workingDirectory) ? roots[0] : workingDirectory;
        var resolved = HostEdgeStatePaths.ResolveConfined(roots, target, configuration);
        await EnsureWriteAllowedAsync(brainId, conversationId, resolved, cancellationToken).ConfigureAwait(false);
        return resolved;
    }

    private IReadOnlyList<string> GetLeasedRoots(string brainId, string? conversationId, bool writeAccess)
    {
        if (sessionLeases is null || string.IsNullOrWhiteSpace(brainId) || string.IsNullOrWhiteSpace(conversationId))
        {
            return [];
        }

        return writeAccess
            ? sessionLeases.GetWritableRoots(brainId, conversationId)
            : sessionLeases.GetActiveRoots(brainId, conversationId);
    }

    private async Task EnsureWriteAllowedAsync(
        string brainId,
        string? conversationId,
        string resolved,
        CancellationToken cancellationToken)
    {
        var persisted = rootProvider is not null && !string.IsNullOrWhiteSpace(brainId)
            ? await rootProvider.GetConsentedRootsAsync(brainId, cancellationToken).ConfigureAwait(false)
            : [];
        if (IsInsideAny(resolved, persisted))
        {
            return;
        }

        if (sessionLeases is not null
            && !string.IsNullOrWhiteSpace(conversationId)
            && sessionLeases.HasActiveLease(brainId, conversationId, resolved, writeAccess: true))
        {
            return;
        }

        throw new ConfinementDenied(ConfinementReason.Outside);
    }

    private static bool IsInsideAny(string fullPath, string[] roots)
        => roots.Any(root => PathConfinement.IsInside(fullPath, root, PathConfinement.Current));
}
