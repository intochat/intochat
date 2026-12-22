using IntoChat.OS.UI;
using IntoChat.CreativeStudio.Screens;
using IntoChat.OS.Modules.ArtCraft;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.CreativeStudio;

internal static class CreativeStudioView
{
    public static Node RenderFramelessWasmStudio(CreativeStudioAppState state, ArtCraftAppDescriptor descriptor, string mode)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(descriptor);
        var safeWebUrl = CreativeStudioRuntime.BuildDocumentAwareWebUrl(descriptor, state.WebUrl, state.ActiveDocument);
        var browser = WebBrowser(safeWebUrl, $"{descriptor.Title} WASM Studio", $"studio-{descriptor.Id}-wasm", height: 920, executionMode: mode, automationName: $"{descriptor.Title} WASM Studio", chrome: "frameless");

        Node body = !string.IsNullOrWhiteSpace(state.LastError)
            ? VStack(Space.Sm)[
                ErrorBoundaryCard($"{descriptor.Title} bundle warning", state.LastError!, detail: $"Resolved URL: {safeWebUrl}", retryLabel: "Retry", retryCommand: Sends(new CreativeStudioEnsureBundle(descriptor.Id))),
                browser
            ]
            : browser;

        return AppShell($"studio-{descriptor.Id}-shell", sidebar: null, body: body, toolbar: null, inspector: null, automationName: descriptor.Title, edgeToEdge: string.IsNullOrWhiteSpace(state.LastError), paneToggles: false);
    }

    public static Node RenderMcpStudio(CreativeStudioAppState state, ArtCraftAppDescriptor descriptor, string mode)
        => CreativeStudioMcpView.RenderMcpStudio(state, descriptor, mode);
}
