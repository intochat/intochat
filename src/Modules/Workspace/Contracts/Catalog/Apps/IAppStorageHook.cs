namespace IntoChat.OS.Modules.Apps;

public interface IAppStorageHook
{
    Task OnRetired(string brainId, string appKey, CancellationToken cancellationToken);

    Task OnCreated(string brainId, string appKey, CancellationToken cancellationToken) => Task.CompletedTask;

    Task RequireRebindable(string brainId, string appKey, string slot, CancellationToken cancellationToken) => Task.CompletedTask;
}
