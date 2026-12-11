using System.Runtime.CompilerServices;
using Microsoft.Build.Locator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal sealed class MSBuildSolutionLoader : ISolutionLoader
{
    private static readonly Lock RegistrationGate = new();

    public async Task<LoadedSolution> OpenAsync(string solutionPath, IProgress<string> progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(solutionPath);
        ArgumentNullException.ThrowIfNull(progress);
        if (Directory.Exists(solutionPath))
        {
            progress.Report($"Opening C# directory '{solutionPath}' via fast AdhocWorkspace loader");
            var loader = new DevBoxRoslynWorkspaceLoader();
            var loaded = await loader.LoadAsync(solutionPath, cancellationToken).ConfigureAwait(false);
            return new LoadedSolution(loaded.Workspace, []);
        }

        if (!File.Exists(solutionPath))
        {
            throw new FileNotFoundException($"Solution '{solutionPath}' does not exist.", solutionPath);
        }

        if (solutionPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            var parentDir = Path.GetDirectoryName(Path.GetFullPath(solutionPath))
                ?? throw new InvalidOperationException($"Cannot resolve parent directory for '{solutionPath}'.");
            progress.Report($"Opening C# source root '{parentDir}' via fast AdhocWorkspace loader");
            var loader = new DevBoxRoslynWorkspaceLoader();
            var loaded = await loader.LoadAsync(parentDir, cancellationToken).ConfigureAwait(false);
            return new LoadedSolution(loaded.Workspace, []);
        }

        EnsureLocatorRegistered();
        return await OpenCoreAsync(solutionPath, progress, cancellationToken).ConfigureAwait(false);
    }

    // Register lazily when a solution is requested, including in test hosts. This must happen
    // before any Microsoft.Build type is
    // JIT-compiled, so nothing in this method or its callers references one; OpenCoreAsync is kept out
    // of line for the same reason.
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
    private static async Task<LoadedSolution> OpenCoreAsync(string solutionPath, IProgress<string> progress, CancellationToken cancellationToken)
    {
        var workspace = MSBuildWorkspace.Create();
        var failures = new List<string>();
        using var registration = workspace.RegisterWorkspaceFailedHandler(args =>
        {
            failures.Add(args.Diagnostic.Message);
            progress.Report(args.Diagnostic.Message);
        });
        try
        {
            await workspace.OpenSolutionAsync(solutionPath,
                new Progress<ProjectLoadProgress>(load => progress.Report($"{load.Operation} {Path.GetFileNameWithoutExtension(load.FilePath)}")),
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            workspace.Dispose();
            throw;
        }

        if (workspace.CurrentSolution.ProjectIds.Count == 0)
        {
            var reason = failures.Count == 0 ? "no projects were loaded" : failures[0];
            workspace.Dispose();
            throw new InvalidOperationException($"Solution '{solutionPath}' loaded no projects: {reason}");
        }

        return new LoadedSolution(workspace, failures);
    }
}
