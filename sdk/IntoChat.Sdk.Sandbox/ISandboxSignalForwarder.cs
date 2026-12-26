using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
namespace IntoChat.Sdk.Sandbox;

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
