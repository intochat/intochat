using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace IntoChat.OS.Architecture.Tests.Unit;

// The solution mirrors the disk. A project sits in the solution folder of the directory that holds it,
// with a trailing Contracts/Generators/tests segment folded into the unit above it, and projects that sit
// directly under src/ or tests/ grouped at that root. No project sits at the solution root; FIX_LAYOUT=1 heals.
public sealed class RepositoryLayoutFacts
{
    private const string Prefix = "IntoChat.OS.";

    // FIX_LAYOUT=1 rewrites Intochat.OS.slnx from disk and verifies the rewrite instead of only failing.
    private static readonly bool FixLayout = Environment.GetEnvironmentVariable("FIX_LAYOUT") == "1";

    private static readonly Dictionary<string, string> RootNamespaces = new(StringComparer.Ordinal)
    {
        ["IntoChat.OS.Modules.Roslyn"] = "IntoChat.OS.Modules.Microsoft.Roslyn",
    };

    [Fact]
    public void EveryProjectHasOneSolutionEntryInItsPhysicalGroup()
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var disk = Repository.SourceFiles(Repository.SourceRoot, "*.csproj",
                path => !Repository.Relative(path).Split('/').Any(part => part is "framework" or "features" or "artifacts" or "templates"))
            .Select(Repository.Relative).Order().ToArray();
        var solution = FixLayout ? WriteSolutionFromDisk(disk) : Repository.Solution;
        var entries = solution.Descendants("Project").Where(entry => !Repository.IsFrameworkEntry(entry) && !Repository.IsFeatureEntry(entry)).ToArray();
        var paths = entries.Select(entry => entry.Attribute("Path")!.Value.Replace('\\', '/')).ToArray();
        Assert.Equal(paths.Length, paths.Distinct(comparer).Count());
        Assert.True(disk.SequenceEqual(paths.Order(), comparer),
            "Solution entries differ from the projects on disk; fix with FIX_LAYOUT=1.\nOn disk only: "
            + string.Join(", ", disk.Except(paths, comparer)) + "\nIn the solution only: " + string.Join(", ", paths.Except(disk, comparer)));
        var modulesRoot = Repository.Relative(Repository.ModulesRoot);
        var componentsRoot = Repository.Relative(Repository.ComponentsRoot);
        foreach (var entry in entries)
        {
            var path = entry.Attribute("Path")!.Value.Replace('\\', '/');
            var directory = Path.GetDirectoryName(path)!.Replace('\\', '/');
            var name = Path.GetFileNameWithoutExtension(path);
            var folderName = Path.GetFileName(directory);
            Assert.True(folderName == name
                    || name == Prefix + folderName
                    || name == "IntoChat.OS.Modules." + folderName
                    || (folderName == "Contracts" && name == "IntoChat.OS.Modules." + Path.GetFileName(Path.GetDirectoryName(directory)) + ".Contracts")
                    || (folderName == "Generators" && name == "IntoChat.OS.Modules." + Path.GetFileName(Path.GetDirectoryName(directory)) + ".Generators")
                    // A component: src/Components/<Name>/IntoChat.<Name>.csproj and <Name>/Contracts/IntoChat.<Name>.Contracts.csproj.
                    || (Path.GetDirectoryName(directory)!.Replace('\\', '/') == componentsRoot && name == "IntoChat." + folderName)
                    || (folderName == "Contracts" && Path.GetDirectoryName(Path.GetDirectoryName(directory))!.Replace('\\', '/') == componentsRoot
                        && name == "IntoChat." + Path.GetFileName(Path.GetDirectoryName(directory)) + ".Contracts"),
                $"{path} directory '{folderName}' is not the project name.");
            var group = directory[..directory.LastIndexOf('/')];
            var folder = entry.Parent!.Name.LocalName == "Folder" ? entry.Parent.Attribute("Name")!.Value : null;
            // Every project MUST sit in its physical solution folder; a flat root entry (null) can never pass.
            var expected = ExpectedFolder(directory);
            Assert.Equal(expected, folder);
            var isTest = name.EndsWith(".Tests", StringComparison.Ordinal) || name.Contains(".Tests.", StringComparison.Ordinal);
            if (isTest && directory.StartsWith(modulesRoot + "/", StringComparison.Ordinal))
            {
                Assert.True(Path.GetFileName(group) == "tests", $"Module test project {path} belongs under its module's tests/ directory.");
            }
            var project = XDocument.Load(Path.Combine(Repository.Root, path));
            foreach (var reference in project.Descendants("ProjectReference"))
            {
                var include = reference.Attribute("Include")!.Value;
                if (include.Contains('@', StringComparison.Ordinal))
                {
                    continue;
                }
                // The OS references its modules by glob; the catalog facts check that closure.
                if (include.Contains('*', StringComparison.Ordinal))
                {
                    continue;
                }
                Assert.True(File.Exists(Path.Combine(Repository.Root, directory, include.Replace('\\', '/'))), $"Broken project reference: {path} -> {include}");
            }
            foreach (var property in project.Descendants().Where(element => element.Name.LocalName is "RootNamespace" or "AssemblyName" or "PackageId"))
            {
                // A component's package ids are not checked: the rule that read them went with ComponentFacts.
                if (property.Name.LocalName == "PackageId" && directory.StartsWith(componentsRoot + "/", StringComparison.Ordinal))
                {
                    continue;
                }
                var expectedValue = property.Name.LocalName == "RootNamespace" ? RootNamespaces.GetValueOrDefault(name, name) : name;
                Assert.Equal(expectedValue, property.Value);
            }
        }
    }

    // framework/{src,tests,templates}/<Name>/<Name>.csproj sits in the solution folder named by its group
    // (/framework/src/ ...); template payloads under content/ are not solution projects.
    [Fact]
    public void EveryFrameworkProjectHasOneSolutionEntryInItsFrameworkGroup()
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var entries = Repository.Solution.Descendants("Project").Where(Repository.IsFrameworkEntry).ToArray();
        if (!Directory.Exists(Path.Combine(Repository.Root, Repository.FrameworkDirectory)))
        {
            Assert.Empty(entries);
            return;
        }
        var paths = entries.Select(entry => entry.Attribute("Path")!.Value.Replace('\\', '/')).Order().ToArray();
        var disk = Repository.SourceFiles(Repository.FrameworkRoot, "*.csproj", path => !path.Split(Path.DirectorySeparatorChar).Contains("content"))
            .Select(Repository.Relative).Order().ToArray();
        Assert.True(disk.SequenceEqual(paths, comparer), "Framework solution entries differ from framework/ on disk; fix with FIX_LAYOUT=1.");
        foreach (var entry in entries)
        {
            var path = entry.Attribute("Path")!.Value.Replace('\\', '/');
            var group = path[..path.LastIndexOf('/', path.LastIndexOf('/') - 1)];
            Assert.Equal("/" + group + "/", entry.Parent!.Attribute("Name")?.Value);
        }
    }

    [Fact]
    public void EveryCompiledFeatureProjectHasOneSolutionEntryInItsFeatureGroup()
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var entries = Repository.Solution.Descendants("Project").Where(Repository.IsFeatureEntry).ToArray();
        var paths = entries.Select(entry => entry.Attribute("Path")!.Value.Replace('\\', '/')).Order().ToArray();
        var disk = Repository.SourceFiles(Repository.FeatureRoot, "*.csproj").Select(Repository.Relative).Order().ToArray();
        Assert.True(disk.SequenceEqual(paths, comparer), "Compiled feature solution entries differ from features/ on disk.");
        foreach (var entry in entries)
        {
            var path = entry.Attribute("Path")!.Value.Replace('\\', '/');
            var group = path[..path.LastIndexOf('/', path.LastIndexOf('/') - 1)];
            Assert.Equal("/" + group + "/", entry.Parent!.Attribute("Name")?.Value);
        }
    }

    private static readonly HashSet<string> NonArchitectureSolutionProjects = new(StringComparer.Ordinal)
    {
        "IntoChat.OS.Desktop",
        "IntoChat.OS.Sandbox",
    };

    [Fact]
    public void EveryProductionSolutionProjectIsLoadedInProductionArchitecture()
    {
        var loaded = ProductionArchitecture.Assemblies
            .Select(static assembly => assembly.GetName().Name!)
            .ToHashSet(StringComparer.Ordinal);

        var expected = Repository.Projects.Values
            .Where(static project => !Repository.IsTestProject(project)
                && !project.Name.EndsWith(".Generators", StringComparison.Ordinal)
                && !NonArchitectureSolutionProjects.Contains(project.Name))
            .Select(static project => project.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        var missing = expected.Where(name => !loaded.Contains(name)).ToArray();
        Assert.True(
            missing.Length == 0,
            "Production solution projects missing from ProductionArchitecture.Assemblies (check ArchitectureProject glob in IntoChat.OS.Architecture.Tests.Unit.csproj):\n"
            + string.Join('\n', missing));

        var leakedTests = loaded.Where(static name => name.EndsWith(".Tests", StringComparison.Ordinal) || name.Contains(".Tests.", StringComparison.Ordinal)).ToArray();
        Assert.True(leakedTests.Length == 0, "Test assemblies leaked into ProductionArchitecture.Assemblies:\n" + string.Join('\n', leakedTests));
    }

    [Fact]
    public void OnlyDesktopLauncherProjectReferencesVelopackAndSovereignKernelNeverReferencesDesktop()
    {
        Assert.DoesNotContain(
            Repository.Projects.Keys,
            static name => name.Contains("Appliance", StringComparison.OrdinalIgnoreCase));

        var velopackUsers = Repository.Projects.Values
            .Where(static project => Repository.PackageReferences(project.Path)
                .Any(static pkg => pkg.Equals("Velopack", StringComparison.OrdinalIgnoreCase)
                    || pkg.StartsWith("Velopack.", StringComparison.OrdinalIgnoreCase)))
            .Select(static project => project.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["IntoChat.OS.Desktop"], velopackUsers);

        var desktopConsumers = Repository.Projects.Values
            .Where(static project => !Repository.IsTestProject(project)
                && Repository.References(project.Path).Contains("IntoChat.OS.Desktop", StringComparer.OrdinalIgnoreCase))
            .Select(static project => project.Name)
            .ToArray();

        Assert.Empty(desktopConsumers);
    }

    // The solution folder a project must sit in: the directory that holds it, with a trailing
    // Contracts/Generators/tests segment folded into the unit above it. A project directly under
    // src/ or tests/ is grouped at that root. Never null: no project sits at the solution root.
    private static string ExpectedFolder(string directory)
    {
        var parts = directory.Split('/');
        var length = parts.Length > 1 && parts[^1] is "Contracts" or "Generators" or "tests" ? parts.Length - 1 : parts.Length;
        return length == 2 && parts[0] is Repository.SourceFolder or "tests"
            ? "/" + parts[0] + "/"
            : "/" + string.Join('/', parts, 0, length) + "/";
    }

    // FIX_LAYOUT=1: rebuild Intochat.OS.slnx so every project sits in ExpectedFolder, preserving the
    // framework and feature groups verbatim, then return the reloaded solution so the fact still verifies.
    private static XDocument WriteSolutionFromDisk(string[] disk)
    {
        var preserved = Repository.Solution.Root!.Elements("Folder")
            .Where(folder => folder.Attribute("Name")!.Value.StartsWith("/framework/", StringComparison.Ordinal)
                || folder.Attribute("Name")!.Value.StartsWith("/features/", StringComparison.Ordinal))
            .Select(folder => new XElement(folder));
        var grouped = disk
            .GroupBy(ExpectedFolder, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new XElement("Folder",
                new XAttribute("Name", group.Key),
                group.Order(StringComparer.Ordinal).Select(path => new XElement("Project", new XAttribute("Path", path)))));
        var document = new XDocument(new XElement("Solution", preserved, grouped));
        var file = Path.Combine(Repository.Root, Repository.SolutionFile);
        using (var writer = XmlWriter.Create(file, new XmlWriterSettings { OmitXmlDeclaration = true, Indent = true, IndentChars = "  " }))
        {
            document.Save(writer);
        }
        return XDocument.Load(file);
    }
}
