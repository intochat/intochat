namespace IntoChat.OS.Signals.Watch;

public interface ISignalDelivery
{
    Task DeliveredAsync(CancellationToken cancellationToken);
}
