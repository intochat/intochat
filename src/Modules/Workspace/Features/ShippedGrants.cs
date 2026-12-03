using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Modules.ArtCraft;

namespace IntoChat.OS.Modules.Apps;

// What each first-party shell app reaches outside its own namespace, granted when the brain holds it as a shipped
// copy from the os publisher. Targets are plain-neuron ids ({type}/{brain}/{key}); a person's own grants are untouched.
internal static class ShippedGrants
{
    public const string Publisher = "os";

    public static Grant[] For(string brain, string app) => app switch
    {
        "desktop" => Tuples(brain, app, [Workspace(brain), Apps(brain), Person(brain), Compute(brain),
            $"apps.installed/{brain}/*",
            $"chat/{IntoChat.OS.Host.Primitives.AppRef.Of(new DigitalBrain.BrainId(brain), "ino").ChildKey("transcript")}", $"agent/{brain}/*"]),
        ShippedApps.Settings => Tuples(brain, app, [Apps(brain), $"apps.store/{brain}/*", $"apps.installed-modules/{brain}/*",
            $"integrations.accounts/{brain}/*", $"ai.models/{brain}/*", $"ai.memory/{brain}/*", $"chat-index/{brain}/*"]),
        ShippedApps.Creator => Tuples(brain, app, [Apps(brain), $"behavior.host/{brain}/*", $"workspace.scripts/{brain}/*",
            $"social.posts/{brain}/*", "apps.marketplace/system/*", $"grants.default/{brain}/*", $"approvals/{brain}/*",
            $"creator.reads/{brain}/*", $"trace.reader/{brain}/*", $"ino.synapses/{brain}/*", $"synapse.definitions/{brain}/*"]),
        "marketplace" => Tuples(brain, app, [Apps(brain), $"apps.store/{brain}/*", $"apps.experiences/{brain}/*", "apps.marketplace/system/*"]),
        "friends" => Tuples(brain, app, [$"friends.links/{brain}/*", $"chat-index/{brain}/*", $"chat/{brain}/*", $"conversation/{brain}/*", "apps.marketplace/system/*"]),
        "creative-studio" => Tuples(brain, app, [$"apps.artcraft-engine/{brain}/*", $"artcraft/{brain}/*", $"mcp/{brain}/*", WorkspaceFiles(brain)]),
        var craft when ArtCraftCatalog.IsArtCraftApp(craft) => Tuples(
            brain,
            ArtCraftCatalog.NormalizeAppId(craft),
            [$"apps.artcraft-engine/{brain}/*", $"artcraft/{brain}/*", $"mcp/{brain}/*", WorkspaceFiles(brain)]),
        // The studios that open, save and export documents as workspace files (IWorkspaceFiles); Data Studio and Ino query
        // datasets through the data door (IData).
        "data" => Tuples(brain, app, [WorkspaceFiles(brain), Data(brain)]),
        ShippedApps.Ino => Tuples(brain, app, [WorkspaceFiles(brain), Data(brain), $"apps.experiences/{brain}/*", "apps.marketplace/system/*"]),
        "markdraw" => Tuples(brain, app, [WorkspaceFiles(brain), $"control.canvas/{brain}/*"]),
        "swe-board" or "swe-arch" or "swe-dev" or "swe-qa" => Tuples(
            brain,
            app,
            [
                $"conversation/{brain}/*",
                $"ai.memory/{brain}/*",
                $"ai.llm/{brain}/*",
                $"relate.graph/{brain}/*",
                $"linear.team/{brain}/*",
                $"linear.project/{brain}/*",
                $"linear.issue/{brain}/*",
                $"devbox/{brain}/*",
                $"devbox.roslyn/{brain}/*",
                $"devbox.aspire/{brain}/*",
                $"control.canvas/{brain}/*",
                $"control.codeDiff/{brain}/*",
                $"control.kanban/{brain}/*",
                WorkspaceFiles(brain),
            ]),
        _ => [],
    };

    private static string WorkspaceFiles(string brain) => $"{WorkspaceFilesDefaults.TypeName}/{brain}/*";

    private static string Data(string brain) => $"ino.data/{brain}/{IData.DefaultKey}";

    private static string Workspace(string brain) => $"ui.workspace/{brain}/main";
    private static string Apps(string brain) => IntoChat.OS.Host.Primitives.AppRef.WildcardTarget(new DigitalBrain.BrainId(brain));
    private static string Person(string brain) => $"person/{brain}/profile";
    private static string Compute(string brain) => $"ui.compute/{brain}/compute";

    private static Grant[] Tuples(string brain, string app, string[] targets)
        => [.. targets.Select(target => Grant.Tuple($"brain:{brain}", $"app:{IntoChat.OS.Host.Primitives.AppRef.Of(new DigitalBrain.BrainId(brain), app).Key}", target, GrantRelations.Run))];
}
