using DigitalBrain;
using IntoChat.Access;

namespace IntoChat.Modules.Apps;

internal static class FriendsModuleAuthority
{
    public const string FriendsModule = "apps.friends";

    public static IDisposable? AsFriendsModule(IServiceProvider services, BrainId brain)
    {
        var edge = (EdgeAuthority?)services.GetService(typeof(EdgeAuthority));
        return edge?.Enter(edge.Module(FriendsModule, brain));
    }
}
