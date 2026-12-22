using System.Text;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal static class ToolApprovalGuards
{
    private static readonly string[] ReadOnlyCommands =
    [
        "git status", "git diff", "git log", "git show", "git branch",
        "dotnet --info", "dotnet --version", "dotnet --list-sdks", "dotnet --list-runtimes",
        "Airesoft.DisAsm", "dumpbin", "ilspycmd", "where", "which", "ls", "dir",
        "Get-ChildItem", "Get-Content",
        "Select-String", "Select-Object", "Where-Object", "Measure-Object",
        "Format-Table", "Format-List", "head", "tail", "grep", "findstr", "wc", "sort"
    ];

    private static readonly string[] DisallowedWriteCmdlets =
    [
        "Out-File", "Set-Content", "Add-Content", "Tee-Object",
        "Remove-Item", "Clear-Content", "Move-Item", "Copy-Item", "New-Item"
    ];

    private static readonly string[] DestructiveShellPatterns =
    [
        "git reset --hard", "git push --force", "git push -f", "git clean -f",
        "rm -rf", "rm -fr", "rd /s", "rmdir /s", "del /s",
        "format ", "diskpart", "reg delete", "bcdedit", "shutdown"
    ];

    private static readonly string[] ProtectedPathTokens =
    [
        ".env", ".ssh", "master-key", "pin-vault", "id_rsa", "id_ed25519",
        "windows\\system32", "windows/system32", "/etc/", "/usr/bin/", "/bin/"
    ];

    public static bool IsReadOnlyShellCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) { return false; }
        if (!TrySplitSafePipeline(command.Trim(), out var segments) || segments.Count == 0) { return false; }

        foreach (var segment in segments)
        {
            if (string.IsNullOrWhiteSpace(segment)) { return false; }
            if (DisallowedWriteCmdlets.Any(cmd => ContainsCommandToken(segment, cmd))) { return false; }
            if (!ReadOnlyCommands.Any(prefix => StartsWithCommand(segment, prefix))) { return false; }
        }

        return true;
    }

    public static string? EvaluateHardGuard(string toolName, string? command, string? path, string? workspaceRoot = null)
    {
        if (toolName is "os_shell_run" or "windows_console_run")
        {
            if (string.IsNullOrWhiteSpace(command)) { return null; }
            if (IsDestructiveShellCommand(command)) { return "Destructive shell command requires explicit approval."; }
            if (ContainsProtectedPathToken(command)) { return "Access to protected secret or system path requires explicit approval."; }
            return null;
        }

        if (toolName is "fs_write" or "fs_edit")
        {
            return EvaluatePathHardGuard(path, workspaceRoot);
        }

        return null;
    }

    public static string? EvaluatePathHardGuard(string? path, string? workspaceRoot = null)
    {
        if (string.IsNullOrWhiteSpace(path)) { return null; }
        var normalized = path.Trim();
        if (ContainsProtectedPathToken(normalized))
        {
            return "Writes to protected secret, credential, or system paths cannot be bypassed by session trust.";
        }

        if (normalized.Contains("..", StringComparison.Ordinal))
        {
            return "Path traversal outside workspace root cannot be bypassed by session trust.";
        }

        if (Path.IsPathRooted(normalized))
        {
            var root = Path.GetFullPath(string.IsNullOrWhiteSpace(workspaceRoot) ? Directory.GetCurrentDirectory() : workspaceRoot);
            var fullTarget = Path.GetFullPath(normalized);
            var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            if (!fullTarget.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(fullTarget, root, StringComparison.OrdinalIgnoreCase))
            {
                return "Writes outside the workspace root cannot be bypassed by session trust.";
            }
        }

        return null;
    }

    public static bool ContainsProtectedPathToken(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) { return false; }
        foreach (var token in ProtectedPathTokens)
        {
            if (text.Contains(token, StringComparison.OrdinalIgnoreCase)) { return true; }
        }

        return false;
    }

    private static bool IsDestructiveShellCommand(string command)
    {
        foreach (var pattern in DestructiveShellPatterns)
        {
            if (command.Contains(pattern, StringComparison.OrdinalIgnoreCase)) { return true; }
        }

        return command.Contains("Remove-Item", StringComparison.OrdinalIgnoreCase)
            && command.Contains("-Recurse", StringComparison.OrdinalIgnoreCase)
            && command.Contains("-Force", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TrySplitSafePipeline(string command, out List<string> segments)
    {
        segments = [];
        var current = new StringBuilder(command.Length);
        var inSingle = false;
        var inDouble = false;

        for (var i = 0; i < command.Length; i++)
        {
            var c = command[i];
            if (c == '\'' && !inDouble) { inSingle = !inSingle; current.Append(c); continue; }
            if (c == '"' && !inSingle) { inDouble = !inDouble; current.Append(c); continue; }
            if (!inSingle && !inDouble)
            {
                if (c is '>' or ';' or '`') { return false; }
                if (c == '$' && i + 1 < command.Length && command[i + 1] == '(') { return false; }
                if (c == '&' && i + 1 < command.Length && command[i + 1] == '&') { return false; }
                if (c == '|')
                {
                    if (i + 1 < command.Length && command[i + 1] == '|') { return false; }
                    segments.Add(current.ToString().Trim());
                    current.Clear();
                    continue;
                }
            }

            current.Append(c);
        }

        if (inSingle || inDouble) { return false; }
        segments.Add(current.ToString().Trim());
        return true;
    }

    private static bool StartsWithCommand(string segment, string prefix)
    {
        if (!segment.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { return false; }
        return segment.Length == prefix.Length || char.IsWhiteSpace(segment[prefix.Length]);
    }

    private static bool ContainsCommandToken(string segment, string token)
        => segment.Contains(token, StringComparison.OrdinalIgnoreCase);
}
