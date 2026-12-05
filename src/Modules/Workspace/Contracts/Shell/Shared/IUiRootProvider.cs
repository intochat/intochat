namespace IntoChat.OS.Modules.Flutter;

// A distribution selects its app-authored root and navigation receiver.
public interface IUiRootProvider
{
    string? ActivationApp => null;
    string? ShellMode => null;
    Task<ViewRef> Connect(CancellationToken cancellationToken);
}
