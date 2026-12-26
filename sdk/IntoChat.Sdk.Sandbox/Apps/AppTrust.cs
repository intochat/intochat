using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
namespace IntoChat.Sdk.Sandbox.Apps;

public static class AppTrust
{
    public const string CompiledTypeSetting = "__CompiledType";

    public static bool IsOsTrusted(IReadOnlyDictionary<string, string>? settings)
        => settings is not null && settings.TryGetValue(CompiledTypeSetting, out var type) && !string.IsNullOrWhiteSpace(type);

    public static bool IsOsTrusted(AppSnapshot? app) => app is not null && IsOsTrusted(app.Settings);
}
