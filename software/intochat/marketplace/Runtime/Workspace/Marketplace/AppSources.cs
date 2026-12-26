using IntoChat.Sdk.Sandbox.Apps;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal static class AppSources
{
    public static string? Scope(this AppSource source)
        => source is AppSource.Brain brain ? new BrainId(brain.BrainId).Value : null;
}
