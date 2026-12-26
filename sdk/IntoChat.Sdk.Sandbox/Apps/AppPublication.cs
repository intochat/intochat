using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
namespace IntoChat.Sdk.Sandbox.Apps;

[GenerateSerializer]
public sealed record AppPublicationRef(
    [property: Id(0)] string Publisher,
    [property: Id(1)] AppSource.Brain Source,
    [property: Id(2)] string Name,
    [property: Id(3)] string Version,
    [property: Id(4)] string Digest);

[GenerateSerializer]
public sealed record AppPublication(
    [property: Id(0)] AppPublicationRef Reference,
    [property: Id(1)] DateTimeOffset PublishedAt,
    [property: Id(2)] SoftwareScreenSpec Manifest,
    [property: Id(3)] string? Preview);
