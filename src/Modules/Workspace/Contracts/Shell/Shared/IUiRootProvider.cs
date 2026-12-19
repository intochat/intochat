namespace IntoChat.OS.Modules.Flutter;

public interface IUiRootProvider
{
    string? ActivationApp => null;
    string? ShellMode => null;
    Task<ViewRef> Connect(CancellationToken cancellationToken);
}
