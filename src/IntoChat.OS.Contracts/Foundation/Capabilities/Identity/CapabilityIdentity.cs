using DigitalBrain;
using DigitalBrain.Capabilities;

namespace DigitalBrain.Capabilities.Identity;

public static class CapabilityIdentity
{
    private static readonly BrainId Scope = new("system");

    public static Task<IIdentity> Identity(this ICapabilityBroker broker, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(broker);
        return broker.Resolve<IIdentity>(Scope, cancellationToken);
    }

    public static Task<IGrants> Grants(this ICapabilityBroker broker, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(broker);
        return broker.Resolve<IGrants>(Scope, cancellationToken);
    }
}
