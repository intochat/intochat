namespace IntoChat.Architecture.Tests.Unit;

public sealed class DocHygieneFacts
{
    private static readonly string[] ForbiddenTokens =
    [
        "src/IntoChat.",
        "src/Modules/",
        "src/Components/",
        "src/Features/",
        "Cowork/",
        @"E:\intochat\RND",
        "Nordlys AS",
        "design/SPEC.md",
    ];

    private static readonly string[] RequiredCanonicalDocs =
    [
        "VISION.md",
        "AGENTS.md",
        "design/DESIGN.md",
        "design/EXPORT.md",
        "docs/specs/product-spec.md",
        "docs/adr/README.md",
        "docs/v2/README.md",
    ];

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "IntoChat.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate IntoChat.slnx above " + AppContext.BaseDirectory);
    }

    private static IEnumerable<string> EnumerateActiveDocs(string root)
    {
        string[] rootDocs = ["VISION.md", "AGENTS.md", "GEMINI.md", "CONTRIBUTING.md"];
        foreach (var file in rootDocs)
        {
            var fullPath = Path.Combine(root, file);
            if (File.Exists(fullPath))
            {
                yield return fullPath;
            }
        }

        var templatesPrefix = Path.Combine(root, "docs", "_templates") + Path.DirectorySeparatorChar;
        foreach (var folder in new[] { "design", "docs" })
        {
            var dirPath = Path.Combine(root, folder);
            if (!Directory.Exists(dirPath))
            {
                continue;
            }

            foreach (var md in Directory.EnumerateFiles(dirPath, "*.md", SearchOption.AllDirectories))
            {
                if (!md.StartsWith(templatesPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    yield return md;
                }
            }
        }
    }

    [Fact]
    public void CanonicalVisionDesignSpecAndAdrDocumentsExist()
    {
        var root = FindRepoRoot();
        var missing = RequiredCanonicalDocs
            .Where(rel => !File.Exists(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar))))
            .ToArray();

        Assert.Empty(missing);
    }

    [Fact]
    public void ActiveDocumentationContainsZeroStaleLegacyOrLeakedPaths()
    {
        var root = FindRepoRoot();
        var violations = new List<string>();

        foreach (var file in EnumerateActiveDocs(root))
        {
            var content = File.ReadAllText(file);
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            foreach (var token in ForbiddenTokens)
            {
                if (content.Contains(token, StringComparison.Ordinal))
                {
                    violations.Add($"{rel} contains forbidden '{token}'");
                }
            }
        }

        Assert.Empty(violations);
    }
}
