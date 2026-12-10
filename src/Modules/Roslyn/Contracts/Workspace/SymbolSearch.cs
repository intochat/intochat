namespace IntoChat.OS.Modules.Microsoft.Roslyn;

public sealed record SymbolSearch(
    string Query = "",
    int Limit = 20,
    string? Path = null,
    bool IncludeLocals = false);
