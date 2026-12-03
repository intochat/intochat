using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.OS.Architecture.Tests.Unit;

// Wave 1 architecture ratchets:
// 1. Every backticked repo file path in OWED.md must still exist on disk (no stale debt references).
// 2. .github/workflows/nightly-e2e.yml must execute every *Facts class in IntoChat.OS.Tests.Browser (no orphaned suites).
// 3. No .csproj or Directory.Build.props under src/ may suppress DB0001-DB0050 via <NoWarn> (apart from the shrinking Wave 4 DB0033 list).
public sealed partial class StaleDebtAndWorkflowRatchetFacts
{
    private static readonly string[] Wave4PendingDb0033Projects =
    [
        "IntoChat.OS.Modules.Infrastructure.csproj",
        "IntoChat.OS.Modules.Plugins.csproj",
    ];
    private const int Wave4PendingDb0033ProjectsCap = 2;

    [GeneratedRegex(@"`((?:framework|tests|deploy|" + ModuleFolderFacts.SourceFolder + @")/[^`]+)`", RegexOptions.CultureInvariant)]
    private static partial Regex BacktickedRepoPath();

    [GeneratedRegex(@"^DB00(?:0[1-9]|[1-4][0-9]|50)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex DigitalBrainAnalyzerRule();

    [Fact]
    public void EveryBacktickedRepoPathInOwedMdExistsOnDisk()
    {
        var owedPath = Path.Combine(Repository.Root, "OWED.md");
        Assert.True(File.Exists(owedPath), "OWED.md is missing from repository root.");

        var lines = File.ReadAllLines(owedPath);
        var (matchedCount, missing) = FindMissingOwedPaths(Repository.Root, lines);

        Assert.True(matchedCount > 0, "Expected at least one backticked repository path in OWED.md so the check cannot pass vacuously.");
        Assert.True(missing.Count == 0, "OWED.md references deleted or non-existent repository paths:\n" + string.Join('\n', missing));
    }

    [Fact]
    public void OwedMdChallengerCatchesMissingBacktickedPath()
    {
        var (_, missing) = FindMissingOwedPaths(
            Repository.Root,
            [$"- Broken item in `{ModuleFolderFacts.SourceFolder}/Does/Not/Exist.cs:42` and `deploy/Pulumi.yaml`."]);

        Assert.Equal(2, missing.Count);
    }

    [Fact]
    public void NightlyE2EWorkflowDoesNotOrphanAnyBrowserFactsClass()
    {
        var browserDir = Repository.ProjectNamed("IntoChat.OS.Tests.Browser").Directory;
        var factsClasses = Directory.EnumerateFiles(browserDir, "*Facts.cs", SearchOption.AllDirectories)
            .SelectMany(path => SyntaxCache.Get(path).Root.DescendantNodes()
                .OfType<ClassDeclarationSyntax>()
                .Select(cls => cls.Identifier.Text)
                .Where(name => name.EndsWith("Facts", StringComparison.Ordinal)))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.NotEmpty(factsClasses);

        var nightlyPath = Path.Combine(Repository.Root, ".github", "workflows", "nightly-e2e.yml");
        var nightly = File.ReadAllText(nightlyPath);

        var orphaned = FindOrphanedBrowserFacts(nightly, factsClasses);
        Assert.True(orphaned.Count == 0, "nightly-e2e.yml orphans IntoChat.OS.Tests.Browser *Facts classes:\n" + string.Join('\n', orphaned));
    }

    [Fact]
    public void NightlyWorkflowChallengerFlagsFilteredRunMissingAFactsClass()
    {
        const string filteredWorkflow = """
            run: dotnet test --no-build -c Release --project tests/IntoChat.OS.Tests.Browser/IntoChat.OS.Tests.Browser.csproj -- --filter-class "*FirstFacts*"
            """;

        var orphaned = FindOrphanedBrowserFacts(filteredWorkflow, ["FirstFacts", "SecondFacts"]);

        Assert.Equal(["SecondFacts"], orphaned);
        Assert.Empty(FindOrphanedBrowserFacts(
            "run: dotnet test --no-build -c Release --project tests/IntoChat.OS.Tests.Browser/IntoChat.OS.Tests.Browser.csproj",
            ["FirstFacts", "SecondFacts"]));
    }

    [Fact]
    public void ZeroSourceProjectsSuppressDigitalBrainAnalyzersInNoWarn()
    {
        Assert.Equal(Wave4PendingDb0033ProjectsCap, Wave4PendingDb0033Projects.Length);

        var sourceRoot = Path.Combine(Repository.Root, ModuleFolderFacts.SourceFolder);
        var projectFiles = Directory.EnumerateFiles(sourceRoot, "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(sourceRoot, "Directory.Build.props", SearchOption.AllDirectories))
            .Where(path => !IsBuildArtifactPath(path))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.NotEmpty(projectFiles);

        var suppressed = new List<string>();
        var pendingSeen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in projectFiles)
        {
            var rules = FindSuppressedDigitalBrainRules(XDocument.Load(file));
            if (rules.Count == 0)
            {
                continue;
            }

            var fileName = Path.GetFileName(file);
            if (rules.Count == 1
                && string.Equals(rules[0], "DB0033", StringComparison.OrdinalIgnoreCase)
                && Wave4PendingDb0033Projects.Contains(fileName, StringComparer.Ordinal))
            {
                pendingSeen.Add(fileName);
                continue;
            }

            suppressed.Add($"{Repository.Relative(file)}: {string.Join(", ", rules)}");
        }

        var stalePending = Wave4PendingDb0033Projects
            .Except(pendingSeen, StringComparer.Ordinal)
            .Select(name => $"{name}: no longer suppresses DB0033; remove from Wave4PendingDb0033Projects and lower Wave4PendingDb0033ProjectsCap")
            .ToArray();

        Assert.True(suppressed.Count == 0, "Source .csproj / Directory.Build.props must not suppress DB0001-DB0050 via <NoWarn>:\n" + string.Join('\n', suppressed));
        Assert.True(stalePending.Length == 0, string.Join('\n', stalePending));
    }

    [Fact]
    public void NoWarnChallengerCatchesDb0033Suppression()
    {
        var doc = XDocument.Parse("""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <NoWarn>$(NoWarn);DB0033;CA1812</NoWarn>
              </PropertyGroup>
            </Project>
            """);

        Assert.Equal(["DB0033"], FindSuppressedDigitalBrainRules(doc));
    }

    private static (int MatchedCount, List<string> Missing) FindMissingOwedPaths(string root, IReadOnlyList<string> lines)
    {
        var matchedCount = 0;
        var missing = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            foreach (Match match in BacktickedRepoPath().Matches(lines[i]))
            {
                matchedCount++;
                var raw = match.Groups[1].Value;
                var withoutLine = Regex.Replace(raw, @":\d+$", string.Empty, RegexOptions.CultureInvariant);
                var full = Path.Combine(root, withoutLine.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(full) && !Directory.Exists(full))
                {
                    missing.Add($"OWED.md:{i + 1} -> `{raw}`");
                }
            }
        }

        return (matchedCount, missing);
    }

    private static List<string> FindOrphanedBrowserFacts(string workflowYaml, IReadOnlyList<string> factsClasses)
    {
        if (!workflowYaml.Contains("IntoChat.OS.Tests.Browser.csproj", StringComparison.Ordinal))
        {
            return [.. factsClasses];
        }

        // Unfiltered assembly execution runs every *Facts class in the project.
        var filterMatches = Regex.Matches(workflowYaml, @"--filter-class\s+""?(?<pattern>[^\s""]+)""?", RegexOptions.CultureInvariant);
        if (filterMatches.Count == 0)
        {
            return [];
        }

        var patterns = filterMatches.Select(m => m.Groups["pattern"].Value).ToArray();
        return
        [
            .. factsClasses.Where(cls => !patterns.Any(pattern =>
                pattern.Contains(cls, StringComparison.Ordinal)))
        ];
    }

    private static List<string> FindSuppressedDigitalBrainRules(XDocument doc)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var element in doc.Descendants().Where(e => e.Name.LocalName == "NoWarn"))
        {
            foreach (var token in element.Value.Split([';', ',', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (DigitalBrainAnalyzerRule().IsMatch(token))
                {
                    found.Add(token.ToUpperInvariant());
                }
            }
        }

        return [.. found.Order(StringComparer.Ordinal)];
    }

    private static bool IsBuildArtifactPath(string path)
    {
        var normalized = path.Replace('\\', '/');
        return normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase);
    }
}
