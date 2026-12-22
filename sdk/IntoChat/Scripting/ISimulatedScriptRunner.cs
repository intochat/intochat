namespace IntoChat.Scripting;

public interface ISimulatedScriptRunner
{
    IAsyncDisposable StartScript(byte[] assemblyBytes, IBrain brain, Action<Exception>? onFault = null);
}
