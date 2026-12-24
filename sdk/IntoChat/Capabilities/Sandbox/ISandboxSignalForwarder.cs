namespace IntoChat.Modules.Apps;

public interface ISandboxSignalForwarder
{
    Task ForwardSignalAsync(
        string brainId,
        string signalName,
        string payloadJson,
        CancellationToken cancellationToken = default);
}

public sealed class NullSandboxSignalForwarder : ISandboxSignalForwarder
{
    public static readonly NullSandboxSignalForwarder Shared = new();

    public Task ForwardSignalAsync(string brainId, string signalName, string payloadJson, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
