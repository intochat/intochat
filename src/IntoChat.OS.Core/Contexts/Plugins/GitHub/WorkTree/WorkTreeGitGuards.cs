using System.Security;
using System.Security.Cryptography;

namespace IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;

public static class WorkTreeGitGuards
{
    public static async Task VerifyTripleGitLockAsync(WorkTreeLease lease, CancellationToken ct = default)
    {
        var dotGitPath = Path.Combine(lease.TreePath, ".git");
        if (!File.Exists(dotGitPath))
        {
            if (Directory.Exists(dotGitPath))
            {
                throw new SecurityException($"Triple Git Lock violation: '{dotGitPath}' was replaced with a directory.");
            }

            throw new SecurityException($"Triple Git Lock violation: '{dotGitPath}' is missing.");
        }

        var attributes = File.GetAttributes(dotGitPath);
        if ((attributes & FileAttributes.Directory) != 0 || (attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new SecurityException($"Triple Git Lock violation: '{dotGitPath}' is a directory or reparse point/symlink.");
        }

        var currentBytes = await File.ReadAllBytesAsync(dotGitPath, ct).ConfigureAwait(false);
        var currentHash = SHA256.HashData(currentBytes);
        var expectedHash = Convert.FromHexString(lease.GitPointerSha256Hex);

        if (!CryptographicOperations.FixedTimeEquals(currentHash, expectedHash))
        {
            throw new SecurityException(
                $"Triple Git Lock violation: '{dotGitPath}' bytes were modified during untrusted execution.");
        }

        var resolvedGitDir = WorkTreeGitInspector.ParseRealGitDirPath(lease.TreePath, currentBytes);
        if (!WorkTreeGitInspector.PathsEqual(resolvedGitDir, lease.RealGitDirPath))
        {
            throw new SecurityException(
                $"Triple Git Lock violation: '{dotGitPath}' points to '{resolvedGitDir}' instead of '{lease.RealGitDirPath}'.");
        }
    }

    public static string? WithoutCredentials(string? remoteUrl)
    {
        if (string.IsNullOrWhiteSpace(remoteUrl))
        {
            return null;
        }

        return string.Join('\n', remoteUrl
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(static url =>
            {
                var scheme = url.IndexOf("://", StringComparison.Ordinal);
                if (scheme < 0)
                {
                    return url;
                }

                var hostStart = scheme + 3;
                var pathStart = url.IndexOfAny(['/', '?', '#'], hostStart);
                var at = (pathStart < 0 ? url[hostStart..] : url[hostStart..pathStart]).LastIndexOf('@');
                return at < 0 ? url : url[..hostStart] + url[(hostStart + at + 1)..];
            }));
    }
}
