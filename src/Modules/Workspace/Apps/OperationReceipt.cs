namespace IntoChat.OS.Modules.Apps;

[GenerateSerializer, Alias("apps.operation-receipt")]
public sealed record OperationReceipt(
    [property: Id(0)] string Operation,
    [property: Id(1)] string Version,
    [property: Id(2)] string Digest,
    [property: Id(3)] AppInstallReceipt? Installation = null,
    [property: Id(4)] bool Verified = false);
