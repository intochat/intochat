using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
namespace IntoChat.Sdk.Sandbox.Apps;

public static class AppRuntimeConfiguration
{
    public static string AccountBindingKey(string slot) => "Account__" + slot;
}
