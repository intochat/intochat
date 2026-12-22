using System.Text.Json.Serialization;
using IntoChat.Sdk;

namespace IntoChat.Modules.Microsoft.Windows;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(WindowsRootInput))]
[JsonSerializable(typeof(WindowsFolderGrantInput))]
[JsonSerializable(typeof(WindowsFolderGrant))]
[JsonSerializable(typeof(WindowsFolderGrant[]))]
[JsonSerializable(typeof(WindowsDeviceResponse))]
[JsonSerializable(typeof(WindowsFoldersResponse))]
[JsonSerializable(typeof(WindowsErrorResponse))]
internal sealed partial class WindowsEndpointsJsonContext : JsonSerializerContext;
