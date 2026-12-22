namespace IntoChat.Modules.Flutter;

public interface IUiRootProvider
{
    string? ActivationApp => null;
    string? ShellMode => null;
    Task<ViewRef> Connect(CancellationToken cancellationToken);
}
