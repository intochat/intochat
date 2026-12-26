using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
namespace IntoChat.Sdk.Sandbox.Apps;

[GenerateSerializer]
public sealed record AppInstallReceipt(
    [property: Id(0)] Guid OperationId,
    [property: Id(1)] AppPublicationRef Publication,
    [property: Id(2)] string TargetName,
    [property: Id(3)] string AccountId);
