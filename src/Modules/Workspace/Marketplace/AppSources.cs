using IntoChat.Brains;

namespace IntoChat.Modules.Apps;

internal static class AppSources
{
    public static string? Scope(this AppSource source)
        => source is AppSource.Brain brain ? BrainScope.Create(brain.AccountId, brain.BrainId).Id : null;
}
