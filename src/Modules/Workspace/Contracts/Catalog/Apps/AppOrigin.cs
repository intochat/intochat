namespace IntoChat.OS.Modules.Apps;

public sealed record AppOrigin(
    string Publisher,
    AppSource Source,
    string Name,
    string Version,
    string? PublicationDigest = null,
    string? InstalledByAccount = null,
    AppRequirements? Consented = null,
    string? PackageDigest = null);
