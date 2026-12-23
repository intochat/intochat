using DigitalBrain;
using IntoChat.Access;

namespace IntoChat.Modules.Apps;

internal static class FriendsModuleAuthority
{
    public const string FriendsModule = "apps.friends";

    public static IDisposable? AsFriendsModule(IServiceProvider services, BrainId brain)
    {
        var edge = (CallerAuthority?)services.GetService(typeof(CallerAuthority));
        return edge?.Enter(edge.Module(FriendsModule, brain));
    }
}
