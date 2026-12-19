using DigitalBrain.Modules;

namespace MODULE_NAMESPACE;

[Module(Id)]
public sealed class MODULE_CLASSModule : Module
{
    public const string Id = "MODULE_ID";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [Need.State("state")],
        Settings: [Setting.Of<MODULE_CLASSOptions>()],
        Secrets: []);
}

public sealed class MODULE_CLASSOptions
{
    public string Region { get; set; } = "default";
}
