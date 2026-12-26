using IntoChat.Software.Settings.Internal.Settings.Rendering;
using IntoChat.Software.Settings.Internal.Settings.Sections.Appearance;
using IntoChat.Sdk.UI;
using System.Globalization;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Workspace;

internal sealed class DangerSection : ISettingsSection
{
    public const string CancelInoFlowsKey = "danger-stop-ino-cancel-flows";
    public IReadOnlyList<string> Pages => ["danger"];

    public Node Render(string pageId, SettingsContext context) => SettingsPageRenderer.Render(Page(context), context);

    private static SettingsPageModel Page(SettingsContext context)
    {
        var state = context.General;
        var archiveRows = new List<SettingsRowModel>
        {
            new("danger:archive-actions", "Backup", "Export or restore a portable archive, or permanently reset this workspace.") { Below = _ => new ActionRowNode([
                Kit.Button("Export brain archive", new SettingsExportBrain(), ButtonVariant.Primary, "download", "danger:export-brain", small: true),
                Kit.Button("Restore brain archive", new SettingsImportBrain(), ButtonVariant.Soft, "upload", "danger:import-brain", small: true),
                Kit.Button("Delete account / reset brain", new SettingsNavigate("danger", "", "confirm-delete"), ButtonVariant.DangerSecondary, Icons.Trash2, "danger:reset-brain", small: true),
            ], MaxVisible: 3, AutomationName: "Backup and reset actions") },
        };
        if (!string.IsNullOrWhiteSpace(state.ExportedArchiveJson))
        {
            archiveRows.Add(new("danger:exported-archive", "Exported brain archive",
                Custom: new SettingsCustomField(ctx => new CodeBlockNode(ctx.General.ExportedArchiveJson ?? "", "json", "Exported brain archive", MaxHeight: 300))));
        }

        return new SettingsPageModel("danger", "Danger zone", "Back up this workspace, stop Ino, or start over.",
            [InoStopGroup(context, state), new SettingsGroupModel("archive", "Backup and reset", archiveRows)], Danger: true);
    }

    private static Node CancelFlowsCheckBox(SettingsContext context, GeneralAppearanceState state)
        => context.Children.CheckBox(CancelInoFlowsKey, "Also cancel Ino's running flows (cannot be undone)", state.CancelInoFlows, Sends(new SettingsSetToggle(CancelInoFlowsKey, state.CancelInoFlows)), true);

    private static SettingsGroupModel InoStopGroup(SettingsContext context, GeneralAppearanceState state)
    {
        if (state.InoStopped is { } stopped)
        {
            var since = $"Stopped since {stopped.At.ToUniversalTime().ToString("d MMM, HH:mm 'UTC'", CultureInfo.InvariantCulture)}";
            return new SettingsGroupModel("ino-stop", "Ino", [
                new("danger:ino-stopped", "Ino is stopped",
                    stopped.CancelledFlows ? "Resume lets Ino start flows and answer again. The flows this stop cancelled stay cancelled; start them again if you need them."
                        : "Resume lets Ino start flows and answer again. Flows that were waiting carry on.",
                    Control: _ => Kit.Button("Resume Ino", new SettingsResumeIno(), ButtonVariant.Primary, Icons.Play, "danger:resume-ino", small: true)) { Below = _ => VStack(
                        Space.Xs,
                        StatusPill(StatusKind.Error, since),
                        context.Children.CheckBox(
                            CancelInoFlowsKey,
                            stopped.CancelledFlows ? "Ino's running flows were cancelled" : "Ino's running flows were kept",
                            stopped.CancelledFlows,
                            Sends(new SettingsSetToggle(CancelInoFlowsKey, stopped.CancelledFlows)),
                            false)) },
            ], Description: "Ino is stopped: it starts no flows, takes no turns and does nothing on its own.");
        }

        if (state.ConfirmingInoStop)
        {
            return new SettingsGroupModel("ino-stop", "Stop Ino?", [
                new("danger:ino-confirm", "Confirm stop", "Ino stops starting flows, taking turns and acting on its own until you resume it.") { Below = _ => VStack(
                        Space.Sm,
                        CancelFlowsCheckBox(context, state),
                        state.CancelInoFlows ? StatusPill(StatusKind.Error, "Ino's running flows will be cancelled. This cannot be undone: Resume does not restart them.")
                            : StatusPill(StatusKind.Idle, "Running flows are kept and wait at their next step."),
                        new ActionRowNode([
                            Kit.Button(state.CancelInoFlows ? "Stop Ino and cancel flows" : "Stop Ino now", new SettingsStopIno(state.CancelInoFlows, Confirmed: true), ButtonVariant.DangerPrimary, "power-off", "danger:stop-ino-confirm", small: true),
                            Kit.Button("Keep Ino running", new SettingsDismissStopIno(), icon: "x", key: "danger:stop-ino-dismiss", small: true),
                        ], MaxVisible: 2, AutomationName: "Confirm stop Ino actions")) },
            ]);
        }

        return new SettingsGroupModel("ino-stop", "Ino", [
            new("danger:ino-running", "Stop Ino", "Stop Ino from starting flows, taking turns and acting on its own. Only you, the brain's owner, can stop or resume it.",
                Control: _ => Kit.Button("Stop Ino", new SettingsStopIno(state.CancelInoFlows), ButtonVariant.DangerSecondary, "power-off", "danger:stop-ino", small: true)) { Below = _ => CancelFlowsCheckBox(context, state) },
        ]);
    }
}
