namespace IntoChat.OS.Modules.Configuration;

public sealed class ModuleConfigurationOptions
{
    public string Root { get; init; } = "IntoChatOS";

    public static ModuleConfigurationOptions Current { get; set; } = new();
}
