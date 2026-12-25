#if INTOCHAT_OS_AZURE_STORAGE
using Azure.Identity;
using Azure.Storage.Blobs;
using IntoChat.Host.Configuration;
using IntoChat.Sdk.Orleans;
using Microsoft.Extensions.Configuration;
using Orleans.Hosting;

namespace IntoChat.Runtime.Hosting;

public sealed class AzureStorageOrleansStorageProvider : IOrleansStorageProvider
{
    public string Name => "azure-storage";
    public int Priority => 200;

    public bool CanConfigure(IConfiguration configuration)
        => !string.IsNullOrWhiteSpace(ResolveBlobEndpointOrConnectionString(configuration));

    public void Configure(ISiloBuilder silo, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(silo);
        ArgumentNullException.ThrowIfNull(configuration);

        var blobTarget = ResolveBlobEndpointOrConnectionString(configuration)!;
        var container = configuration["IntoChatOS:Software:microsoft:orleans:GrainStateContainer"]
            ?? "os-state";

        BlobServiceClient CreateBlobClient() =>
            Uri.TryCreate(blobTarget, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
                ? new BlobServiceClient(uri, new DefaultAzureCredential())
                : new BlobServiceClient(blobTarget);

        void ConfigureBlob(global::Orleans.Configuration.AzureBlobStorageOptions opts)
        {
            opts.ContainerName = container;
            opts.BlobServiceClient = CreateBlobClient();
        }

        _ = silo.Services
            .AddAzureBlobGrainStorageAsDefault(ConfigureBlob)
            .AddAzureBlobGrainStorage(BrainStorage.Store, ConfigureBlob)
            .AddAzureBlobGrainStorage("brain-state", ConfigureBlob)
            .AddAzureBlobGrainStorage(IntoChatOSNames.ClusterGrainStorage, ConfigureBlob)
            .AddAzureBlobGrainStorage(IntoChatOSNames.PlatformGrainStorage, ConfigureBlob);
    }

    private static string? ResolveBlobEndpointOrConnectionString(IConfiguration configuration)
        => configuration["IntoChatOS:Cloud:Storage:BlobEndpoint"]
            ?? configuration["IntoChatOS:Cloud:Storage"]
            ?? configuration.GetConnectionString("os-state");
}
#endif
