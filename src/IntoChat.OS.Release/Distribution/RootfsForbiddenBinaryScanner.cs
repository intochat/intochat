using IntoChat.OS.Contracts.Platform;

namespace IntoChat.OS.Release.Distribution;

public static class RootfsForbiddenBinaryScanner
{
    public static IReadOnlySet<string> ForbiddenExecutables => ZeroShellRootfsPolicy.ForbiddenExecutables;

    public static IReadOnlyList<string> ScanViolations(string rootfsDir)
        => ZeroShellRootfsPolicy.ScanDirectoryViolations(rootfsDir);

    public static void AssertCleanOrThrow(string rootfsDir)
    {
        var violations = ScanViolations(rootfsDir);
        if (violations.Count > 0)
        {
            throw new InvalidOperationException(
                $"RootfsForbiddenBinaryScanner rejected Sovereign OS rootfs ({violations.Count} violation(s)):\n" +
                string.Join("\n", violations));
        }
    }
}
