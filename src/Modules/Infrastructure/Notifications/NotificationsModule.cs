using System.Reflection;
using IntoChat.OS.Modules;
using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Modules.Options;
using IntoChat.OS.Host.Http.Surface;
using IntoChat.OS.State;
using IntoChat.Sdk;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Notifications;

[Module(ManifestName)]
public sealed class NotificationsModule : IntoChat.OS.Modules.Module, IHttpModule
{
    internal const string ManifestName = "notifications";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [Setting.Of<NotificationsOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Secrets: []);

    public static Assembly? Contracts => typeof(INotificationsInbox).Assembly;

    public void Configure(IEndpointRouteBuilder endpoints) => NotificationsEndpoints.Map(endpoints);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        IntoChat.OS.Invocation.RuntimeProtocol.Register(InfrastructureJsonContext.Default);
        services.AddOptions<NotificationsOptions>()
            .Validate(static options => options.MaxItems > 0, "Notifications MaxItems must be positive.")
            .ValidateOnStart();
    }
}

public sealed class NotificationsOptions : IModuleOptions
{
    [Setting]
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
