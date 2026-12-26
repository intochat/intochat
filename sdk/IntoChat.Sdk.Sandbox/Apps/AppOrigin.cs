using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
namespace IntoChat.Sdk.Sandbox.Apps;

[GenerateSerializer]
public sealed record AppOrigin(
    [property: Id(0)] string Publisher,
    [property: Id(1)] AppSource Source,
    [property: Id(2)] string Name,
    [property: Id(3)] string Version,
    [property: Id(4)] string? PublicationDigest = null,
    [property: Id(5)] string? InstalledByAccount = null,
    [property: Id(6)] AppRequirements? Consented = null,
    [property: Id(7)] string? PackageDigest = null);
