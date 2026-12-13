using Microsoft.CodeAnalysis;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

// Failures are the workspace diagnostics a loader saw while opening (a project that did not evaluate,
// a reference that did not resolve); the solution still opened, so they travel next to it.
internal sealed record LoadedSolution(global::Microsoft.CodeAnalysis.Workspace Workspace, IReadOnlyList<string> Failures);

internal interface ISolutionLoader
{
    Task<LoadedSolution> OpenAsync(string solutionPath, IProgress<string> progress, CancellationToken cancellationToken);
}
