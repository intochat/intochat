using System.Text.RegularExpressions;

namespace IntoChat.OS.Architecture.Tests.Unit;

// A document that authorizes deletion may only name paths that exist. OWED.md is the one list that
// says "this stays until then"; docs/ is what a new contributor reads first. A path that resolves to
// nothing sends both to a file that is not there (CLAUDE.md, documentation rules).
public sealed partial class DocumentedPathFacts
{
    // A backticked token with a slash: a file or directory under one of the repository's roots.
    [GeneratedRegex(@"`([A-Za-z0-9._\-/]+/[A-Za-z0-9._\-/]+)`", RegexOptions.CultureInvariant)]
    private static partial Regex BacktickedPath();

    private static readonly string[] Roots =
        ["src/", "framework/", "tests/", "docs/", "ui/", "openapi/", "eng/", ".github/", ".opencode/"];

    [Fact]
    public void EveryPathNamedInTheLedgerAndDocsExists()
    {
        var documents = new[] { Path.Combine(Repository.Root, "OWED.md") }
            .Concat(Directory.GetFiles(Path.Combine(Repository.Root, "docs"), "*.md", SearchOption.AllDirectories))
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
