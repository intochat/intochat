using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using Orleans.Runtime;

namespace IntoChat.Software.Files.Internal;

[GenerateSerializer, Alias("files.screen-state")]
internal sealed class FilesScreenState
{
    [Id(0)]
    public string ActiveMountLabel { get; set; } = "local";

    [Id(1)]
    public string CurrentPath { get; set; } = string.Empty;
}

[GrainType("screen.files")]
internal sealed class FilesScreen(
    [PersistentState("files-screen", "brain-state")] IPersistentState<FilesScreenState> state)
    : Screen<FilesScreenState>(state)
{
    protected override View Render(FilesScreenState state)
        => new("Files", new EmptyStateNode("Files", $"{state.ActiveMountLabel}:{state.CurrentPath}"));
}
