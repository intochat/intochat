namespace DigitalBrain.Capabilities.Connections;

public interface IConnectionBindings
{
    ValueTask<bool> IsBound(string connectionKey, CancellationToken cancellationToken = default);
}

public sealed class NoConnectionBindings : IConnectionBindings
{
    public ValueTask<bool> IsBound(string connectionKey, CancellationToken cancellationToken = default)
        => ValueTask.FromResult(false);
}
