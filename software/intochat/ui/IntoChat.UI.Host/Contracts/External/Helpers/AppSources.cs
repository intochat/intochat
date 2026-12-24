
namespace IntoChat.Modules.Apps;

internal static class AppSources
{
    public static string? Scope(this AppSource source)
        => source is AppSource.Brain brain ? new BrainId(brain.BrainId).Value : null;
}
