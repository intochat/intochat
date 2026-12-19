using System.Collections.Concurrent;
using DigitalBrain;

namespace IntoChat.OS.Modules.ArtCraft;

internal static class FigCraftPathResolver
{
    private static readonly HashSet<string> AllowedExportExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".figcraft",
        ".png",
        ".svg",
        ".json",
        ".pdf",
    };

    public static string ResolveDefaultDesignDirectory()
    {
        var envOverride = Environment.GetEnvironmentVariable("INTOCHAT_DESIGN_DIR");
        if (!string.IsNullOrWhiteSpace(envOverride) && Directory.Exists(envOverride))
        {
            return Path.GetFullPath(envOverride);
        }
        foreach (var start in new[] { Environment.GetEnvironmentVariable("IntoChatOS__Repositories__os"), Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            if (FindDesignSibling(start) is { Length: > 0 } found) { return found; }
        }
        return string.Empty;
    }

    public static string ResolvePhysicalPath(
        ConcurrentDictionary<string, ActiveFigCraftDocument> openByBrain,
        BrainId brain,
        string workspaceMountRoot,
        string? rawPath,
        bool allowNonExistent = false)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) { return ResolveActiveOrDefault(openByBrain, brain, allowNonExistent); }
        var trimmed = rawPath.Trim();
        var forward = trimmed.Replace('\\', '/');
        if (!IsVirtualWorkspacePath(forward) && Path.IsPathRooted(trimmed))
        {
            var full = Path.GetFullPath(trimmed);
            EnsureAllowedHostPath(full, brain, workspaceMountRoot, allowExportExtensions: true);
            if (allowNonExistent || File.Exists(full)) { return full; }
        }
        return ResolveStagedOrFallback(brain, workspaceMountRoot, trimmed, forward, allowNonExistent, rawPath);
    }

    public static string ResolveLocalStagingRoot(BrainId brain, string workspaceMountRoot)
    {
        if (IsHostRootedWorkspace(workspaceMountRoot))
        {
            var dir = Path.Combine(Path.GetFullPath(workspaceMountRoot), "brains", brain.Value, "workspace");
            Directory.CreateDirectory(dir);
            return dir;
        }
        var home = Environment.GetEnvironmentVariable("IntoChatOS__Home");
        if (string.IsNullOrWhiteSpace(home))
        {
            home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat-aspire");
        }
        var root = Path.Combine(Path.GetFullPath(home), "artcraft-workspaces", brain.Value, "workspace");
        Directory.CreateDirectory(root);
        return root;
    }

    public static void EnsureAllowedHostPath(string fullPath, BrainId brain, string workspaceMountRoot, bool allowExportExtensions)
    {
        ValidateExtension(fullPath, allowExportExtensions);
        var allowedRoots = CollectAllowedRoots(brain, workspaceMountRoot);
        foreach (var root in allowedRoots)
        {
            var normalizedRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (fullPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)) { return; }
        }
        throw new UnauthorizedAccessException($"Host path '{fullPath}' is outside allowed FigCraft design/workspace roots.");
    }

    private static string ResolveActiveOrDefault(ConcurrentDictionary<string, ActiveFigCraftDocument> openByBrain, BrainId brain, bool allowNonExistent)
    {
        if (openByBrain.TryGetValue(brain.Value, out var active) && (allowNonExistent || File.Exists(active.PhysicalPath)))
        {
            return active.PhysicalPath;
        }
        var defaultDesignDir = ResolveDefaultDesignDirectory();
        if (!string.IsNullOrEmpty(defaultDesignDir))
        {
            var uiKit = Path.Combine(defaultDesignDir, "intochat-ui-kit.figcraft");
            if (File.Exists(uiKit)) { return uiKit; }
        }
        throw new FileNotFoundException("No FigCraft document is open and no default intochat-ui-kit.figcraft was found.");
    }

    private static string ResolveStagedOrFallback(BrainId brain, string workspaceMountRoot, string trimmed, string forward, bool allowNonExistent, string rawPath)
    {
        var localStagingRoot = ResolveLocalStagingRoot(brain, workspaceMountRoot);
        var containerPrefix = $"{workspaceMountRoot.Trim().Replace('\\', '/').TrimEnd('/')}/brains/{brain.Value}/workspace/";
        var relative = forward.StartsWith(containerPrefix, StringComparison.OrdinalIgnoreCase)
            ? ArtCraftWorkspaceMount.NormalizeRelativePath(forward[containerPrefix.Length..])
            : ArtCraftWorkspaceMount.NormalizeRelativePath(trimmed);
        var stagedCandidate = Path.GetFullPath(Path.Combine(localStagingRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (File.Exists(stagedCandidate) || allowNonExistent)
        {
            if (!File.Exists(stagedCandidate)) { TryHydrateFromDesignDir(stagedCandidate, Path.GetFileName(stagedCandidate)); }
            return stagedCandidate;
        }
        if (TryHydrateFromDesignDir(stagedCandidate, Path.GetFileName(relative))) { return stagedCandidate; }
        throw new FileNotFoundException($"Could not locate FigCraft document '{rawPath}'.");
    }

    private static bool TryHydrateFromDesignDir(string stagedCandidate, string fileName)
    {
        var designDir = ResolveDefaultDesignDirectory();
        if (string.IsNullOrEmpty(designDir)) { return false; }
        var designSource = Path.Combine(designDir, fileName);
        if (!File.Exists(designSource)) { return false; }
        Directory.CreateDirectory(Path.GetDirectoryName(stagedCandidate)!);
        File.Copy(designSource, stagedCandidate, overwrite: true);
        return true;
    }

    private static string? FindDesignSibling(string? start)
    {
        if (string.IsNullOrWhiteSpace(start)) { return null; }
        for (var dir = new DirectoryInfo(Path.GetFullPath(start)); dir is not null; dir = dir.Parent)
        {
            var candidateSibling = Path.Combine(dir.FullName, "design");
            if (File.Exists(Path.Combine(candidateSibling, "intochat-ui-kit.figcraft"))) { return candidateSibling; }
        }
        return null;
    }

    private static void ValidateExtension(string fullPath, bool allowExportExtensions)
    {
        var ext = Path.GetExtension(fullPath);
        if (allowExportExtensions)
        {
            if (!AllowedExportExtensions.Contains(ext))
            {
                throw new UnauthorizedAccessException($"Path '{fullPath}' does not have an allowed FigCraft or export extension.");
            }
        }
        else if (!string.Equals(ext, ".figcraft", StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException($"SyncWindowsDesign only permits '.figcraft' files (got '{ext}').");
        }
    }

    private static List<string> CollectAllowedRoots(BrainId brain, string workspaceMountRoot)
    {
        var allowedRoots = new List<string> { ResolveLocalStagingRoot(brain, workspaceMountRoot) };
        if (IsHostRootedWorkspace(workspaceMountRoot)) { allowedRoots.Add(Path.GetFullPath(workspaceMountRoot)); }
        var defaultDesignDir = ResolveDefaultDesignDirectory();
        if (!string.IsNullOrWhiteSpace(defaultDesignDir)) { allowedRoots.Add(Path.GetFullPath(defaultDesignDir)); }
        return allowedRoots;
    }

    private static bool IsVirtualWorkspacePath(string forward)
        => forward.StartsWith("/work/", StringComparison.OrdinalIgnoreCase)
            || string.Equals(forward, "/work", StringComparison.OrdinalIgnoreCase)
            || forward.StartsWith("/workspaces/", StringComparison.OrdinalIgnoreCase);

    private static bool IsHostRootedWorkspace(string workspaceMountRoot)
        => !string.IsNullOrWhiteSpace(workspaceMountRoot)
            && !string.Equals(workspaceMountRoot.Replace('\\', '/'), "/workspaces", StringComparison.OrdinalIgnoreCase)
            && Path.IsPathRooted(workspaceMountRoot);
}
