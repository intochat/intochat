namespace DigitalBrain.Scripting;

/// <summary>
/// Simulator-only runner for compiled top-level behavior script assemblies in <c>TestOS</c>.
/// Production hosts execute behavior scripts out-of-process and never register this interface.
/// </summary>
public interface ISimulatedScriptRunner
{
    /// <summary>
    /// Loads <paramref name="assemblyBytes"/> into an isolated collectible load context and starts its
    /// top-level entry point bound to <paramref name="brain"/>. Disposing the returned handle cancels
    /// execution, awaits shutdown, and unloads the load context.
    /// </summary>
    IAsyncDisposable StartScript(byte[] assemblyBytes, IBrain brain, Action<Exception>? onFault = null);
}
