namespace IntoChat.Software.IntoChat.Marketplace;

[SoftwarePackage("intochat", "marketplace", "1.0.0")]
public sealed class MarketplacePackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "marketplace"), "1.0.0")
    {
        Title = "IntoChat Marketplace",
        Description = "Unified catalog for Apps, Knowledge Packs, and Skills backed by GitHub and local software sources.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        Hosting = new SoftwareHosting(
            ResourceName: "marketplace",
            OptionsSection: "IntoChatOS:Modules:marketplace:Options"),
        ProvidesNeuronAliases = ["IMarketplace"],
    };
}
