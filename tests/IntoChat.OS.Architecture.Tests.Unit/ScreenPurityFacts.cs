using System.Text.RegularExpressions;

namespace IntoChat.OS.Architecture.Tests.Unit;

// Compiled screens in IntoChat.OS.Apps are pure Orleans/UI aggregates: they must never spawn OS
// processes or instantiate raw HttpClient sockets directly. Side effects belong behind injected
// host ports or [Slot] Neurons so unit tests and headless grains never pop desktop browsers or
// perform hidden network I/O.
public sealed partial class ScreenPurityFacts
{
    [GeneratedRegex(@"\b(?:Process\.Start|ProcessStartInfo|UseShellExecute)\b", RegexOptions.CultureInvariant)]
    private static partial Regex ProcessSpawnPattern();

    [GeneratedRegex(@"\bnew\s+HttpClient\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex DirectHttpClientPattern();

    [Fact]
    public void AppsProjectNeverSpawnsOsProcesses()
    {
        var files = AppsSourceFiles();
        Assert.NotEmpty(files);

        var offenders = FindMatches(files, ProcessSpawnPattern());
        Assert.True(
            offenders.Length == 0,
            "IntoChat.OS.Apps screens must never spawn OS processes (Process.Start / ProcessStartInfo / UseShellExecute). "
            + "Delegate host actions through injected ports or [Slot] Neurons:\n"
            + string.Join('\n', offenders));
    }

    [Fact]
    public void AppsProjectNeverInstantiatesHttpClientDirectly()
    {
        var files = AppsSourceFiles();
        Assert.NotEmpty(files);

        var offenders = FindMatches(files, DirectHttpClientPattern());
        Assert.True(
            offenders.Length == 0,
            "IntoChat.OS.Apps screens must never instantiate HttpClient directly (new HttpClient(...)). "
            + "Communicate exclusively via [Slot] Neurons and ports:\n"
            + string.Join('\n', offenders));
    }

    private static string[] AppsSourceFiles()
        => Repository.SourceFiles(Repository.ProjectNamed("IntoChat.OS.Apps").Directory, "*.cs")
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();

    private static string[] FindMatches(string[] files, Regex pattern)
    {
        var matches = new List<string>();
        foreach (var path in files)
        {
            var lines = File.ReadAllLines(path);
            for (var i = 0; i < lines.Length; i++)
            {
                if (pattern.IsMatch(lines[i]))
                {
                    matches.Add($"{Repository.Relative(path)}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }

        return matches.ToArray();
    }
}
