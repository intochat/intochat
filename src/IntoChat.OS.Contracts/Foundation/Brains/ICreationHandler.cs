using DigitalBrain.Brains;
using DigitalBrain.Signals;

namespace DigitalBrain.Brains;

public interface ICreationHandler
{
    Task Created(string brainId, Created created, CancellationToken cancellationToken);
}
