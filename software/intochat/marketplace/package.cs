namespace IntoChat.Software.IntoChat.Marketplace;

[SoftwarePackage("intochat", "marketplace", "1.0.0")]
public sealed class MarketplacePackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("intochat", "marketplace");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        Title = "IntoChat Marketplace",
        Description = "Unified catalog for Apps, Knowledge Packs, and Skills governed by IntoChat Cloud distribution.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        Hosting = new SoftwareHosting(
            ResourceName: "marketplace",
            OptionsSection: "IntoChatOS:Modules:marketplace:Options"),
    };
}
