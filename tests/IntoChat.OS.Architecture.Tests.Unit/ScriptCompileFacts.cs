using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace IntoChat.OS.Architecture.Tests.Unit;

// D-014/A7A: the three sample scripts an owner runs with `dotnet run examples/scripts/<name>.cs` compile
// against their `#:project` directives. The scripts use the Brain client and the contract assemblies the kernel
// builds, so this compiles them in-process with the test project's own references, which are the same contract
// projects the `#:project` lines name. A moved/renamed contract path or type fails here before any phase gate.
public sealed class ScriptCompileFacts
{
    private static readonly string[] Scripts = ["review-pull-requests.cs", "write-poems.cs", "scrum-master.cs"];

    private static string ScriptPath(string name)
        => Path.Combine(Repository.Root, "examples", "scripts", name);

    private static string[] ProjectDirectives(string path)
        => File.ReadAllLines(path)
            .Where(static line => line.StartsWith("#:project ", StringComparison.Ordinal))
            .Select(static line => line["#:project ".Length..].Trim())
            .ToArray();

    [Fact]
    public void TheExampleScriptsExistAndTheirProjectDirectivesResolve()
    {
        foreach (var script in Scripts)
        {
            var path = ScriptPath(script);
            Assert.True(File.Exists(path), $"examples/scripts/{script} is a script-contract gate and must stay in the tree.");
            var directives = ProjectDirectives(path);
            Assert.NotEmpty(directives);
            foreach (var directive in directives)
            {
                var resolved = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, directive.Replace('/', Path.DirectorySeparatorChar)));
                Assert.True(File.Exists(resolved), $"{script} `#:project {directive}` points at a missing contract project: {Repository.Relative(resolved)}");
            }
        }
    }

    [Fact]
    public void TheExampleScriptsReferenceTheFrozenContractProjects()
    {
        var review = ProjectDirectives(ScriptPath("review-pull-requests.cs"));
        Assert.Contains("../../src/IntoChat.OS.Client/IntoChat.OS.Client.csproj", review);
        Assert.Contains("../../src/Modules/Plugins/Contracts/IntoChat.OS.Modules.Plugins.Contracts.csproj", review);

        var poems = ProjectDirectives(ScriptPath("write-poems.cs"));
        Assert.Contains("../../src/IntoChat.OS.Client/IntoChat.OS.Client.csproj", poems);

        var scrum = ProjectDirectives(ScriptPath("scrum-master.cs"));
        Assert.Contains("../../src/IntoChat.OS.Client/IntoChat.OS.Client.csproj", scrum);
        Assert.Contains("../../src/Modules/Plugins/Contracts/IntoChat.OS.Modules.Plugins.Contracts.csproj", scrum);
        Assert.Contains("../../src/Modules/Infrastructure/Contracts/IntoChat.OS.Modules.Infrastructure.Contracts.csproj", scrum);
    }

    [Fact]
    public void TheExampleScriptsCompileAgainstTheContractSurface()
    {
        var references = References();
        var failures = new List<string>();
        foreach (var script in Scripts)
        {
            var errors = Compile(script, references);
            if (errors.Length != 0)
            {
                failures.Add($"examples/scripts/{script} does not compile:\n" + string.Join('\n', errors));
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n\n", failures));
    }

    private static string[] Compile(string script, MetadataReference[] references)
    {
        var path = ScriptPath(script);
        var source = StripDirectives(File.ReadAllText(path));
        // File-based C# apps (the `#:` directives) get implicit global usings, so the scripts are compiled in
        // the same implicit-usings mode they run under rather than as plain library code.
        var tree = CSharpSyntaxTree.ParseText(source, path: path, cancellationToken: TestContext.Current.CancellationToken);
        var compilation = CSharpCompilation.Create(
            "script." + Path.GetFileNameWithoutExtension(script),
            [tree, GlobalUsingsTree()],
            references,
            new CSharpCompilationOptions(
                OutputKind.ConsoleApplication,
                nullableContextOptions: NullableContextOptions.Enable,
                allowUnsafe: true));
        return [.. compilation.GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(static diagnostic => diagnostic.ToString())];
    }

    // The global usings a file-based C# app gets from the SDK (the scripts run with the implicit usings on).
    private static readonly string[] ImplicitUsings =
    [
        "System",
        "System.Collections.Generic",
        "System.IO",
        "System.Linq",
        "System.Net.Http",
        "System.Net.Http.Json",
        "System.Threading",
        "System.Threading.Tasks",
        "Orleans",
        "Orleans.Hosting",
        "Orleans.Runtime",
    ];

    private static SyntaxTree GlobalUsingsTree()
        => CSharpSyntaxTree.ParseText(string.Join('\n', ImplicitUsings.Select(static name => $"global using {name};")), cancellationToken: TestContext.Current.CancellationToken);

    private static string StripDirectives(string source)
        => string.Join('\n', source.Split('\n').Where(static line => !line.TrimStart().StartsWith("#:", StringComparison.Ordinal)));

    private static MetadataReference[] References()
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var assembly in AssemblyLoadContext.Default.Assemblies)
        {
            if (!assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
            {
                paths.Add(assembly.Location);
            }
        }
        var trusted = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        foreach (var path in trusted)
        {
            paths.Add(path);
        }
        // Every contract assembly the process loaded by the architecture facts is present in the default context;
        // these explicit roots keep the script compilations independent of load order.
        foreach (var assembly in ProductionArchitecture.Assemblies.Where(static a => a.GetName().Name?.EndsWith(".Contracts", StringComparison.Ordinal) == true))
        {
            if (!string.IsNullOrEmpty(assembly.Location))
            {
                paths.Add(assembly.Location);
            }
        }
        return [.. paths.Order(StringComparer.Ordinal).Select(static path => (MetadataReference)MetadataReference.CreateFromFile(path))];
    }
}
