using System.Runtime.CompilerServices;
using Microsoft.Build.Locator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal sealed record LoadedSolution(
    global::Microsoft.CodeAnalysis.Workspace Workspace,
    IReadOnlyList<string> Failures,
    string? EntryPath = null,
    IReadOnlyDictionary<string, string>? DocumentRelativePaths = null) : IDisposable
{
    public void Dispose() => Workspace.Dispose();
}

internal sealed class MSBuildSolutionLoader
{
    private static readonly Lock RegistrationGate = new();

    public async Task<LoadedSolution> OpenAsync(string solutionPath, IProgress<string> progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(solutionPath);
        ArgumentNullException.ThrowIfNull(progress);

        if (Directory.Exists(solutionPath))
        {
            return await OpenDirectoryAsync(Path.GetFullPath(solutionPath), progress, cancellationToken).ConfigureAwait(false);
        }

        if (!File.Exists(solutionPath))
        {
            throw new FileNotFoundException($"Solution '{solutionPath}' does not exist.", solutionPath);
        }

        if (solutionPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            var parentDir = Path.GetDirectoryName(Path.GetFullPath(solutionPath))
                ?? throw new InvalidOperationException($"Cannot resolve parent directory for '{solutionPath}'.");
            return await AdhocSolutionFallback.OpenDirectoryAsync(parentDir, progress, cancellationToken).ConfigureAwait(false);
        }

        EnsureLocatorRegistered();
        return solutionPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
            ? await OpenProjectOrFallbackAsync(solutionPath, progress, cancellationToken).ConfigureAwait(false)
            : await OpenSolutionCoreAsync(solutionPath, progress, cancellationToken).ConfigureAwait(false);
    }

    private async Task<LoadedSolution> OpenDirectoryAsync(string rootDir, IProgress<string> progress, CancellationToken ct)
    {
        var entry = FindSolutionOrProjectEntry(rootDir);
        if (entry is not null && HasRestoredAssets(rootDir, entry))
        {
            EnsureLocatorRegistered();
            try
            {
                return entry.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                    ? await OpenProjectCoreAsync(entry, rootDir, progress, ct).ConfigureAwait(false)
                    : await OpenSolutionCoreAsync(entry, progress, ct, rootDir).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                return await AdhocSolutionFallback.OpenDirectoryAsync(rootDir, progress, ct).ConfigureAwait(false);
            }
        }

        return await AdhocSolutionFallback.OpenDirectoryAsync(rootDir, progress, ct).ConfigureAwait(false);
    }

    private async Task<LoadedSolution> OpenProjectOrFallbackAsync(string csprojPath, IProgress<string> progress, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(csprojPath))!;
        return HasRestoredAssets(dir, csprojPath)
            ? await OpenProjectCoreAsync(csprojPath, dir, progress, ct).ConfigureAwait(false)
            : await AdhocSolutionFallback.OpenDirectoryAsync(dir, progress, ct).ConfigureAwait(false);
    }

    private static string? FindSolutionOrProjectEntry(string rootDir)
    {
        var slnx = Directory.EnumerateFiles(rootDir, "*.slnx", SearchOption.TopDirectoryOnly).OrderBy(static p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        if (slnx is not null)
        {
            return slnx;
        }

        var sln = Directory.EnumerateFiles(rootDir, "*.sln", SearchOption.TopDirectoryOnly).OrderBy(static p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        if (sln is not null)
        {
            return sln;
        }

        var csprojs = Directory.EnumerateFiles(rootDir, "*.csproj", SearchOption.TopDirectoryOnly).OrderBy(static p => p, StringComparer.OrdinalIgnoreCase).ToArray();
        return csprojs.Length == 1 ? csprojs[0] : null;
    }

    private static bool HasRestoredAssets(string rootDir, string entryPath)
    {
        var entryDir = Path.GetDirectoryName(entryPath) ?? rootDir;
        var projectName = Path.GetFileNameWithoutExtension(entryPath);
        return File.Exists(Path.Combine(entryDir, "obj", "project.assets.json"))
            || File.Exists(Path.Combine(rootDir, "artifacts", "obj", projectName, "project.assets.json"));
    }

    private static void EnsureLocatorRegistered()
    {
        lock (RegistrationGate)
        {
            if (!MSBuildLocator.IsRegistered)
            {
                MSBuildLocator.RegisterDefaults();
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<LoadedSolution> OpenSolutionCoreAsync(
        string solutionPath,
        IProgress<string> progress,
        CancellationToken ct,
        string? relBaseDir = null)
    {
        var workspace = MSBuildWorkspace.Create();
        var failures = new List<string>();
        using var reg = workspace.RegisterWorkspaceFailedHandler(args => RecordFailure(failures, progress, args));
        try
        {
            var loadProgress = new Progress<ProjectLoadProgress>(load => progress.Report($"{load.Operation} {Path.GetFileNameWithoutExtension(load.FilePath)}"));
            _ = await workspace.OpenSolutionAsync(solutionPath, loadProgress, ct).ConfigureAwait(false);
        }
        catch
        {
            workspace.Dispose();
            throw;
        }

        return FinalizeMSBuildWorkspace(workspace, failures, solutionPath, relBaseDir);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<LoadedSolution> OpenProjectCoreAsync(
        string projectPath,
        string rootDir,
        IProgress<string> progress,
        CancellationToken ct)
    {
        var workspace = MSBuildWorkspace.Create();
        var failures = new List<string>();
        using var reg = workspace.RegisterWorkspaceFailedHandler(args => RecordFailure(failures, progress, args));
        try
        {
            var loadProgress = new Progress<ProjectLoadProgress>(load => progress.Report($"{load.Operation} {Path.GetFileNameWithoutExtension(load.FilePath)}"));
            _ = await workspace.OpenProjectAsync(projectPath, loadProgress, ct).ConfigureAwait(false);
        }
        catch
        {
            workspace.Dispose();
            throw;
        }

        return FinalizeMSBuildWorkspace(workspace, failures, projectPath, rootDir);
    }

    private static void RecordFailure(List<string> failures, IProgress<string> progress, WorkspaceDiagnosticEventArgs args)
    {
        failures.Add(args.Diagnostic.Message);
        progress.Report(args.Diagnostic.Message);
    }

    private static LoadedSolution FinalizeMSBuildWorkspace(
        MSBuildWorkspace workspace,
        List<string> failures,
        string entryPath,
        string? relBaseDir)
    {
        if (workspace.CurrentSolution.ProjectIds.Count == 0)
        {
            var reason = failures.Count == 0 ? "no projects were loaded" : failures[0];
            workspace.Dispose();
            throw new InvalidOperationException($"Solution '{entryPath}' loaded no projects: {reason}");
        }

        var relPaths = BuildRelativePathMap(workspace.CurrentSolution, relBaseDir ?? Path.GetDirectoryName(entryPath) ?? string.Empty);
        var relEntry = relBaseDir is null ? entryPath : Path.GetRelativePath(relBaseDir, entryPath).Replace('\\', '/');
        return new LoadedSolution(workspace, failures, relEntry, relPaths);
    }

    private static Dictionary<string, string> BuildRelativePathMap(Solution solution, string baseDir)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var doc in solution.Projects.SelectMany(static p => p.Documents))
        {
            if (!string.IsNullOrWhiteSpace(doc.FilePath))
            {
                map[doc.FilePath] = string.IsNullOrWhiteSpace(baseDir)
                    ? doc.FilePath.Replace('\\', '/')
                    : Path.GetRelativePath(baseDir, doc.FilePath).Replace('\\', '/');
            }
        }

        return map;
    }
}
