using IntoChat.Capabilities.Mesh;

namespace IntoChat.Modules.Apps;

[GenerateSerializer, Alias("apps.marketplace-listing")]
public sealed record MarketplaceListing(
    [property: Id(0)] string Publisher,
    [property: Id(1)] AppSource Source,
    [property: Id(2)] string Name,
    [property: Id(3)] string Title,
    [property: Id(4)] string Description,
    [property: Id(5)] string Version,
    [property: Id(6)] string? Icon,
    [property: Id(7)] AppRequirements? Requires = null,
    [property: Id(8)] AppPackage? Package = null);
