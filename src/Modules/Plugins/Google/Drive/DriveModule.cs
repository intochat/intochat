using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;
using IntoChat.OS.Modules.Google.Auth;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Google.Drive;

[DigitalBrain.Modules.Module(ModuleName)]
public sealed class DriveModule : DigitalBrain.Modules.Module
{
    public const string ModuleName = DriveScopes.Connector;

    public static ModuleManifest Manifest { get; } = new(
        Provides: [DigitalBrain.Capabilities.Capability.Storage.V1],
        Requires: [],
        Needs: [],
        Settings: [Setting.Of<DriveModuleOptions>(ModuleConfiguration.ModuleOptionsSection(ModuleName))],
        Secrets: []);

    public static ConnectorDefinition Connector { get; } = new(DriveScopes.Connector, "Google Drive", [GoogleAuth.Integration], [GoogleAuth.Integration])
    {
        Neurons = [typeof(IStorage)],
        OAuthMethods = [GoogleAuth.OAuth(GoogleAuth.Integration, [DriveScopes.Read])],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ModulePriceLists.AddModulePriceList<GooglePriceList>(services, ModuleName, [
            new ExternalOperationDescriptor(GoogleDriveOperations.About, GoogleAuth.Integration, "request"),
            new ExternalOperationDescriptor(GoogleDriveOperations.List, GoogleAuth.Integration, "request"),
            new ExternalOperationDescriptor(GoogleDriveOperations.Metadata, GoogleAuth.Integration, "request"),
            new ExternalOperationDescriptor(GoogleDriveOperations.Media, GoogleAuth.Integration, "request"),
            new ExternalOperationDescriptor(GoogleDriveOperations.Export, GoogleAuth.Integration, "request"),
            new ExternalOperationDescriptor(GoogleDriveOperations.Create, GoogleAuth.Integration, "request"),
            new ExternalOperationDescriptor(GoogleDriveOperations.Update, GoogleAuth.Integration, "request"),
            new ExternalOperationDescriptor(GoogleDriveOperations.Copy, GoogleAuth.Integration, "request"),
            new ExternalOperationDescriptor(GoogleDriveOperations.Delete, GoogleAuth.Integration, "request"),
        ]);
        services.TryAddSingleton(configuration.GetModuleOptions<DriveModuleOptions>(ModuleName));
        GoogleAuth.Require(services, ModuleName);
    }
}

internal static class GoogleDriveOperations
{
    public const string About = "google.drive.about.get";
    public const string List = "google.drive.files.list";
    public const string Metadata = "google.drive.files.get.metadata";
    public const string Media = "google.drive.files.get.media";
    public const string Export = "google.drive.files.export";
    public const string Create = "google.drive.files.create";
    public const string Update = "google.drive.files.update";
    public const string Copy = "google.drive.files.copy";
    public const string Delete = "google.drive.files.delete";
}

internal static class DriveScopes
{
    internal const string Connector = "google-drive";
    internal const string Read = "https://www.googleapis.com/auth/drive.readonly";
    internal const string Write = "https://www.googleapis.com/auth/drive";
    internal const string Files = "https://www.googleapis.com/auth/drive.file";

    internal static bool GrantsWrite(string? scopes)
        => (scopes ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(static scope => scope is Write or Files);
}

[GenerateSerializer, Alias("db.google-drive.unavailable")]
internal sealed class DriveUnavailableException(string message) : InvalidOperationException(message);
