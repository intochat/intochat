using IntoChat.Software;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.Apps;

internal static class BuiltInSuiteDescriptors
{
    public static readonly IReadOnlyList<SoftwareDescriptor> All =
    [
        Suite("intochat", "data-studio", "Data Studio", "Interactive SQL and data exploration workspace.", SoftwareCategory.App),
        Suite("intochat", "gallery", "Gallery", "Visual media and generated asset gallery.", SoftwareCategory.App),
        Suite("intochat", "markdraw", "Markdraw", "Collaborative diagramming and whiteboard canvas.", SoftwareCategory.App),
        Suite("intochat", "tasks", "Tasks", "Personal and agent task tracking workspace.", SoftwareCategory.App),
        Suite("intochat", "calculator", "Calculator", "Expression evaluator and scientific calculator.", SoftwareCategory.App),
        Suite("intochat", "files", "Files", "Workspace file browser and previewer.", SoftwareCategory.App),
        Suite("intochat", "memory", "Memory", "Inspect indexed memories, scopes, promoted rules, and Graph B metrics.", SoftwareCategory.App),
        Suite("sqlite", "sqlite", "SQLite", "Embedded relational database engine.", SoftwareCategory.Storage),
        Suite("clickhouse", "clickhouse", "ClickHouse", "Columnar OLAP analytics database.", SoftwareCategory.Storage),
        Suite("searxng", "searxng", "SearXNG", "Privacy-respecting metasearch engine.", SoftwareCategory.Network),
        Suite("1password", "connect", "1Password Connect", "Secrets management connector for 1Password.", SoftwareCategory.System),
        Suite("vaultwarden", "server", "Vaultwarden", "Self-hosted Bitwarden-compatible secrets vault.", SoftwareCategory.System),
    ];

    public static void Register(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        foreach (var descriptor in All)
        {
            services.AddSingleton(descriptor);
        }
    }

    private static SoftwareDescriptor Suite(
        string owner,
        string name,
        string title,
        string description,
        SoftwareCategory category)
    {
        var id = new SoftwareId(owner, name);
        return new SoftwareDescriptor(id, "1.0.0")
        {
            Title = title,
            Description = description,
            Category = category,
            Delivery = SoftwareDeliveryKind.BuiltIn,
            Isolation = SoftwareIsolation.SandboxScript,
            AllowOsNativeFallback = true,
            Hosting = new SoftwareHosting(
                ResourceName: name,
                OptionsSection: SoftwareConfiguration.Section(id)),
        };
    }
}
