using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.Loader;
using DigitalBrain.Invocation;
using DigitalBrain.Scripting;

namespace DigitalBrain.Runtime.Synapses;

internal sealed class SynapseLoadContext(string name) : AssemblyLoadContext(name, isCollectible: true)
{
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "SynapseLoadContext runs only in JIT simulation / out-of-process Sandbox.")]
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (Default.Assemblies.FirstOrDefault(loaded =>
                AssemblyName.ReferenceMatchesDefinition(assemblyName, loaded.GetName())
                || string.Equals(loaded.GetName().Name, assemblyName.Name, StringComparison.OrdinalIgnoreCase)) is { } shared)
        {
            return shared;
        }
        if (assemblyName.Name is { Length: > 0 } simple)
        {
            var candidate = Path.Combine(AppContext.BaseDirectory, simple + ".dll");
            if (File.Exists(candidate)) { return Default.LoadFromAssemblyPath(candidate); }
        }
        return null;
    }
}

public sealed class SimulationScriptRunner : ISimulatedScriptRunner
{
    internal static SimulationScriptRunner Instance { get; } = new();

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Collectible script execution runs in JIT Sandbox or TestOS simulation.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Compiled script entry point DigitalBrainScriptBootstrap.RunEntryPointAsync is emitted directly into the dynamic PE.")]
    public IAsyncDisposable StartScript(byte[] assemblyBytes, IBrain brain, Action<Exception>? onFault = null)
    {
        ArgumentNullException.ThrowIfNull(assemblyBytes);
        ArgumentNullException.ThrowIfNull(brain);

        var loadContext = new SynapseLoadContext($"script:{brain.Id.Value}:{Guid.NewGuid():N}");
        var runMethod = LoadEntryPoint(loadContext, assemblyBytes);
        var cts = new CancellationTokenSource();
        var task = RunScriptAsync(runMethod, brain, onFault, cts.Token);
        return new SimulatedScriptHandle(loadContext, cts, task);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Collectible script execution runs in JIT Sandbox or TestOS simulation.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Compiled script entry point DigitalBrainScriptBootstrap.RunEntryPointAsync is emitted directly into the dynamic PE.")]
    private static MethodInfo LoadEntryPoint(SynapseLoadContext loadContext, byte[] assemblyBytes)
    {
        try
        {
            using var peStream = new MemoryStream(assemblyBytes, writable: false);
            var assembly = loadContext.LoadFromStream(peStream);
            var globalsType = assembly.GetType("DigitalBrainScriptBootstrap", throwOnError: false)
                ?? throw new InvalidOperationException("Compiled behavior script assembly is missing 'DigitalBrainScriptBootstrap'.");
            return globalsType.GetMethod(
                "RunEntryPointAsync",
                BindingFlags.Public | BindingFlags.Static,
                binder: null,
                [typeof(IBrain), typeof(CancellationToken)],
                modifiers: null)
                ?? throw new InvalidOperationException("'DigitalBrainScriptBootstrap.RunEntryPointAsync(IBrain, CancellationToken)' was not found.");
        }
        catch
        {
            RuntimeProtocol.Forget(loadContext);
            loadContext.Unload();
            throw;
        }
    }

    private static Task RunScriptAsync(MethodInfo runMethod, IBrain brain, Action<Exception>? onFault, CancellationToken ct)
        => Task.Run(async () =>
        {
            try
            {
                if (runMethod.Invoke(null, [brain, ct]) is Task entryTask) { await entryTask.ConfigureAwait(false); }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (TargetInvocationException ex) when (ex.InnerException is OperationCanceledException && ct.IsCancellationRequested) { return; }
            catch (TargetInvocationException ex) when (ex.InnerException is { } inner) { onFault?.Invoke(inner); }
            catch (Exception ex) { onFault?.Invoke(ex); }
        }, CancellationToken.None);

    private sealed class SimulatedScriptHandle(SynapseLoadContext loadContext, CancellationTokenSource cts, Task task) : IAsyncDisposable
    {
        private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(5);
        private int _disposed;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) { return; }
            if (!await TryCancelAsync().ConfigureAwait(false)) { return; }
            await DrainAndUnloadAsync().ConfigureAwait(false);
        }

        private async Task<bool> TryCancelAsync()
        {
            try
            {
                await cts.CancelAsync().ConfigureAwait(false);
                return true;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }

        private async Task DrainAndUnloadAsync()
        {
            try { await task.WaitAsync(DrainTimeout).ConfigureAwait(false); }
            catch (Exception ex) when (ex is OperationCanceledException or TimeoutException) { _ = ex; }
            catch (Exception ex) { _ = ex; }
            finally
            {
                cts.Dispose();
                RuntimeProtocol.Forget(loadContext);
                loadContext.Unload();
            }
        }
    }
}
