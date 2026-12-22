namespace DigitalBrain.Signals.Watch;

public interface ISignalDelivery
{
    Task DeliveredAsync(CancellationToken cancellationToken);
}
