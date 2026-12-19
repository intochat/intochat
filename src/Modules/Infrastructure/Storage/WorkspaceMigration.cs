using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.LocalDisk;

internal static partial class WorkspaceNames
{
    private static readonly HashSet<string> Blocked = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".env", ".vs", ".vscode", ".idea", ".ssh", ".aws", ".azure", ".npmrc", ".pypirc", ".DS_Store",
        "secrets", "secrets.json", "appsettings.secrets.json",
    };

    private static readonly string[] BlockedExtensions = [".pem", ".key", ".pfx", ".p12", ".kdbx", ".env"];

    public static bool IsHiddenOrSecretSegment(string? segment)
    {
        if (string.IsNullOrWhiteSpace(segment))
        {
            return false;
        }

        var trimmed = segment.Trim();
        return trimmed.StartsWith('.') || Blocked.Contains(trimmed)
            || BlockedExtensions.Any(ext => trimmed.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
    }
}

internal static partial class WorkspaceMigration
{
    public static (int Copied, int Failed) CopyIfAbsent(string legacy, string root, ILogger logger)
    {
        var copied = 0;
        var failed = 0;
        foreach (var (from, to) in new[] { ("work", ""), ("local", Path.Combine("Recovered", "local")), ("drive", Path.Combine("Recovered", "drive")) })
        {
            var source = Path.Combine(legacy, from);
            if (Directory.Exists(source) && !IsLink(source))
            {
                CopyTree(source, Path.Combine(root, to), logger, ref copied, ref failed);
            }
        }

        return (copied, failed);
    }

    private static void CopyTree(string source, string destination, ILogger logger, ref int copied, ref int failed)
    {
        IEnumerable<FileSystemInfo> entries;
        try { entries = [.. new DirectoryInfo(source).EnumerateFileSystemInfos()]; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(error, "Workspace migration could not read {Folder}; it is left as it is.", source);
            failed++;
            return;
        }
        foreach (var entry in entries)
        {
            if (IsLink(entry.FullName)) { continue; }
            var target = Path.Combine(destination, entry.Name);
            if (entry is DirectoryInfo) { CopyTree(entry.FullName, target, logger, ref copied, ref failed); continue; }
            CopyFileIfAbsent(entry.FullName, entry.Name, destination, target, logger, ref copied, ref failed);
        }
    }

    private static void CopyFileIfAbsent(string sourceFile, string entryName, string destination, string target, ILogger logger, ref int copied, ref int failed)
    {
        if (entryName.EndsWith(ConfinedDiskStorage.PartialSuffix, StringComparison.OrdinalIgnoreCase) || File.Exists(target) || Directory.Exists(target))
        {
            return;
        }

        var stage = Path.Combine(destination, "." + entryName + ".migrating" + ConfinedDiskStorage.PartialSuffix);
        try
        {
            _ = Directory.CreateDirectory(destination);
            File.Copy(sourceFile, stage, overwrite: true);
            File.Move(stage, target, overwrite: false);
            copied++;
            logger.LogInformation("Workspace migration copied {Source} to {Target}.", sourceFile, target);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(error, "Workspace migration did not copy {Source}; the original is left in place.", sourceFile);
            failed++;
            TryDeleteStage(stage, logger);
        }
    }

    private static void TryDeleteStage(string stage, ILogger logger)
    {
        try
        {
            if (File.Exists(stage))
            {
                File.Delete(stage);
            }
        }
        catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
        {
            Warn_Workspace_migration_staging_cleanup_(logger, cleanup);
        }
    }

    private static bool IsLink(string path)
    {
        try
        {
            return File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Workspace migration staging cleanup could not finish.")]
    private static partial void Warn_Workspace_migration_staging_cleanup_(ILogger logger, Exception exception);
}
