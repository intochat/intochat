using IntoChat.OS.Capabilities.Compute;
using IntoChat.OS.Capabilities.Connections.Connectors;
using IntoChat.OS.Modules;
using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Modules.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Google.Auth;

[IntoChat.OS.Modules.Module(ModuleName)]
public sealed class GoogleAuthModule : IntoChat.OS.Modules.Module
{
    public const string ModuleName = "google-auth";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [Setting.Of<GoogleAuthModuleOptions>(ModuleConfiguration.ModuleOptionsSection(ModuleName))],
        Secrets: [Secret.Named("client-id"), Secret.Named("client-secret")]);

    public static IntegrationSchema Integration { get; } = IntegrationSchema.For(GoogleAuth.Integration, "Google OAuth")
        .RequiresSecret("ClientId")
        .RequiresSecret("ClientSecret");

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ModulePriceLists.AddModulePriceList<GooglePriceList>(services, ModuleName, [
            new ExternalOperationDescriptor(GoogleAuthOperations.CodeExchange, GoogleAuth.Integration, "request"),
            new ExternalOperationDescriptor(GoogleAuthOperations.Refresh, GoogleAuth.Integration, "request"),
        ]);
        services.TryAddSingleton<GoogleAuthRegistration>();
        services.AddMeteredHttpClient(GoogleHttp.ClientName).ConfigureHttpClient(static client => client.Timeout = Timeout.InfiniteTimeSpan);
    }
}

public sealed record GoogleAuthModuleOptions : IModuleOptions
{
    public void Validate() { }
}
