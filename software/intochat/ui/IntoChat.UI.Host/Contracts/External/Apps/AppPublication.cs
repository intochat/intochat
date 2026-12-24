namespace IntoChat.Modules.Apps;

public sealed record AppPublicationRef(
    string Publisher,
    AppSource.Brain Source,
    string Name,
    string Version,
    string Digest);

public sealed record AppPublication(
    AppPublicationRef Reference,
    DateTimeOffset PublishedAt,
    SoftwareScreenSpec Manifest,
    string? Preview);
