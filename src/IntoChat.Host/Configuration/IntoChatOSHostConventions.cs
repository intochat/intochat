using IntoChat.Capabilities.Storage.Confinement;
using IntoChat.Modules;

namespace IntoChat.Host.Configuration;

public static class IntoChatOSHostConventions
{
    private static int _registered;

    public static void EnsureRegistered()
    {
        ModuleDescriptorBinding.InitializeConfigurationRoot();
        if (Interlocked.Exchange(ref _registered, 1) != 0)
        {
            return;
        }

        HardDenyList.RegisterSegments(".intochat");
        BrainSourceFilter.RegisterDelimitedOwnership("github.repo", ["github.pr", "github.issue"], '#');
        BrainSourceFilter.RegisterDelimitedOwnership("linear.team", ["linear.issue"], '-', ignoreCase: true);
        BrainSourceFilter.RegisterWildcardOwnership("ai.work", "ai.work", "ai.work.item");
    }
}
