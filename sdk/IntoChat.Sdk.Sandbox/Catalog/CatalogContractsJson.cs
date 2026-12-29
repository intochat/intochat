using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI.Controls;

namespace IntoChat.Sdk.Sandbox.Catalog;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ProfileState))]
[JsonSerializable(typeof(ProfilePostItem))]
[JsonSerializable(typeof(AppTile))]
[JsonSerializable(typeof(AppTile[]))]
[JsonSerializable(typeof(MarketplaceSourceDescriptor))]
[JsonSerializable(typeof(MarketplaceSourceDescriptor[]))]
[JsonSerializable(typeof(PortableBrainSnapshot))]
[JsonSerializable(typeof(BehaviorScriptManifest))]
public sealed partial class CatalogContractsJson : JsonSerializerContext;
