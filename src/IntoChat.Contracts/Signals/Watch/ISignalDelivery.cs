namespace IntoChat.Signals.Watch;

public interface ISignalDelivery
{
    Task DeliveredAsync(CancellationToken cancellationToken);
}
