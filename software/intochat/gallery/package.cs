namespace IntoChat.Software.IntoChat.Gallery;

[SoftwarePackage("intochat", "gallery", "1.0.0")]
public sealed class GalleryPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "gallery"), "1.0.0")
    {
        Title = "IntoChat Media Gallery",
        Description = "Workspace media browser with one-click handoff into ArtCraft studios.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        Hosting = new SoftwareHosting(
            ResourceName: "gallery",
            OptionsSection: "IntoChatOS:Modules:gallery:Options"),
        ProvidesNeuronAliases = ["IMediaGallery"],
    };
}
