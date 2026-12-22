using IntoChat.OS.Signals;

namespace IntoChat.OS.Brains;

public interface ICreationHandler
{
    Task Created(string brainId, Created created, CancellationToken cancellationToken);
}
