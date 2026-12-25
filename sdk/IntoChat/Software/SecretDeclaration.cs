namespace IntoChat.Secrets;

public sealed record SecretDeclaration(
    string Key,
    string Label,
    bool Required = false,
    string[]? AllowedSniHosts = null);
