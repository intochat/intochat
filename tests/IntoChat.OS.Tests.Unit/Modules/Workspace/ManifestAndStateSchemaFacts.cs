using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.Apps;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace;

public sealed class ManifestAndStateSchemaFacts
{
    [Fact]
    public void BuildManifestResponse_includes_installed_and_dynamic_apps_with_capabilities()
    {
        var installed = new AppSnapshot(
            Name: "tasks",
            Manifest: new AppManifest(
                Title: "Tasks",
                Description: "Task tracker",
                Operations: [new AppOperation("add", "Add task")],
                Settings: [],
                Slots: [],
                Icon: "check",
                Category: "Workspace",
                Launch: AppLaunch.Windowed),
            Spec: "spec",
            Files: new Dictionary<string, string>(),
            Settings: new Dictionary<string, string>(),
            Connections: new Dictionary<string, string>(),
            Version: "1.0.0",
            Status: AppStatus.Live,
            Activity: [],
            Versions: []);

        var dynamicApp = new AppSnapshot(
            Name: "vibe-calc",
            Manifest: new AppManifest(
                Title: "Calculator",
                Description: "Dynamic VibeOS app",
                Operations: [],
                Settings: [],
                Slots: [],
                Icon: "sparkles",
                Category: "Workspace",
                Launch: AppLaunch.Windowed),
            Spec: string.Empty,
            Files: new Dictionary<string, string>(),
            Settings: new Dictionary<string, string>(),
            Connections: new Dictionary<string, string>(),
            Version: "1.0.0",
            Status: AppStatus.Live,
            Activity: [],
            Versions: []);

        var manifest = AppsEndpoints.BuildManifestResponse("local", [("tasks", installed), ("vibe-calc", dynamicApp)]);

        Assert.Equal(1, manifest.SchemaVersion);
        Assert.Equal("local", manifest.BrainId);
        Assert.Equal(2, manifest.Apps.Count);

        var tasks = Assert.Single(manifest.Apps, a => a.Id == "tasks");
        Assert.Equal("installed", tasks.Kind);
        Assert.Contains("add", tasks.Capabilities);
        Assert.Contains("windowed", tasks.Capabilities);

        var calc = Assert.Single(manifest.Apps, a => a.Id == "vibe-calc");
        Assert.Equal("dynamic", calc.Kind);
        Assert.Equal("Calculator", calc.Title);
        Assert.Contains("dynamic-screen", calc.Capabilities);
        Assert.Contains("windowed", calc.Capabilities);
    }

    [Fact]
    public void ConversationNeuron_MigrateState_upgrades_legacy_v0_state_to_current_schema_version()
    {
        var legacy = new ConversationState { Revision = 7, Title = "Legacy Thread" };
        Assert.Equal(0, legacy.SchemaVersion);

        var migrated = ConversationNeuron.MigrateState(legacy);

        Assert.Equal(ConversationNeuron.CurrentStateSchemaVersion, migrated.SchemaVersion);
        Assert.Equal(7, migrated.Revision);
        Assert.Equal("Legacy Thread", migrated.Title);

        var idempotent = ConversationNeuron.MigrateState(migrated);
        Assert.Same(migrated, idempotent);
    }
}
