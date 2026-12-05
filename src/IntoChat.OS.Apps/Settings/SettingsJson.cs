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
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(MemorySnapshot))]
internal sealed partial class SettingsJson : JsonSerializerContext;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, WriteIndented = true)]
[JsonSerializable(typeof(MemorySnapshot))]
internal sealed partial class SettingsMemoryJson : JsonSerializerContext;
