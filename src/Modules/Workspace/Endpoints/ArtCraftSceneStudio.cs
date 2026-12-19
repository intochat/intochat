using IntoChat.OS.Modules.ArtCraft;

namespace IntoChat.OS.Modules.Apps;

internal static class ArtCraftSceneStudio
{
    public static string Render(ArtCraftAppDescriptor d, string? activeDocument, string bridgeScript)
    {
        ArgumentNullException.ThrowIfNull(d);
        return ArtCraftWebAssets.RenderSceneStudio(d, activeDocument, bridgeScript);
    }
}
