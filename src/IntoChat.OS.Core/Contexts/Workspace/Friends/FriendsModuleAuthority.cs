using DigitalBrain;
using DigitalBrain.Access;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Enters the Friends bounded context's own module authority (<c>apps.friends</c>) when a cross-brain peer
/// callback needs to persist state, publish brain-local signals, pin peer keys, or read brain-local neurons.
/// </summary>
internal static class FriendsModuleAuthority
{
    public const string FriendsModule = "apps.friends";

    public static IDisposable? AsFriendsModule(IServiceProvider services, BrainId brain)
    {
        var edge = (EdgeAuthority?)services.GetService(typeof(EdgeAuthority));
        return edge?.Enter(edge.Module(FriendsModule, brain));
    }
}
