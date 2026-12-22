namespace DigitalBrain.Signals.Watch;

public interface IInitialSignalWait
{
    IDisposable SuppressInitialWait();
    Task ReachedInitialWaitAsync(CancellationToken cancellationToken);
}
