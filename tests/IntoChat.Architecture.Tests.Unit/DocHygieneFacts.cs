using System.Text.RegularExpressions;

namespace IntoChat.Architecture.Tests.Unit;

public sealed partial class DocHygieneFacts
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
        "IntoChatOS:Modules:",
        "IntoChatOS__Modules__",
        "IntoChat.OS.Modules.",
        "IntoChat.OS.Core",
        "IntoChat.OS.AppHost",
        "os/IntoChat.OS/Contexts/",
        "software/AI/",
        "software/Workspace/",
        "software/intochat/ino",
        "InoAgentRuntime",
        "@Ino",
        "docs/ino-",
    ];

    private static readonly string[] RequiredCanonicalDocs =
    [
        "VISION.md",
        "AGENTS.md",
        "design/DESIGN.md",
        "design/EXPORT.md",
        "docs/README.md",
        "docs/specs/product-spec.md",
        "docs/specs/software-sdk-standard.md",
        "docs/specs/assistant-and-memory.md",
        "docs/guides/getting-started.md",
        "docs/guides/development-workflow.md",
        "docs/adr/README.md",
        "docs/v2/README.md",
    ];

    [GeneratedRegex(@"```[\s\S]*?```", RegexOptions.Compiled)]
    private static partial Regex FencedCodeBlockRegex();

    [GeneratedRegex(@"\[[^\]]+\]\(([^)\s]+)\)", RegexOptions.Compiled)]
    private static partial Regex MarkdownLinkRegex();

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

    private static IEnumerable<string> EnumerateActiveDocs(string root, bool includeReadme = false)
    {
        string[] rootDocs = includeReadme
            ? ["README.md", "VISION.md", "AGENTS.md", "GEMINI.md", "CONTRIBUTING.md"]
            : ["VISION.md", "AGENTS.md", "GEMINI.md", "CONTRIBUTING.md"];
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
    public void DocsRootContainsOnlyReadmeIndex()
    {
        var root = FindRepoRoot();
        var docsDir = Path.Combine(root, "docs");
        var topLevel = Directory.EnumerateFiles(docsDir, "*.md", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .OrderBy(static x => x, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        Assert.Equal(["README.md"], topLevel);
    }

    [Fact]
    public void ActiveDocumentationContainsZeroStaleLegacyOrLeakedPaths()
    {
        var root = FindRepoRoot();
        var violations = new List<string>();

        foreach (var file in EnumerateActiveDocs(root, includeReadme: true))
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

    [Fact]
    public void ActiveDocumentationHasZeroBrokenRelativeMarkdownLinks()
    {
        var root = FindRepoRoot();
        var broken = new List<string>();

        foreach (var file in EnumerateActiveDocs(root, includeReadme: true))
        {
            var stripped = FencedCodeBlockRegex().Replace(File.ReadAllText(file), string.Empty);
            var dir = Path.GetDirectoryName(file)!;
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');

            foreach (Match match in MarkdownLinkRegex().Matches(stripped))
            {
                var target = match.Groups[1].Value.Split('#')[0];
                if (!target.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
                    target.Contains("://", StringComparison.Ordinal) ||
                    target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ||
                    target.Contains('<', StringComparison.Ordinal))
                {
                    continue;
                }

                var resolved = Path.GetFullPath(Path.Combine(dir, target.Replace('/', Path.DirectorySeparatorChar)));
                if (!File.Exists(resolved))
                {
                    broken.Add($"{rel} -> {target}");
                }
            }
        }

        Assert.Empty(broken);
    }
}
