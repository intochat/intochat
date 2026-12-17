using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Apps.Settings;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(SettingsMintFriendCode))]
[JsonSerializable(typeof(SettingsRedeemFriendCode))]
[JsonSerializable(typeof(SettingsUnfriend))]
[JsonSerializable(typeof(SettingsLookupHandle))]
[JsonSerializable(typeof(SettingsSetFriendPermission))]
[JsonSerializable(typeof(SettingsInlineSave))]
[JsonSerializable(typeof(SettingsUnlockPinVaultGui))]
[JsonSerializable(typeof(SettingsMigratePinVaultLegacy))]
[JsonSerializable(typeof(SettingsGenerateSovereignMeshInvite))]
[JsonSerializable(typeof(SettingsAcceptSovereignMeshInvite))]
[JsonSerializable(typeof(SettingsConfigureIntoChatCloudMode))]
[JsonSerializable(typeof(SettingsSyncIntoChatCloud))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class SettingsJson : JsonSerializerContext;

internal sealed record FullMemoryExportBundle(
    long Revision,
    MemoryNote[] Notes,
    MemoryFact[] Facts,
    MemoryEpisode[] Episodes,
    MemoryGraphEdge[] Edges,
    MemoryCatalogHeader[] GrainEntries);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, WriteIndented = true)]
[JsonSerializable(typeof(MemorySnapshot))]
[JsonSerializable(typeof(FullMemoryExportBundle))]
internal sealed partial class SettingsMemoryJson : JsonSerializerContext;
