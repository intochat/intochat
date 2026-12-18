using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Tools;

namespace IntoChat.OS.Sandbox;

/// <summary>
/// Loads and executes sandboxed C# tool packages (<see cref="IAppTool"/> and <see cref="ICommandLineTool"/>)
/// inside per-package collectible <see cref="AppLoadContext"/> instances, enforcing
/// <see cref="PeMetadataSafetyVerifier"/> (&lt;= 1 MiB, zero P/Invoke, admitted surface) before load.
/// Lives exclusively in <c>IntoChat.OS.Sandbox</c> so <c>IntoChat.OS.Kernel</c> stays 100% Native AOT.
/// </summary>
public sealed class SandboxToolLoader(string? contractsDirectory = null) : IDisposable
{
    private readonly ConcurrentDictionary<string, LoadedPackageHandle> _loaded = new(StringComparer.OrdinalIgnoreCase);

    public (bool Succeeded, string? Error) LoadPackage(string packageId, byte[] assemblyBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageId);
        ArgumentNullException.ThrowIfNull(assemblyBytes);

        var violations = PeMetadataSafetyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(assemblyBytes);
        if (violations.Length > 0)
        {
            return (false, $"PE safety verification failed: {string.Join("; ", violations)}");
        }

        UnloadPackage(packageId);

        var context = new AppLoadContext($"pkg-tool:{packageId}", contractsDirectory);
        try
        {
            using var peStream = new MemoryStream(assemblyBytes, writable: false);
            var assembly = context.LoadFromStream(peStream);
            var appTools = new Dictionary<string, IAppTool>(StringComparer.OrdinalIgnoreCase);
            var cliTools = new Dictionary<string, ICommandLineTool>(StringComparer.OrdinalIgnoreCase);

            foreach (var type in assembly.GetExportedTypes())
            {
                if (type.IsAbstract || type.IsInterface || type.GetConstructor(Type.EmptyTypes) is null)
                {
                    continue;
                }

                if (typeof(IAppTool).IsAssignableFrom(type) && Activator.CreateInstance(type) is IAppTool appTool)
                {
                    appTools[appTool.Metadata.Id] = appTool;
                }

                if (typeof(ICommandLineTool).IsAssignableFrom(type) && Activator.CreateInstance(type) is ICommandLineTool cliTool)
                {
                    cliTools[cliTool.CommandName] = cliTool;
                }
            }

            if (appTools.Count == 0 && cliTools.Count == 0)
            {
                context.Unload();
                return (false, $"Package '{packageId}' contains no public IAppTool or ICommandLineTool types.");
            }

            _loaded[packageId] = new LoadedPackageHandle(context, appTools, cliTools);
            return (true, null);
        }
        catch (Exception ex)
        {
            context.Unload();
            return (false, $"Failed to load tool package '{packageId}': {ex.Message}");
        }
    }

    public async ValueTask<AppToolInvocationResult> ExecuteAppToolAsync(
        string packageId,
        string toolId,
        AppToolInvocationRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_loaded.TryGetValue(packageId, out var handle)
            || !handle.AppTools.TryGetValue(toolId, out var tool))
        {
            return new AppToolInvocationResult(false, "", ExitCode: 1, Error: $"Tool '{toolId}' in package '{packageId}' is not loaded.");
        }

        return await tool.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<AppToolInvocationResult> ExecuteCommandLineToolAsync(
        string packageId,
        string commandName,
        string[] args,
        CancellationToken cancellationToken = default)
    {
        if (!_loaded.TryGetValue(packageId, out var handle)
            || !handle.CliTools.TryGetValue(commandName, out var tool))
        {
            return new AppToolInvocationResult(false, "", ExitCode: 1, Error: $"CLI tool '{commandName}' in package '{packageId}' is not loaded.");
        }

        return await tool.InvokeAsync(args, cancellationToken).ConfigureAwait(false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public WeakReference? UnloadPackage(string packageId)
    {
        if (!_loaded.TryRemove(packageId, out var handle))
        {
            return null;
        }

        var weakRef = new WeakReference(handle.Context, trackResurrection: true);
        handle.AppTools.Clear();
        handle.CliTools.Clear();
        handle.Context.Unload();
        return weakRef;
    }

    public bool IsLoaded(string packageId) => _loaded.ContainsKey(packageId);

    public void Dispose()
    {
        foreach (var packageId in _loaded.Keys.ToArray())
        {
            UnloadPackage(packageId);
        }
    }

    private sealed class LoadedPackageHandle(
        AppLoadContext context,
        Dictionary<string, IAppTool> appTools,
        Dictionary<string, ICommandLineTool> cliTools)
    {
        public AppLoadContext Context { get; } = context;
        public Dictionary<string, IAppTool> AppTools { get; } = appTools;
        public Dictionary<string, ICommandLineTool> CliTools { get; } = cliTools;
    }
}
