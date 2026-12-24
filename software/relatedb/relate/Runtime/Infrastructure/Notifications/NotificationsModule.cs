using IntoChat.Modules.Configuration;
using IntoChat.Modules.Options;
using IntoChat.State;
using IntoChat.Sdk;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.Notifications;

public static class NotificationsHosting
{
    public const string ManifestName = "notifications";

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        IntoChat.Invocation.RuntimeProtocol.Register(InfrastructureJsonContext.Default);
        _ = services.AddOptions<NotificationsOptions>()
            .BindConfiguration(ModuleConfiguration.ModuleOptionsSection(ManifestName))
            .Validate(static options => options.MaxItems > 0, "Notifications MaxItems must be positive.")
            .ValidateOnStart();
    }
}

public sealed class NotificationsOptions : IModuleOptions
{
    public int MaxItems { get; set; } = 200;

    public void Validate()
    {
        if (MaxItems <= 0) { throw new ArgumentOutOfRangeException(nameof(MaxItems), MaxItems, "MaxItems must be positive."); }
    }
}

[GenerateSerializer, Alias("notifications.record")]
internal sealed record StoredNotification
{
    [Id(0)] public NotificationItem Item { get; init; } = null!;
    [Id(1)] public string? DedupeKey { get; init; }
}

[GenerateSerializer, Alias("notifications.inbox-state"), ExportableState]
internal sealed record NotificationsState
{
    [Id(0)] public StoredNotification[] Items { get; init; } = [];
}
