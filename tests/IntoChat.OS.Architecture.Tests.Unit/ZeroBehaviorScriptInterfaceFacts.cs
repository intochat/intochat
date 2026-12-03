using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.OS.Architecture.Tests.Unit;

// Wave 2: Behavior scripts are pure top-level C# statements using Brain.On<T>().
// No IBehaviorScript interface exists anywhere in production types or sources, and every embedded
// behavior script under Scripts/ and Experiences/ parses cleanly with top-level statements.
public sealed partial class ZeroBehaviorScriptInterfaceFacts
{
    [GeneratedRegex(@"(?::\s*[\w.]*\bIBehaviorScript\b|\binterface\s+IBehaviorScript\b)", RegexOptions.CultureInvariant)]
    private static partial Regex BehaviorScriptDeclaration();

    [Fact]
    public void ProductionArchitectureContainsZeroIBehaviorScriptTypes()
    {
        var matches = ProductionArchitecture.Types
            .Where(t => string.Equals(t.Name, "IBehaviorScript", StringComparison.Ordinal))
            .Select(t => t.FullName)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(matches);
    }

    [Fact]
    public void SourceFilesContainZeroIBehaviorScriptDeclarationsAndBehaviorScriptsUseTopLevelStatements()
    {
        var ct = TestContext.Current.CancellationToken;
        var productionSrcDir = Path.Combine(Repository.Root, ModuleFolderFacts.SourceFolder);
        var allSourceFiles = Repository.SourceFiles(productionSrcDir, "*.cs")
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.NotEmpty(allSourceFiles);

        var declarationOffenders = new List<string>();
        foreach (var src in SyntaxCache.GetAll(allSourceFiles))
        {
            if (BehaviorScriptDeclaration().IsMatch(src.Text))
            {
                declarationOffenders.Add(Repository.Relative(src.FullPath));
            }
        }

        Assert.True(
            declarationOffenders.Count == 0,
            "Production sources must contain zero `: IBehaviorScript` or `interface IBehaviorScript` declarations:\n"
            + string.Join('\n', declarationOffenders));

        var behaviorScripts = FindEmbeddedBehaviorScriptFiles();
        Assert.NotEmpty(behaviorScripts);

        var scriptOffenders = new List<string>();
        foreach (var src in SyntaxCache.GetAll(behaviorScripts))
        {
            var errors = src.Tree.GetDiagnostics(ct)
                .Where(static d => d.Severity == DiagnosticSeverity.Error)
                .Select(d => d.GetMessage())
                .ToArray();
            if (errors.Length > 0)
            {
                scriptOffenders.Add($"{Repository.Relative(src.FullPath)}: parse errors: {string.Join("; ", errors)}");
                continue;
            }

            if (!src.Root.Members.OfType<GlobalStatementSyntax>().Any())
            {
                scriptOffenders.Add($"{Repository.Relative(src.FullPath)}: expected non-empty top-level statements (GlobalStatementSyntax).");
            }
        }

        Assert.True(
            scriptOffenders.Count == 0,
            "Embedded behavior scripts must parse cleanly with top-level statements:\n"
            + string.Join('\n', scriptOffenders));
    }

    private static string[] FindEmbeddedBehaviorScriptFiles()
    {
        var found = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var project in Repository.Projects.Values)
        {
            var fullDir = Path.GetFullPath(project.Directory);
            if (!fullDir.StartsWith(Path.GetFullPath(Path.Combine(Repository.Root, ModuleFolderFacts.SourceFolder)), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                continue;
            }

            var doc = XDocument.Load(project.Path);
            foreach (var include in doc.Descendants("EmbeddedResource").Select(static e => e.Attribute("Include")?.Value).Where(static v => v is not null))
            {
                var normalized = include!.Replace('\\', '/');
                if (!normalized.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (normalized.StartsWith("Scripts/", StringComparison.OrdinalIgnoreCase)
                    || normalized.StartsWith("Experiences/", StringComparison.OrdinalIgnoreCase))
                {
                    var folderName = normalized[..normalized.IndexOf('/', StringComparison.Ordinal)];
                    var root = Path.Combine(project.Directory, folderName);
                    if (Directory.Exists(root))
                    {
                        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
                        {
                            found.Add(Path.GetFullPath(file));
                        }
                    }
                }
            }
        }

        return [.. found.Order(StringComparer.Ordinal)];
    }
}
