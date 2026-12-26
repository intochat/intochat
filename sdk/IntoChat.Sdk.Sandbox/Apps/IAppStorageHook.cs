using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
namespace IntoChat.Sdk.Sandbox.Apps;

public interface IAppStorageHook
{
    Task OnRetired(string brainId, string appKey, CancellationToken cancellationToken);

    Task OnCreated(string brainId, string appKey, CancellationToken cancellationToken) => Task.CompletedTask;

    Task RequireRebindable(string brainId, string appKey, string slot, CancellationToken cancellationToken) => Task.CompletedTask;
}
