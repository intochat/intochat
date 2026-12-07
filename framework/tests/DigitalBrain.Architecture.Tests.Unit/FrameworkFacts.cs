using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DigitalBrain.Architecture.Tests.Unit;

// The framework rings: the core references only the analyzer (and zero runtime/ASP.NET/Orleans packages).
public sealed class VocabularyRingFacts
{
    // The host-conformance kit is packable: a consumer runs it against its own host without Azure.
    [Fact]
    public void TestingSiloReferencesNoAzure()
    {
        var project = Repository.ProjectNamed("DigitalBrain.Testing.Silo").Path;
        Assert.Equal(["DigitalBrain.Runtime.Orleans", "DigitalBrain.Testing"], Repository.ProjectReferences(project).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(Repository.PackageReferences(project), package => package.Contains("Azure", StringComparison.OrdinalIgnoreCase));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(project)!, "Conformance", "Host", "HostConformanceFacts.cs")));
    }

    // R10: the core's only project reference is the analyzer (analyzer-only).
    [Fact]
    public void Core_references_only_the_analyzer_as_analyzer()
    {
        Assert.Equal(["DigitalBrain.Analyzers"], Repository.ProjectReferences(Repository.ProjectNamed("DigitalBrain").Path).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Core_projects_reference_only_allowed_packages()
    {
        string[] expected = ["Microsoft.Extensions.Configuration.Binder", "Microsoft.Extensions.Http"];
        Assert.Equal(expected, Repository.PackageReferences(Repository.ProjectNamed("DigitalBrain").Path).Order(StringComparer.Ordinal));
    }
}

// V-02: no Orleans library anywhere in the restore graph of the core-side projects.
public sealed class CoreHasNoOrleansFacts
{
    public static readonly TheoryData<string> CoreProjects = new() { "DigitalBrain", "DigitalBrain.Identity.Local", "DigitalBrain.Simulation", "DigitalBrain.Testing", "DigitalBrain.Testing.Bdd", "DigitalBrain.Analyzers", "DigitalBrain.Runtime.Http", "DigitalBrain.Deployment.Pulumi" };

    [Theory]
    [MemberData(nameof(CoreProjects))]
    public void Restore_graph_has_no_orleans(string name)
    {
        var project = Repository.ProjectNamed(name);
        Assert.True(File.Exists(project.Path), project.Path);
        var assets = Repository.AssetsFile(project);
        Assert.True(File.Exists(assets), $"{assets} is missing; restore {name} first.");

        using var document = JsonDocument.Parse(File.ReadAllText(assets));
        var libraries = document.RootElement.GetProperty("libraries").EnumerateObject().Select(library => library.Name).ToList();

        Assert.DoesNotContain(libraries, library => library.StartsWith("Microsoft.Orleans", StringComparison.OrdinalIgnoreCase)
            || library.StartsWith("Orleans.", StringComparison.OrdinalIgnoreCase));
    }

    // 04-03 (CORE-01, T-04-08): the built core assemblies reference no Orleans assembly and declare no Orleans namespace.
    public static readonly TheoryData<string> CoreAssemblies = new() { "DigitalBrain", "DigitalBrain.Identity.Local", "DigitalBrain.Simulation", "DigitalBrain.Testing", "DigitalBrain.Testing.Bdd", "DigitalBrain.Runtime.Http", "DigitalBrain.Deployment.Pulumi" };

    private static Assembly Anchor(string name) => name switch
    {
        "DigitalBrain" => typeof(Signal).Assembly,
        "DigitalBrain.Identity.Local" => typeof(DigitalBrain.Identity.Local.LocalIdentityHosting).Assembly,
        "DigitalBrain.Simulation" => typeof(DigitalBrain.Testing.TestOS).Assembly,
        "DigitalBrain.Testing" => typeof(DigitalBrain.Testing.SiloHost).Assembly,
        "DigitalBrain.Testing.Bdd" => typeof(DigitalBrain.Testing.Bdd.TestOsBddContext).Assembly,
        "DigitalBrain.Runtime.Http" => typeof(DigitalBrain.Runtime.Http.IModuleHttpSurface).Assembly, // 09-03, R4-06: ASP.NET, never Orleans
        "DigitalBrain.Deployment.Pulumi" => typeof(DigitalBrain.Deployment.Pulumi.DeploymentNaming).Assembly,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory]
    [MemberData(nameof(CoreAssemblies))]
    public void Assembly_references_no_orleans(string name)
    {
        var assembly = Anchor(name);
        Assert.Equal(name, assembly.GetName().Name);
        Assert.DoesNotContain(assembly.GetReferencedAssemblies(), reference =>
            reference.Name!.StartsWith("Orleans", StringComparison.Ordinal) || reference.Name.StartsWith("Microsoft.Orleans", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(CoreAssemblies))]
    public void Assembly_declares_no_orleans_namespace(string name)
    {
        var types = Anchor(name).GetTypes();
        Assert.NotEmpty(types);
        Assert.DoesNotContain(types, type => type.Namespace is { } ns
            && (ns == "Orleans" || ns.StartsWith("Orleans.", StringComparison.Ordinal) || ns.Split('.').Contains("Orleans")));
    }
}

// V-12: the assembly closure of the core reaches no os, Orleans or ASP.NET Core assembly.
public sealed class ReferenceClosureFacts
{
    [Fact]
    public void Core_closure_is_clean()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<Assembly>([typeof(Signal).Assembly]);
        while (pending.TryPop(out var assembly))
        {
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                var name = reference.Name!;
                Assert.False(name.StartsWith("IntoChat.OS", StringComparison.Ordinal)
                    || name.StartsWith("Orleans", StringComparison.Ordinal)
                    || name.StartsWith("Microsoft.Orleans", StringComparison.Ordinal)
                    || name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal), $"{assembly.GetName().Name} references {name}.");
                if (seen.Add(name) && name.StartsWith("DigitalBrain", StringComparison.Ordinal))
                {
                    pending.Push(Assembly.Load(reference));
                }
            }
        }
        Assert.Contains("System.Runtime", seen);
    }
}

// V-07: every packable project is a DigitalBrain package.
public sealed class PackageIdAllowlistFacts
{
    private static readonly string[] Folders = ["src", "templates"];

    private const int Floor = 12; // Consolidated DigitalBrain package set (Core, Identity.Local, Analyzers, Simulation, Testing, Testing.Bdd, Testing.Silo, Runtime.Http, Runtime.Orleans, Runtime.Orleans.Azure, Deployment.Pulumi, Templates).

    [Fact]
    public void Packable_ids_are_digitalbrain()
    {
        var packable = Folders
            .SelectMany(folder => Repository.SourceFiles(Path.Combine(Repository.Root, folder), "*.csproj"))
            .Select(path => (Path: path, Xml: XDocument.Load(path)))
            .Where(project => project.Xml.Descendants("IsPackable").Any(e => string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase)))
            .Select(project => project.Xml.Descendants("PackageId").FirstOrDefault()?.Value.Trim() ?? Path.GetFileNameWithoutExtension(project.Path))
            .ToList();

        Assert.True(packable.Count >= Floor, $"Expected at least {Floor} packable projects, found {packable.Count}.");
        Assert.All(packable, id => Assert.Matches("^DigitalBrain(\\.|$)", id));
    }
}

// Builds are version-agnostic by default (0.0.0 in Directory.Build.props) with no committed VERSION file; releases stamp IntoChatOSVersion from git tags.
public sealed class VersionFacts
{
    [Fact]
    public void Version_default_is_bare_semver_with_no_version_file()
    {
        var directory = new DirectoryInfo(Repository.Root);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Directory.Build.props"))) { directory = directory.Parent; }
        Assert.NotNull(directory);
        Assert.False(File.Exists(Path.Combine(directory.FullName, "VERSION")));
        var props = XDocument.Load(Path.Combine(directory.FullName, "Directory.Build.props"));
        var defaultVersion = props.Descendants("IntoChatOSVersion").FirstOrDefault()?.Value.Trim();
        Assert.NotNull(defaultVersion);
        Assert.Matches("^\\d+\\.\\d+\\.\\d+$", defaultVersion);
    }
}

// D-01, T-03-10: restore reads nuget.org only.
public sealed class NuGetConfigFacts
{
    [Fact]
    public void Sources_are_remote_only()
    {
        // The nearest nuget.config restore uses: framework/ has none of its own since it folded into the os repo (06-00).
        var directory = new DirectoryInfo(Repository.Root);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "nuget.config"))) { directory = directory.Parent; }
        Assert.NotNull(directory);
        var config = XDocument.Load(Path.Combine(directory.FullName, "nuget.config"));
        var sources = config.Descendants("packageSources").Elements("add").Select(e => e.Attribute("value")!.Value).ToList();

        Assert.NotEmpty(sources);
        Assert.NotEmpty(config.Descendants("packageSources").Elements("clear"));
        Assert.All(sources, value =>
        {
            Assert.StartsWith("https://", value, StringComparison.Ordinal);
            Assert.DoesNotContain("local-feed", value, StringComparison.OrdinalIgnoreCase);
        });
        Assert.NotEmpty(config.Descendants("packageSourceMapping"));
    }
}

// CORE-02: the retired nouns do not come back.
public sealed partial class VocabularyWordFacts
{
    // Connector stays: it is the third type kind beside neuron and signal; ARM resource IDs carry /providers/Microsoft.*.
    [GeneratedRegex(@"\b(ITopologyProfile|LocalProfile|LocalCloudProfile|CloudProfile|Provides|Connectors?)\b|/providers/Microsoft\.", RegexOptions.IgnoreCase)]
    private static partial Regex Allowed();

    [GeneratedRegex(@"\b(connectors?|providers?|presets?|profiles?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Retired();

    [Fact]
    public void Retired_nouns_are_absent()
    {
        var files = Repository.SourceFiles(Path.Combine(Repository.Root, "src"), "*.cs")
            .Concat(Repository.SourceFiles(Path.Combine(Repository.Root, "src"), "*.md"))
            .Concat(Repository.SourceFiles(Path.Combine(Repository.Root, "docs"), "*.md"))
            .Concat(File.Exists(Path.Combine(Repository.Root, "README.md")) ? [Path.Combine(Repository.Root, "README.md")] : [])
            .ToList();
        Assert.NotEmpty(files);

        var hits = files.SelectMany(file => File.ReadLines(file).Select((line, index) => (file, index, line)))
            .Where(entry => Retired().IsMatch(Allowed().Replace(entry.line, string.Empty)))
            .Select(entry => $"{Path.GetRelativePath(Repository.Root, entry.file)}:{entry.index + 1}: {entry.line.Trim()}")
            .ToList();

        Assert.True(hits.Count == 0, string.Join(Environment.NewLine, hits));
    }
}

// The framework names no product: intochat appears in src only in HardDenyList (.intochat state dir confinement) and UI showcase URLs pinned by showcase_catalog.json.
public sealed class FrameworkSourceNamesNoProductFacts
{
    private static readonly string[] AllowedFiles = ["ContentNodes.cs", "HardDenyList.cs", "InputNodes.cs"];

    [Fact]
    public void FrameworkSourceNamesNoProduct()
    {
        var source = Path.Combine(Repository.Root, "src");
        var files = Repository.SourceFiles(source, "*.cs").ToList();

        var offenders = new List<string>();
        foreach (var path in files.Where(path => !AllowedFiles.Contains(Path.GetFileName(path))))
        {
            var lines = File.ReadAllLines(path);
            for (var index = 0; index < lines.Length; index++)
            {
                var line = lines[index];
                if (line.Contains("intochat", StringComparison.OrdinalIgnoreCase))
                {
                    offenders.Add($"{Path.GetRelativePath(Repository.Root, path)}:{index + 1}");
                }
            }
        }

        Assert.True(offenders.Count == 0, "Product names in framework source:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }
}

public sealed class ScriptFacts
{
    [Fact]
    public void NoScriptFilesExistInRepository()
    {
        var scriptExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".sh", ".py", ".ps1", ".pyc"
        };

        var allFiles = Directory.EnumerateFiles(Repository.Root, "*", SearchOption.AllDirectories)
            .Where(file => !file.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar)
                        && !file.EndsWith(Path.DirectorySeparatorChar + ".git", StringComparison.OrdinalIgnoreCase)
                        && !file.Contains(Path.DirectorySeparatorChar + ".nuget" + Path.DirectorySeparatorChar))
            .ToList();

        var offenders = new List<string>();

        foreach (var file in allFiles)
        {
            var relativePath = Path.GetRelativePath(Repository.Root, file).Replace('\\', '/');

            // Check extension
            var ext = Path.GetExtension(file);
            if (scriptExtensions.Contains(ext))
            {
                offenders.Add(relativePath);
                continue;
            }

            // Check scripts/*.cs
            if (relativePath.StartsWith("scripts/", StringComparison.OrdinalIgnoreCase) && ext.Equals(".cs", StringComparison.OrdinalIgnoreCase))
            {
                offenders.Add(relativePath);
            }
        }

        Assert.True(offenders.Count == 0, "Script files found in repository:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }
}

