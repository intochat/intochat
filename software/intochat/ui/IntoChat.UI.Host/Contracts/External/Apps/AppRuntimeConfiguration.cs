namespace IntoChat.Modules.Apps;

public static class AppRuntimeConfiguration
{
    public static string AccountBindingKey(string slot) => "Account__" + slot;
}
