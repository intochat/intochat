using DigitalBrain.Kernel;

namespace DigitalBrain.Runtime.Orleans;

internal sealed class DeliveryHub
{
    private readonly DeliverySubscriptions _subscriptions = new();

    public void Publish(string brain, SignalDelivery delivery)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brain);
        _subscriptions.Publish(brain, delivery);
    }

    public IAsyncEnumerable<SignalDelivery> Listen(string brain, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brain);
        return _subscriptions.Listen(brain, cancellationToken);
    }
}
