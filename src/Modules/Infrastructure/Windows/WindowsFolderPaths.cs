using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Primitives;
using IntoChat.Sdk;

namespace IntoChat.OS.Modules.Microsoft.Windows;

internal static class WindowsFolderPaths
{
    public static (string NormalizedRoot, string FullPath) ResolveConfinedPath(
        WindowsFolderGrant[] grants,
        Caller? caller,
        string slot,
        string relativePath,
        bool requireWrite,
        bool allowRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slot);
        var normalizedSlot = slot.Trim();
        var grant = FindActiveGrant(grants, caller, normalizedSlot)
            ?? throw new UnauthorizedAccessException($"No active host folder grant covers slot '{normalizedSlot}'.");
        if (requireWrite && grant.Access != FolderAccess.ReadWrite)
        {
            throw new UnauthorizedAccessException($"Folder slot '{normalizedSlot}' is granted read-only.");
        }
        var normalizedRoot = PathConfinement.Normalize(grant.HostPath);
        if (!Directory.Exists(normalizedRoot)) { throw new DirectoryNotFoundException($"Granted host folder '{normalizedRoot}' does not exist."); }
        return ResolveTargetPath(normalizedRoot, relativePath, allowRoot);
    }

    private static WindowsFolderGrant? FindActiveGrant(WindowsFolderGrant[] grants, Caller? caller, string normalizedSlot)
    {
        if (caller?.Actor is not Actor.App appActor)
        {
            return Array.Find(grants, entry => entry.Enabled && string.Equals(entry.Slot, normalizedSlot, StringComparison.OrdinalIgnoreCase));
        }
        if (string.IsNullOrWhiteSpace(appActor.Key)) { throw new UnauthorizedAccessException("App caller identity is missing."); }
        return Array.Find(grants, entry => entry.Enabled && MatchesGrant(entry, appActor.Key, normalizedSlot));
    }

    private static (string NormalizedRoot, string FullPath) ResolveTargetPath(string normalizedRoot, string relativePath, bool allowRoot)
    {
        try
        {
            var trimmed = (relativePath ?? string.Empty).Trim();
            if (trimmed.Length == 0 || string.Equals(trimmed, ".", StringComparison.Ordinal))
            {
                if (!allowRoot) { throw new UnauthorizedAccessException("A non-root relative path is required."); }
                return (normalizedRoot, PathConfinement.Resolve([normalizedRoot], normalizedRoot));
            }
            if (Path.IsPathRooted(trimmed) || Path.IsPathFullyQualified(trimmed) || trimmed.Contains(':', StringComparison.Ordinal)
                || !SafeRelativePath.TryParse(trimmed.Replace('\\', '/'), out var safe))
            {
                throw new UnauthorizedAccessException($"Path '{trimmed}' must be relative to the granted folder slot.");
            }
            var osRelative = safe.Value.Replace('/', Path.DirectorySeparatorChar);
            return (normalizedRoot, PathConfinement.Resolve([normalizedRoot], osRelative));
        }
        catch (ConfinementDenied ex) { throw new UnauthorizedAccessException(ex.Message, ex); }
    }

    public static void EnsureParentDirectory(string fullPath)
    {
        var parent = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(parent)) { return; }
        Directory.CreateDirectory(parent);
        try { PathConfinement.RequireNoLinks(parent); }
        catch (ConfinementDenied ex) { throw new UnauthorizedAccessException(ex.Message, ex); }
    }

    public static bool MatchesGrant(WindowsFolderGrant grant, string appKey, string slot) =>
        string.Equals(grant.AppKey, appKey, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(grant.Slot, slot, StringComparison.OrdinalIgnoreCase);
}
