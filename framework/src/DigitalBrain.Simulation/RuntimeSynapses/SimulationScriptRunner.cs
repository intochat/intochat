using System.Reflection;
using DigitalBrain.Invocation;
using DigitalBrain.Scripting;

namespace DigitalBrain.Runtime.Synapses;

/// <summary>
/// <see cref="ISimulatedScriptRunner"/> backed by collectible <see cref="SynapseLoadContext"/> for <c>TestOS</c>.
/// </summary>
public sealed class SimulationScriptRunner : ISimulatedScriptRunner
{
    internal static SimulationScriptRunner Instance { get; } = new();

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Collectible script execution runs in JIT Sandbox or TestOS simulation.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Compiled script entry point DigitalBrainScriptBootstrap.RunEntryPointAsync is emitted directly into the dynamic PE.")]
    public IAsyncDisposable StartScript(byte[] assemblyBytes, IBrain brain, Action<Exception>? onFault = null)
    {
        ArgumentNullException.ThrowIfNull(assemblyBytes);
        ArgumentNullException.ThrowIfNull(brain);

        var loadContext = new SynapseLoadContext($"script:{brain.Id.Value}:{Guid.NewGuid():N}");
        MethodInfo runMethod;
        try
        {
            using var peStream = new MemoryStream(assemblyBytes, writable: false);
            var assembly = loadContext.LoadFromStream(peStream);
            var globalsType = assembly.GetType("DigitalBrainScriptBootstrap", throwOnError: false)
                ?? throw new InvalidOperationException("Compiled behavior script assembly is missing 'DigitalBrainScriptBootstrap'.");
            runMethod = globalsType.GetMethod(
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

        var cts = new CancellationTokenSource();
        var task = Task.Run(async () =>
        {
            try
            {
                var result = runMethod.Invoke(null, [brain, cts.Token]);
                if (result is Task entryTask)
                {
                    await entryTask.ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
            }
            catch (TargetInvocationException ex) when (ex.InnerException is OperationCanceledException && cts.IsCancellationRequested)
            {
            }
            catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
            {
                onFault?.Invoke(inner);
            }
            catch (Exception ex)
            {
                onFault?.Invoke(ex);
            }
        });

        return new SimulatedScriptHandle(loadContext, cts, task);
    }

    private sealed class SimulatedScriptHandle(
        SynapseLoadContext loadContext,
        CancellationTokenSource cts,
        Task task) : IAsyncDisposable
    {
        private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(5);
        private int _disposed;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                await cts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
            }

            try
            {
                await task.WaitAsync(DrainTimeout).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (TimeoutException)
            {
            }
            catch (Exception)
            {
            }
            finally
            {
                cts.Dispose();
                RuntimeProtocol.Forget(loadContext);
                loadContext.Unload();
            }
        }
    }
}
