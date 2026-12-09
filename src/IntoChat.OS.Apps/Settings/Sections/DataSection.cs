using DigitalBrain.UI;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;

/// <summary>Files and stored values: where the brain's data lives and what it uses for work.</summary>
internal sealed class DataSection : ISettingsSection
{
    public IReadOnlyList<string> Pages => ["files", "variables"];

    public Node Render(string pageId, SettingsContext context) => pageId switch
    {
        "variables" => SettingsPageRenderer.Render(VariablesPage(context), context),
        _ => SettingsPageRenderer.Render(FilesPage(context), context),
    };

    private static SettingsPageModel FilesPage(SettingsContext context)
    {
        var active = context.App.Connections.ActiveConnections ?? [];
        var rows = new List<SettingsRowModel>
        {
            new("files:storage", "IntoChat storage", "Uploads, exports and everything Ino saves.",
                Control: _ => Text("Connected").Muted()),
            new("files:computer", "This computer", "The local disk root this PC shares.",
                Control: _ => Text("Connected").Muted()),
            new("files:conflicts", "File conflicts", "Keep both versions, or resolve a conflicted revision.",
                Control: _ => Button("Resolve", "git-compare")
                    .Key("files:conflict-sheet")
                    .Small()
                    .Sends(new SettingsNavigate("files", "", "conflict"))),
        };
        rows.InsertRange(2, active.Select(connection => new SettingsRowModel(
            $"files:mount:{connection.Key}",
            connection.Key,
            Control: _ => Text(connection.Status.ToString()).Muted())));

        return new SettingsPageModel(
            "files",
            "Files",
            "Where your files live and how conflicts are handled.",
            [new SettingsGroupModel("mounts", "Locations", rows)]);
    }

    private static SettingsPageModel VariablesPage(SettingsContext context)
    {
        var state = context.App.Workspace;
        IReadOnlyList<string>[] rows =
        [
            .. (state.Variables ?? []).Select(static variable => (IReadOnlyList<string>)
            [
                variable.Key,
                SettingsRules.RedactSecretDisplay(variable.Key, variable.Value),
                "This brain",
            ]),
        ];

        return new SettingsPageModel(
            "variables",
            "Variables and secrets",
            "Values and credentials apps and Ino use for work.",
            [
                new SettingsGroupModel("entries", "Values",
                [
                    new SettingsRowModel("variables:table", "Variables and secrets",
                        Custom: new SettingsCustomField(_ => Table(
                            "Variables and secrets",
                            ["Name", "Value", "Scope"],
                            rows,
                            sourceNeuronUri: "neuron://local/os.settings/settings"))),
                ]),
            ]);
    }
}
