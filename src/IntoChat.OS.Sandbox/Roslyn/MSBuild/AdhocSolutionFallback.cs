using System.Collections.Frozen;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal static class AdhocSolutionFallback
{
    private static readonly CSharpParseOptions PreviewParse = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
    private static readonly Lazy<MetadataReference[]> RuntimeReferences = new(LoadRuntimeReferences);

    internal static readonly FrozenSet<string> SkippedDirectories = FrozenSet.ToFrozenSet(
        ["bin", "obj", ".git", ".worktrees", ".vs", ".idea", "node_modules", "artifacts", "TestResults"],
        StringComparer.OrdinalIgnoreCase);

    public static async Task<LoadedSolution> OpenDirectoryAsync(string rootDir, IProgress<string> progress, CancellationToken ct)
    {
        progress.Report($"Opening '{rootDir}' via AdhocWorkspace fallback");
        var workspace = new AdhocWorkspace();
        try
        {
            var project = CreateAdhocProject(workspace, Path.GetFileName(rootDir));
            var relPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in EnumerateCSharpFiles(rootDir))
            {
                ct.ThrowIfCancellationRequested();
                var rel = Path.GetRelativePath(rootDir, file).Replace('\\', '/');
                relPaths[file] = rel;
                var text = await File.ReadAllTextAsync(file, Encoding.UTF8, ct).ConfigureAwait(false);
                project = project.AddDocument(rel, text, filePath: file).Project;
            }

            _ = workspace.TryApplyChanges(project.Solution);
            return new LoadedSolution(workspace, [], null, relPaths);
        }
        catch
        {
            workspace.Dispose();
            throw;
        }
    }

    public static MetadataReference[] GetRuntimeReferences() => RuntimeReferences.Value;

    private static Project CreateAdhocProject(AdhocWorkspace workspace, string name)
    {
        var projectName = string.IsNullOrWhiteSpace(name) ? "AdhocWorkspace" : name;
        var info = ProjectInfo.Create(ProjectId.CreateNewId(projectName), VersionStamp.Create(), projectName, projectName, LanguageNames.CSharp)
            .WithParseOptions(PreviewParse)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable))
            .WithMetadataReferences(RuntimeReferences.Value);
        var project = workspace.AddProject(info);
        const string implicitUsings = "global using System;\nglobal using System.Collections.Generic;\nglobal using System.IO;\nglobal using System.Linq;\nglobal using System.Threading;\nglobal using System.Threading.Tasks;\n";
        return project.AddDocument("__WorkspaceImplicitUsings.g.cs", implicitUsings).Project;
    }

    private static List<string> EnumerateCSharpFiles(string root)
    {
        var results = new List<string>();
        var pending = new Stack<string>([root]);
        while (pending.Count > 0)
        {
            var dir = pending.Pop();
            EnqueueSubdirs(dir, pending);
            AddFilesInDir(dir, results);
        }

        results.Sort(StringComparer.OrdinalIgnoreCase);
        return results;
    }

    private static void EnqueueSubdirs(string dir, Stack<string> pending)
    {
        foreach (var sub in Directory.EnumerateDirectories(dir))
        {
            var name = Path.GetFileName(sub);
            if (!name.StartsWith('.') && !SkippedDirectories.Contains(name) && !new DirectoryInfo(sub).Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                pending.Push(sub);
            }
        }
    }

    private static void AddFilesInDir(string dir, List<string> results)
    {
        foreach (var file in Directory.EnumerateFiles(dir, "*.cs"))
        {
            if (!new FileInfo(file).Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                results.Add(file);
            }
        }
    }

    private static MetadataReference[] LoadRuntimeReferences()
    {
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is not string tpa || string.IsNullOrWhiteSpace(tpa))
        {
            return [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)];
        }

        var refs = new List<MetadataReference>();
        foreach (var path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var fileName = Path.GetFileName(path);
            if (IsRuntimeRefFile(fileName) && File.Exists(path))
            {
                refs.Add(MetadataReference.CreateFromFile(path));
            }
        }

        return refs.Count == 0 ? [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)] : [.. refs];
    }

    private static bool IsRuntimeRefFile(string fileName)
        => fileName.StartsWith("System.", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("Microsoft.CSharp", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("mscorlib.dll", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("netstandard.dll", StringComparison.OrdinalIgnoreCase);
}
