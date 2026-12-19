using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.OS.Architecture.Tests.Unit;

public sealed class OsTestTierFacts
{
    private const string SolutionFile = "Intochat.OS.slnx";

    [Fact]
    public void UnitTierDoesNotReferenceClusterHostAspireTestingOrPlaywright()
    {
        var root = FindRepoRoot();
        var unitCsproj = Path.Combine(root, "tests", "IntoChat.OS.Tests.Unit", "IntoChat.OS.Tests.Unit.csproj");
        var refs = ProjectAndPackageReferences(unitCsproj).ToList();

        Assert.DoesNotContain(refs, r => r.Equals("Microsoft.Orleans.TestingHost", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, r => r.Equals("Aspire.Hosting.Testing", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, r => r.Contains("Playwright", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, r => r.Equals("DigitalBrain.Testing.Bdd", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, r => r.StartsWith("Reqnroll", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, r => r.Contains("ArchUnitNET", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, r => r.Equals("DigitalBrain.Deployment.Pulumi", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void IntegrationTierDoesNotReferenceAspireTestingOrPlaywright()
    {
        var root = FindRepoRoot();
        var integrationCsproj = Path.Combine(root, "tests", "IntoChat.OS.Tests.Integration", "IntoChat.OS.Tests.Integration.csproj");
        var refs = ProjectAndPackageReferences(integrationCsproj).ToList();

        Assert.DoesNotContain(refs, r => r.Equals("Aspire.Hosting.Testing", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, r => r.Contains("Playwright", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task EveryOsTestClassWithFactsOrTheoriesIsSealedOrAbstract()
    {
        var root = FindRepoRoot();
        var testsRoot = Path.Combine(root, "tests");
        var unsealed = new List<string>();

        foreach (var file in Directory.EnumerateFiles(testsRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (IsBuildArtifact(file))
            {
                continue;
            }

            var ct = TestContext.Current.CancellationToken;
            var tree = CSharpSyntaxTree.ParseText(await File.ReadAllTextAsync(file, ct), cancellationToken: ct);
            var rootNode = tree.GetCompilationUnitRoot(ct);

            foreach (var cls in rootNode.DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                if (!HasFactOrTheoryMember(cls))
                {
                    continue;
                }

                var isSealedOrAbstract = cls.Modifiers.Any(static m =>
                    m.IsKind(SyntaxKind.SealedKeyword) || m.IsKind(SyntaxKind.AbstractKeyword));

                if (!isSealedOrAbstract)
                {
                    unsealed.Add($"{Path.GetRelativePath(root, file)}: {cls.Identifier.Text}");
                }
            }
        }

        Assert.True(unsealed.Count == 0, "Unsealed test classes found:\n" + string.Join('\n', unsealed));
    }

    [Fact]
    public void EveryOsTestProjectIsRegisteredInSolutionWithoutDuplicateProjectReferences()
    {
        var root = FindRepoRoot();
        var slnxProjects = XDocument.Load(Path.Combine(root, SolutionFile))
            .Descendants("Project")
            .Select(p => p.Attribute("Path")?.Value.Replace('\\', '/'))
            .OfType<string>()
            .Where(p => p.StartsWith("tests/", StringComparison.OrdinalIgnoreCase))
            .Select(p => Path.GetFullPath(Path.Combine(root, p)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var onDiskTestProjects = Directory.EnumerateFiles(Path.Combine(root, "tests"), "*.csproj", SearchOption.AllDirectories)
            .Where(p => !IsBuildArtifact(p))
            .Select(Path.GetFullPath)
            .ToList();

        Assert.NotEmpty(onDiskTestProjects);
        foreach (var csproj in onDiskTestProjects)
        {
            Assert.True(slnxProjects.Contains(csproj), $"{Path.GetRelativePath(root, csproj)} is missing from {SolutionFile}.");

            var projectRefs = XDocument.Load(csproj)
                .Descendants("ProjectReference")
                .Select(r => r.Attribute("Include")?.Value)
                .OfType<string>()
                .Select(include => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(csproj)!, include.Replace('\\', '/'))))
                .ToList();

            var duplicates = projectRefs
                .GroupBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => Path.GetRelativePath(root, g.Key))
                .ToList();

            Assert.True(duplicates.Count == 0, $"Duplicate ProjectReference in {Path.GetFileName(csproj)}: {string.Join(", ", duplicates)}");
        }
    }

    private static bool HasFactOrTheoryMember(ClassDeclarationSyntax cls)
    {
        foreach (var member in cls.Members)
        {
            foreach (var attrList in member.AttributeLists)
            {
                foreach (var attr in attrList.Attributes)
                {
                    var name = attr.Name.ToString();
                    if (name is "Fact" or "FactAttribute" or "Xunit.Fact" or "Xunit.FactAttribute"
                        or "Theory" or "TheoryAttribute" or "Xunit.Theory" or "Xunit.TheoryAttribute")
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static IEnumerable<string> ProjectAndPackageReferences(string csproj)
    {
        var doc = XDocument.Load(csproj);
        var projectRefs = doc.Descendants("ProjectReference")
            .Select(r => r.Attribute("Include")?.Value)
            .OfType<string>()
            .Select(i => Path.GetFileNameWithoutExtension(i.Replace('\\', '/')));

        var packageRefs = doc.Descendants("PackageReference")
            .Select(r => r.Attribute("Include")?.Value)
            .OfType<string>();

        return projectRefs.Concat(packageRefs);
    }

    private static bool IsBuildArtifact(string path)
        => path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(part => part is "obj" or "bin");

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, SolutionFile)))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"{SolutionFile} not found above {AppContext.BaseDirectory}.");
    }
}
