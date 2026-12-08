using System.Text.RegularExpressions;

namespace IntoChat.OS.Architecture.Tests.Unit;

// A short-lived child starts through HostProcess (IntoChat.OS.Host/Execution), which scrubs the parent
// environment through ChildEnvironmentPolicy, drains both pipes and kills the tree on cancel or timeout.
// A hand-built ProcessStartInfo elsewhere is how custody secrets leaked to third-party CLIs and pipes deadlocked.
public sealed partial class HostProcessBoundaryFacts
{
    [GeneratedRegex(@"\bnew\s+(?:System\.Diagnostics\.)?ProcessStartInfo\b|\bProcess\.Start\(", RegexOptions.CultureInvariant)]
    private static partial Regex ProcessSpawn();

    // Closed list, keyed <Project>/<path inside it> (a trailing '/' covers a folder), each with the reason it spawns itself.
    private static readonly (string Key, string Reason)[] Allowed =
    [
        ("IntoChat.OS.Host/Execution/", "the runner itself and the confined runners (IConfinedProcessRunner)"),
        ("IntoChat.OS.Desktop/", "the desktop bootstrapper carries no project references by design"),
    ];

    [Fact]
    public void OnlyTheHostExecutionLayerBuildsAProcessStartInfo()
    {
        var offenders = Repository.ProjectFiles("*.cs",
                path => ProcessSpawn().IsMatch(File.ReadAllText(path)),
                project => project.Name.StartsWith("IntoChat", StringComparison.Ordinal) && !project.Name.Contains(".Tests", StringComparison.Ordinal))
            .Select(Repository.ProjectKey)
            .Where(key => !Allowed.Any(allowed => allowed.Key.EndsWith('/') ? key.StartsWith(allowed.Key, StringComparison.Ordinal) : key == allowed.Key))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(offenders.Length == 0,
            "Start short-lived children through HostProcess.RunAsync (IntoChat.OS.Host.Execution), not a hand-built ProcessStartInfo:\n"
            + string.Join('\n', offenders));
    }

    [GeneratedRegex(@"\bHostProcess\s*\.\s*(?:RunAsync|Run|Detach)\b", RegexOptions.CultureInvariant)]
    private static partial Regex UnconfinedSpawn();

    // The engineering pipeline runs code a coder just wrote and coder CLIs that act on their own: every one of those
    // commands goes through EngineeringCommands and the Host's IConfinedProcessRunner, never an unconfined HostProcess.
    [Fact]
    public void TheWorkspaceModuleStartsCodersBuildsAndTestsOnlyThroughTheConfinedRunner()
    {
        var offenders = Repository.ProjectFiles("*.cs",
                path => UnconfinedSpawn().IsMatch(File.ReadAllText(path)),
                project => project.Name == "IntoChat.OS.Modules.Workspace")
            .Select(Repository.ProjectKey)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(offenders.Length == 0,
            "Run engineering commands through EngineeringCommands (IConfinedProcessRunner), not HostProcess:\n"
            + string.Join('\n', offenders));
    }

    [Fact]
    public void EveryAllowedSpawnSiteStillExists()
    {
        var missing = Allowed.Where(allowed => !File.Exists(Repository.FromProjectKey(allowed.Key))
                && !Directory.Exists(Repository.FromProjectKey(allowed.Key.TrimEnd('/'))))
            .Select(allowed => allowed.Key)
            .ToArray();
        Assert.True(missing.Length == 0, "Allowed spawn sites that no longer exist:\n" + string.Join('\n', missing));
    }

    [GeneratedRegex(@"""[A-Za-z0-9_-]+\.(?:bat|cmd)""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex UnrootedWindowsBatchLauncher();

    private static readonly string[] AllowedShimFilenames =
    [
        "\"intochat.cmd\"",
        "\"IntoChat.OS.UnitHost.cmd\"",
        "\"askpass.cmd\"",
    ];

    [Fact]
    public void CallersPassPlatformAgnosticCommandNamesNeverUnrootedWindowsBatchFiles()
    {
        var offenders = Repository.ProjectFiles("*.cs",
                path => UnrootedWindowsBatchLauncher()
                    .Matches(File.ReadAllText(path))
                    .Any(m => !AllowedShimFilenames.Contains(m.Value, StringComparer.OrdinalIgnoreCase)),
                project => project.Name.StartsWith("IntoChat", StringComparison.Ordinal) && !project.Name.Contains(".Tests", StringComparison.Ordinal))
            .Select(Repository.ProjectKey)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(offenders.Length == 0,
            "Pass bare command names (e.g. \"flutter\") to HostProcess so ExecutableLocator resolves absolute PATH/PATHEXT paths (unrooted .bat/.cmd breaks %~dp0 when WorkingDirectory differs):\n"
            + string.Join('\n', offenders));
    }
}
