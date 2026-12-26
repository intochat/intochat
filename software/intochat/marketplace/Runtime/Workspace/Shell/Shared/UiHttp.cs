namespace IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Shared;

internal static class UiScope
{
    public static string Key(string scope, string name) => $"{scope}/ui/{name}";
}

internal static class UiHttp
{
}
