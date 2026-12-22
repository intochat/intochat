using IntoChat.Signals;

namespace IntoChat.Brains;

public interface ICreationHandler
{
    Task Created(string brainId, Created created, CancellationToken cancellationToken);
}
