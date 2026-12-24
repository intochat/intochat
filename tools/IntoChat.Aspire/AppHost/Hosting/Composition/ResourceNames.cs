namespace IntoChat.Aspire.Hosting;

public static class ResourceNames
{
    public const string Root = "intochat";
    public const string Os = "os";
    public const string OsGateway = "os-gateway";
    public const string RootIcon = "Home";
    public const string OsIcon = "Server";
    public const string OsGatewayIcon = "ArrowRouting";

    public static string Shown(string softwareId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(softwareId);
        return softwareId == "webtools" ? "web" : softwareId;
    }

    public static string Icon(string softwareId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(softwareId);
        return softwareId switch
        {
            "ai" or "ino" => "BrainCircuit",
            "aspire" => "Pulse",
            "devices" => "Phone",
            "github" => "BranchFork",
            "mcp" => "PlugConnected",
            "orleans" => "Organization",
            "sandbox" => "Box",
            "flutter" or "ui" => "Desktop",
            "webtools" or "browser" => "Globe",
            "postgres" => "Database",
            "playwright" => "WindowDevTools",
            "artcraft" => "Color",
            _ => "Apps",
        };
    }

    public static string Child(string softwareId, string child)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(child);
        return $"{Shown(softwareId)}-{child}";
    }

    public static string[] OsInstances(IDistributedApplicationBuilder builder, IReadOnlyList<string> instances)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(instances);
        return instances.Count == 1 ? [Os] : [.. instances.Select(instance => $"{Os}-{instance}")];
    }

    public static string OsFrontFor(IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return OsGateway;
    }

    public static string OsRoleFor(IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return Os;
    }

    public static string RootFor(IDistributedApplicationBuilder builder, string fallbackName)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(fallbackName);
        return Root;
    }
}
