using IntoChat.Capabilities.Storage.Confinement;

namespace IntoChat.Host.Configuration;

public static class IntoChatOSHostConventions
{
    private static int _registered;

    public static void EnsureRegistered()
    {
        if (Interlocked.Exchange(ref _registered, 1) != 0)
        {
            return;
        }

        HardDenyList.RegisterSegments(".intochat");
    }
}
