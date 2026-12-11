using System.Text.RegularExpressions;

namespace IntoChat.OS.Architecture.Tests.Unit;

// A document may only name paths that exist, so a path a reader follows lands on a file that is there
// (CLAUDE.md, documentation rules).
public sealed partial class DocumentedPathFacts
{
    // A backticked token with a slash: a file or directory under one of the repository's roots.
    [GeneratedRegex(@"`([A-Za-z0-9._\-/]+/[A-Za-z0-9._\-/]+)`", RegexOptions.CultureInvariant)]
    private static partial Regex BacktickedPath();

    private static readonly string[] Roots =
        ["src/", "framework/", "tests/", "docs/", "ui/", "openapi/", "eng/", ".github/", ".opencode/"];

    [Fact]
    public void EveryPathNamedInDocsExists()
    {
        var documents = Directory.GetFiles(Path.Combine(Repository.Root, "docs"), "*.md", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(Path.Combine(Repository.Root, "framework", "docs"), "*.md", SearchOption.AllDirectories))
            .ToArray();
        Assert.NotEmpty(documents);

        var missing = new List<string>();
        foreach (var document in documents)
        {
            foreach (Match match in BacktickedPath().Matches(File.ReadAllText(document)))
            {
                var path = match.Groups[1].Value.TrimEnd('.', ',', ';', ':');
                if (!Roots.Any(root => path.StartsWith(root, StringComparison.Ordinal)))
                {
                    continue;
                }
                if (path.IndexOfAny(['{', '}', '*', '<', '>']) >= 0)
                {
                    continue;
                }
                if (!File.Exists(Path.Combine(Repository.Root, path)) && !Directory.Exists(Path.Combine(Repository.Root, path)))
                {
                    missing.Add($"{Repository.Relative(document)}: `{path}`");
                }
            }
        }

        Assert.True(missing.Count == 0,
            "A document names a path that is not in the tree. Fix the sentence or restore the file:\n"
            + string.Join('\n', missing));
    }
}
