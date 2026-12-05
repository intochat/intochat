using System.Text.RegularExpressions;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Architecture.Tests.Unit;

// Units all the way, the fences the other lane facts do not already hold: NoProgramLanesFacts (no IAppRuntime / sandbox / Microsoft.CSharp
// module / "__" setting keys), OneUiPathFacts (the kept UI kinds and the UiNode / _ui / ButtonAction ban), NoLegacyWorkMechanismsFacts
// (deleted names), DartNodeModelsFacts (generated Dart models), IAppSurfaceFacts and the Dart vocabulary mirror. What is here is what none
// of those scan: who may author code at runtime, which hosting code names an app, and whether every node kind has a Dart renderer.
public sealed partial class UnitsAllTheWayFacts
{
    // Roslyn is the Roslyn module's product (workspace queries and edits for developer tooling); it never compiles a unit.
    private const string RoslynModule = "IntoChat.OS.Modules.Roslyn";

    // The only production code that holds the SynapseCompiler: AppPackageCompiler compiles and validates behavior units. The sandbox worker never compiles.
    private static readonly string[] CompilerCallers =
    [
        "Packages/AppPackageCompiler.cs",
    ];

    // Partial siblings of AppPackageCompiler that inspect Roslyn syntax trees for safety/capability checks without compiling.
    private static readonly string[] CompilerInspectorPartials =
    [
        "Packages/AppPackageCompiler.Inspector.cs",
        "Packages/AppPackageCompiler.SafetyPolicy.cs",
    ];

    // Wave 2 deleted CollectibleScriptHandle from BehaviorHostNeuron.cs (Wave2PendingRuntimeLoadCap = 0).
    private static readonly string[] Wave2PendingRuntimeLoadFiles = [];
    private const int Wave2PendingRuntimeLoadCap = 0;

    [Fact]
    public void NoRuntimeAuthoringOutsideSynapseSources()
    {
        Assert.True(Wave2PendingRuntimeLoadFiles.Length <= Wave2PendingRuntimeLoadCap);
        var offenders = new List<string>();
        var sources = NoProgramLanesFacts.ProductionSources().ToArray();
        Assert.NotEmpty(sources);
        var roslynDir = Repository.ProjectNamed(RoslynModule).Directory + Path.DirectorySeparatorChar;
        var generatorDirs = Repository.Projects.Values
            .Where(IsCompileTimeGenerator)
            .Select(project => project.Directory + Path.DirectorySeparatorChar)
            .ToArray();
        var sandboxLoadContext = Path.Combine(Repository.ProjectNamed("IntoChat.OS.Sandbox").Directory, "AppLoadContext.cs");
        var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        Assert.Contains(sources, path => Path.GetFullPath(path).StartsWith(roslynDir, pathComparison));
        var calling = new HashSet<string>(StringComparer.Ordinal);
        var pendingRuntimeLoadSeen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in sources)
        {
            var relative = Repository.Relative(path);
            var text = File.ReadAllText(path);
            var fullPath = Path.GetFullPath(path);
            var isAllowedLoadContext = fullPath.Equals(Path.GetFullPath(sandboxLoadContext), pathComparison);
            var isKnownBehaviorCompiler = CompilerCallers.FirstOrDefault(caller => relative.EndsWith("/" + caller, StringComparison.Ordinal));
            var isCompilerInspector = CompilerInspectorPartials.Any(partial => relative.EndsWith("/" + partial, StringComparison.Ordinal));
            var isCompileTimeRoslyn = fullPath.StartsWith(roslynDir, pathComparison)
                || generatorDirs.Any(dir => fullPath.StartsWith(dir, pathComparison));
            if (!isCompileTimeRoslyn && isKnownBehaviorCompiler is null && !isCompilerInspector && text.Contains("Microsoft.CodeAnalysis", StringComparison.Ordinal))
            { offenders.Add(relative + ": Microsoft.CodeAnalysis"); }
            if (!isAllowedLoadContext)
            {
                var matches = RuntimeCompilation().Matches(text);
                foreach (Match match in matches)
                {
                    if (isKnownBehaviorCompiler is not null && string.Equals(match.Value, "CSharpCompilation", StringComparison.Ordinal))
                    {
                        calling.Add(isKnownBehaviorCompiler);
                        continue;
                    }

                    offenders.Add(relative + ": " + match.Value);
                }
            }
            if (SynapseCompilerUse().IsMatch(text))
            {
                if (isKnownBehaviorCompiler is not null) { calling.Add(isKnownBehaviorCompiler); }
                else { offenders.Add(relative + ": SynapseCompiler"); }
            }
        }
        // Every allowed caller exists and still holds the compiler; an entry that matches nothing is stale.
        offenders.AddRange(CompilerCallers.Except(calling).Select(caller => caller + ": allowed but no longer compiles behavior scripts"));
        offenders.AddRange(Wave2PendingRuntimeLoadFiles.Except(pendingRuntimeLoadSeen).Select(pending => pending + ": Wave2PendingRuntimeLoadFiles entry is stale; lower Wave2PendingRuntimeLoadCap"));
        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void RuntimeCompilationScanCatchesObfuscatedAssemblyLoadContextReflection()
    {
        Assert.Matches(RuntimeCompilation(), "Type.GetType(string.Concat(\"System.Runtime.Loader.\", \"Assembly\", \"Load\", \"Context\"))");
        Assert.Matches(RuntimeCompilation(), "using System.Runtime.Loader;");
        Assert.Matches(RuntimeCompilation(), "new AssemblyLoadContext(\"x\", true)");
        Assert.DoesNotMatch(RuntimeCompilation(), "private static readonly string[] Banned = [\"System.Runtime.Loader.\"];");
    }

    [Fact]
    public void RoslynPackagesAreReferencedOnlyByTheRoslynModule()
    {
        Assert.True(Repository.Projects.ContainsKey(RoslynModule), RoslynModule + " is not in the solution; update this fact.");
        var offenders = Repository.Projects.Values
            .Where(project => !project.Name.Contains(".Tests", StringComparison.Ordinal)
                && project.Name != RoslynModule
                && !IsCompileTimeGenerator(project))
            .Where(project => Repository.PackageReferences(project.Path).Any(package => package.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal)))
            .Select(project => project.Name)
            .Order(StringComparer.Ordinal);
        Assert.Empty(offenders);
    }

    // Build-time Roslyn source generators run inside csc and are never loaded at runtime.
    private static bool IsCompileTimeGenerator(Repository.Project project)
        => project.Name.EndsWith(".Generators", StringComparison.Ordinal)
            && File.ReadAllText(project.Path).Contains("<IsRoslynComponent>true</IsRoslynComponent>", StringComparison.Ordinal);

    // The shell's own apps: the desktop and the workspace are the host's surfaces and ino is the shell's agent, not apps a person installs,
    // so the host may name them.
    // Any other app is reached through its manifest, its signals and the registry, never by name.
    private static readonly string[] ShellApps = ["desktop", "ino"];

    [Fact]
    public void NoAppNameSwitchboard()
    {
        var found = HostingNamedApps().Where(entry => !ShellApps.Contains(entry.Literal, StringComparer.Ordinal))
            .Select(entry => entry.File + ": " + entry.Literal).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        Assert.True(found.Length == 0, string.Join(Environment.NewLine, found));
    }

    [Fact]
    public void TheOwnerScopedScanFlagsALiteralOutsideItsOwnerAndNotAnAppNameReference()
    {
        HashSet<string> keys = new(["photocraft", "settings"], StringComparer.Ordinal);
        Assert.Equal(["photocraft"], Violations("var k = AppRef.Of(brain, \"photocraft\");", "Mod/Hosting/Host.cs", keys));
        Assert.Empty(Violations("var k = AppRef.Of(brain, PhotoCraftApp.AppName);", "Mod/Hosting/Host.cs", keys));
        Assert.Empty(Violations("var k = AppRef.Of(brain, \"photocraft\");", "IntoChat.OS.Apps/PhotoCraft/PhotoCraftApp.cs", keys));
        Assert.Empty(Violations("var k = Open(\"ino\");", "Mod/Hosting/Host.cs", keys));
    }

    [Fact]
    public void TheAppNameScanSeesAComparisonAndASwitchArm()
    {
        Assert.Equal(["ino", "files"], NamedApps("if (appName == \"ino\" || other) { } var t = appId switch { \"files\" => 1, _ => 0 };"));
        Assert.Equal(["a", "b"], NamedApps("if (app is not \"a\" or \"b\") { }"));
        Assert.Empty(NamedApps("if (mode == \"fast\") { } var x = kind switch { \"a\" => 1, _ => 0 };"));
    }

    // Every shipped app's key: the name of each compiled [App] bundle in the production assemblies.
    private static HashSet<string> ShippedAppKeys() => ProductionArchitecture.Types
        .Select(type => type.GetProperty("Bundle", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
        .Where(property => property?.PropertyType == typeof(AppBundle))
        .Select(property => ((AppBundle)property!.GetValue(null)!).Name)
        .ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<(string File, string Literal)> HostingNamedApps()
    {
        var appHostDir = Repository.ProjectNamed("IntoChat.OS.AppHost").Directory + Path.DirectorySeparatorChar;
        var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var hosting = NoProgramLanesFacts.ProductionSources()
            .Where(path => Repository.Relative(path).Contains("/Hosting/", StringComparison.Ordinal)
                && !Path.GetFullPath(path).StartsWith(appHostDir, pathComparison))
            .ToArray();
        Assert.NotEmpty(hosting);
        var keys = ShippedAppKeys();
        Assert.Contains("creator", keys);
        Assert.Contains("settings", keys);
        // A comparison or switch arm on an app identifier, or a quoted literal that is a shipped app's key outside that app's own folder;
        // `X.AppName` is a reference, not a literal.
        return hosting.SelectMany(path =>
            Violations(File.ReadAllText(path), Repository.Relative(path), keys).Select(literal => (Path.GetFileName(path), literal)));
    }

    internal static string[] Violations(string text, string relativePath, HashSet<string> keys)
        => [.. NamedApps(text).Concat(QuotedLiteral().Matches(text).Select(match => match.Groups[1].Value).Where(keys.Contains))
            .Where(literal => !ShellApps.Contains(literal, StringComparer.Ordinal))
            .Where(literal => !relativePath.Split('/').Contains(literal, StringComparer.OrdinalIgnoreCase))];

    private static string[] NamedApps(string source)
    {
        var literals = new List<string>();
        foreach (Match match in AppComparison().Matches(source)) { literals.AddRange(Literals(match.Groups["lits"].Value)); }
        foreach (Match match in LiteralFirstComparison().Matches(source)) { literals.Add(match.Groups["lit"].Value); }
        foreach (Match match in AppSwitch().Matches(source))
        {
            var open = match.Index + match.Length;
            var depth = 1;
            var end = open;
            while (end < source.Length && depth > 0) { depth += source[end] == '{' ? 1 : source[end] == '}' ? -1 : 0; end++; }
            literals.AddRange(SwitchArm().Matches(source[open..end]).SelectMany(arm => Literals(arm.Groups["lits"].Value)));
        }
        return [.. literals];
    }

    private static IEnumerable<string> Literals(string text) => QuotedLiteral().Matches(text).Select(match => match.Groups[1].Value);

    // The files that may reference a ShippedApps key constant: the declaration, the apps that alias it as their AppName, and the hosts
    // that must name a shipped app (the ArtCraft engine resolves PhotoCraft and FilmCraft commands by their keyword tables; the
    // shipped grants are per app; the files workspace hands a file to Ino).
    private static readonly string[] KeyReferenceFiles =
    [
        "ShippedApps.cs", "SettingsApp.cs", "CreatorApp.cs",
        "ArtCraftEngineRunner.cs",
    ];

    [Fact]
    public void OnlyTheListedFilesReferenceAShippedAppKeyConstant()
    {
        var referencing = NoProgramLanesFacts.ProductionSources()
            .Where(path => ShippedAppKey().IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetFileName(path))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(KeyReferenceFiles.Order(StringComparer.Ordinal), referencing);
    }

    [GeneratedRegex(@"\bShippedApps\s*\.\s*(Settings|PhotoCraft|FilmCraft|Creator|Ino)\b|const string (Settings|PhotoCraft|FilmCraft|Creator|Ino)\b", RegexOptions.CultureInvariant)]
    private static partial Regex ShippedAppKey();

    [Fact]
    public void EveryNodeKindHasADartRenderer()
    {
        var nodes = Path.Combine(Repository.Root, "ui", "lib", "s" + "rc", "nodes");
        var dispatch = File.ReadAllText(Path.Combine(nodes, "node_renderer.dart"));
        var rendererFiles = Directory.EnumerateFiles(nodes, "*.dart")
            .Where(path => !string.Equals(Path.GetFileName(path), "node_renderer.dart", StringComparison.Ordinal))
            .Select(path => (Name: Path.GetFileName(path), Text: File.ReadAllText(path)))
            .ToArray();
        var missing = new List<string>();
        var kinds = NodeSchema.DerivedKinds();
        Assert.NotEmpty(kinds);
        Assert.NotEmpty(rendererFiles);
        foreach (var (type, kind) in kinds)
        {
            var dart = NodeSchema.DartName(type);
            var render = "render" + dart[..^"Node".Length];
            // Renderers live in grouped or per-kind files under ui/lib/src/nodes/ imported by node_renderer.dart.
            var declaring = rendererFiles
                .Where(file => file.Text.Contains($"Widget {render}(", StringComparison.Ordinal))
                .Select(file => file.Name)
                .ToArray();
            if (declaring.Length == 0) { missing.Add($"{kind}: no Widget {render}(...) in ui/lib/src/nodes/*.dart"); }
            else if (!declaring.Any(name => dispatch.Contains($"'{name}'", StringComparison.Ordinal)))
            { missing.Add($"{kind}: node_renderer.dart does not import {string.Join(", ", declaring)} for {render}"); }
            if (!dispatch.Contains($"{dart}() => {render}(", StringComparison.Ordinal)) { missing.Add($"{kind}: node_renderer.dart does not dispatch {dart}"); }
        }
        Assert.Empty(missing);
    }

    [GeneratedRegex(@"\b(CSharpCompilation|CSharpScript|AssemblyLoadContext|Assembly\s*\.\s*(LoadFrom|LoadFile))\b|using\s+System\.Runtime\.Loader\b|Type\s*\.\s*GetType\s*\([^;]*(?:System\.Runtime\.Loader|AssemblyLoadContext|""Assembly""\s*,\s*""Load""\s*,\s*""Context"")|string\s*\.\s*Concat\s*\([^)]*(?:System\.Runtime\.Loader|AssemblyLoadContext|""Assembly""\s*,\s*""Load""\s*,\s*""Context"")", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex RuntimeCompilation();

    [GeneratedRegex(@"\bSynapseCompiler\b", RegexOptions.CultureInvariant)]
    private static partial Regex SynapseCompilerUse();

    [GeneratedRegex(@"\b\w*[aA]pp\w*(?:\.\w+)*\s*(?:==|!=|\bis\s+not|\bis)\s*(?<lits>""[^""]*""(?:\s+or\s+""[^""]*"")*)", RegexOptions.CultureInvariant)]
    private static partial Regex AppComparison();

    [GeneratedRegex(@"(?<![\w.])""(?<lit>[^""]*)""\s*(?:==|!=)\s*\w*[aA]pp\w*\b", RegexOptions.CultureInvariant)]
    private static partial Regex LiteralFirstComparison();

    [GeneratedRegex(@"\b\w*[aA]pp\w*\s+switch\s*\{", RegexOptions.CultureInvariant)]
    private static partial Regex AppSwitch();

    [GeneratedRegex(@"(?<lits>""[^""]*""(?:\s+or\s+""[^""]*"")*)\s*=>", RegexOptions.CultureInvariant)]
    private static partial Regex SwitchArm();

    [GeneratedRegex(@"""([^""]*)""", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedLiteral();
}
