using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.Cloud.Devices;

[JsonConverter(typeof(JsonStringEnumConverter<ComputeConsentMode>))]
public enum ComputeConsentMode
{
    [JsonStringEnumMemberName("auto-all")] AutoAll = 0,
    [JsonStringEnumMemberName("explicit-toggle")] ExplicitToggle = 1,
    [JsonStringEnumMemberName("disabled")] Disabled = 2,
}

[JsonConverter(typeof(JsonStringEnumConverter<ClientDevicePlatform>))]
public enum ClientDevicePlatform
{
    [JsonStringEnumMemberName("unknown")] Unknown = 0,
    [JsonStringEnumMemberName("windows")] Windows = 1,
    [JsonStringEnumMemberName("macos")] MacOS = 2,
    [JsonStringEnumMemberName("linux")] Linux = 3,
    [JsonStringEnumMemberName("android")] Android = 4,
    [JsonStringEnumMemberName("ios")] IOS = 5,
}

public static class ClientComputeConsentPolicy
{
    public const string SettingsToggleKey = "allow-client-code-sandbox";
    public const string SettingsVariableKey = "settings.toggle." + SettingsToggleKey;
    public const string AllowWindowsFolderGatewayToggleKey = "allow-windows-folder-gateway";
    public const string AllowWindowsFolderGatewayVariableKey = "settings.toggle." + AllowWindowsFolderGatewayToggleKey;
    public const string AllowConsoleToggleKey = "allow-console";
    public const string AllowConsoleVariableKey = "settings.toggle." + AllowConsoleToggleKey;
    public const string AllowConnectedEngineeringToggleKey = "allow-connected-engineering";
    public const string AllowConnectedEngineeringVariableKey = "settings.toggle." + AllowConnectedEngineeringToggleKey;
    public const string CodeSandboxCapability = "ICodeSandbox";
    public const string WindowsFolderGatewayCapability = "IWindowsFolderGateway";
    public const string ConsoleCapability = "IConsole";
    public const string ConnectedEngineeringCapability = "IEngineerRuns";

    public static ClientDevicePlatform DetectCurrentPlatform() =>
        OperatingSystem.IsAndroid() ? ClientDevicePlatform.Android :
        OperatingSystem.IsIOS() ? ClientDevicePlatform.IOS :
        OperatingSystem.IsWindows() ? ClientDevicePlatform.Windows :
        OperatingSystem.IsMacOS() ? ClientDevicePlatform.MacOS :
        OperatingSystem.IsLinux() ? ClientDevicePlatform.Linux :
        ClassifyPlatform(RuntimeInformation.OSDescription);

    public static ClientDevicePlatform ClassifyPlatform(string? osDescription)
    {
        if (string.IsNullOrWhiteSpace(osDescription)) { return ClientDevicePlatform.Unknown; }
        if (ContainsAny(osDescription, "android")) { return ClientDevicePlatform.Android; }
        if (ContainsAny(osDescription, "ios", "iphone", "ipad")) { return ClientDevicePlatform.IOS; }
        if (ContainsAny(osDescription, "windows", "win32")) { return ClientDevicePlatform.Windows; }
        if (ContainsAny(osDescription, "macos", "mac os", "darwin", "os x")) { return ClientDevicePlatform.MacOS; }
        return ContainsAny(osDescription, "linux") ? ClientDevicePlatform.Linux : ClientDevicePlatform.Unknown;
    }

    private static bool ContainsAny(string text, params ReadOnlySpan<string> needles)
    {
        foreach (var needle in needles)
        {
            if (text.Contains(needle, StringComparison.OrdinalIgnoreCase)) { return true; }
        }
        return false;
    }

    public static bool DefaultAllowClientCodeSandbox(ClientDevicePlatform platform)
        => platform is ClientDevicePlatform.Windows or ClientDevicePlatform.MacOS or ClientDevicePlatform.Linux;
    public static bool DefaultAllowClientCodeSandbox(string? osDescription) => DefaultAllowClientCodeSandbox(ClassifyPlatform(osDescription));
    public static bool DefaultAllowClientCodeSandboxForCurrentPlatform() => DefaultAllowClientCodeSandbox(DetectCurrentPlatform());

    public static bool DefaultAllowConnectedEngineering(ClientDevicePlatform platform) => platform switch { _ => false };
    public static bool DefaultAllowConnectedEngineering(string? osDescription) => DefaultAllowConnectedEngineering(ClassifyPlatform(osDescription));
    public static bool DefaultAllowConnectedEngineeringForCurrentPlatform() => DefaultAllowConnectedEngineering(DetectCurrentPlatform());

    public static bool HasCodeSandboxCapability(string[]? advertisedCapabilities) => HasCapability(advertisedCapabilities, CodeSandboxCapability);
    public static bool HasWindowsFolderGatewayCapability(string[]? advertisedCapabilities) => HasCapability(advertisedCapabilities, WindowsFolderGatewayCapability);
    public static bool HasConsoleCapability(string[]? advertisedCapabilities) => HasCapability(advertisedCapabilities, ConsoleCapability);
    public static bool HasConnectedEngineeringCapability(string[]? advertisedCapabilities) => HasCapability(advertisedCapabilities, ConnectedEngineeringCapability);

    private static bool HasCapability(string[]? advertisedCapabilities, string capability)
        => advertisedCapabilities is { Length: > 0 }
            && advertisedCapabilities.Any(c => string.Equals(c?.Trim(), capability, StringComparison.Ordinal));

    public static string[] CapabilitiesFor(bool advertiseCodeSandbox)
        => CapabilitiesFor(advertiseCodeSandbox, false, false, false);

    public static string[] CapabilitiesFor(bool advertiseCodeSandbox, bool advertiseWindowsFolderGateway, bool advertiseConsole)
        => CapabilitiesFor(advertiseCodeSandbox, advertiseWindowsFolderGateway, advertiseConsole, false);

    public static string[] CapabilitiesFor(bool advertiseCodeSandbox, bool advertiseWindowsFolderGateway, bool advertiseConsole, bool advertiseConnectedEngineering)
    {
        var list = new List<string>(4);
        if (advertiseCodeSandbox) { list.Add(CodeSandboxCapability); }
        if (advertiseWindowsFolderGateway) { list.Add(WindowsFolderGatewayCapability); }
        if (advertiseConsole) { list.Add(ConsoleCapability); }
        if (advertiseConnectedEngineering) { list.Add(ConnectedEngineeringCapability); }
        return [.. list];
    }

    public static bool IsEligibleForCodeSandbox(ComputeConsentMode consentMode, bool allowClientCodeSandbox, bool sandboxReady, string[]? advertisedCapabilities)
        => sandboxReady && consentMode switch
        {
            ComputeConsentMode.ExplicitToggle => allowClientCodeSandbox && HasCodeSandboxCapability(advertisedCapabilities),
            ComputeConsentMode.AutoAll => advertisedCapabilities is null || HasCodeSandboxCapability(advertisedCapabilities),
            _ => false,
        };

    public static bool IsEligibleForConnectedEngineering(bool allowConnectedEngineering, string[]? advertisedCapabilities)
        => allowConnectedEngineering && HasConnectedEngineeringCapability(advertisedCapabilities);
}
