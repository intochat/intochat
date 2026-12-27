using IntoChat.Sdk.Settings;

namespace ArtCraft.Software.Suite.Internal;

internal sealed class ArtCraftSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: ArtCraftSuiteSoftware.PackageId,
        SectionTitle: "ArtCraft Host Bridge & Direct Save",
        Icon: "layers",
        Fields:
        [
            new SettingField(
                "artcraft.direct_ctrl_s",
                "Direct Ctrl+S Disk Save (craft-web-host)",
                "toggle",
                "Write Ctrl+S saves atomically back to opened leased disk files with FastCDC rollback."),
            new SettingField(
                "artcraft.sync_owner_theme",
                "Sync Owner Name, Theme & Reduce Motion",
                "toggle",
                "Pre-seed author name and WarmPaper/ObsidianInk theme into all 17 WASM studios."),
            new SettingField(
                "artcraft.local_collab_relay",
                "Local & Mesh Collab Relay URL",
                "text",
                "Override external collab server with sovereign ws://127.0.0.1/collab relay."),
            new SettingField(
                "artcraft.default_associations",
                "Default ArtCraft File Associations",
                "toggle",
                "Bind .xlsx to GridCraft, .figcraft to FigCraft, .pdf to PdfCraft, .docx to WordCraft, and .pptx to DeckCraft."),
        ],
        Section: SettingsSectionId.ArtCraft);
}
