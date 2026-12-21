#if INTOCHAT_OS_AZURE_STORAGE
using Azure.Core;
using Azure.Data.Tables;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Queues;

namespace DigitalBrain.Runtime.Orleans.Azure;

public sealed class CloudStorageAccount
{
    private static readonly string[] ServiceLabels = ["blob", "table", "queue"];
    private readonly string? _connectionString;
    private readonly string? _account;
    private readonly string? _suffix;
    private readonly Lazy<TokenCredential>? _credential;

    private CloudStorageAccount(string connectionString) => _connectionString = connectionString;

    private CloudStorageAccount(string account, string suffix)
    {
        _account = account;
        _suffix = suffix;
        _credential = new Lazy<TokenCredential>(Credential);
    }

    public bool UsesIdentity => _connectionString is null;

    public static CloudStorageAccount? TryParse(string? value, out TopologyIssue? issue, RuntimeOptions? options = null)
    {
        var key = (options ?? RuntimeOptions.Default).CloudStorageKey;
        issue = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            issue = new TopologyIssue(key, "is required on Topology=cloud (a storage account URI or connection string).");
            return null;
        }

        var trimmed = value.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && !trimmed.Contains(';', StringComparison.Ordinal))
        {
            var parts = uri.Host.Split('.', 3);
            if (uri.Scheme == Uri.UriSchemeHttps && parts.Length == 3 && parts[0].Length > 0
                && ServiceLabels.Contains(parts[1], StringComparer.OrdinalIgnoreCase))
            {
                return new CloudStorageAccount(parts[0], parts[2]);
            }

            issue = new TopologyIssue(key, "must be an https storage account endpoint (https://<account>.blob.<suffix>) or a connection string.");
            return null;
        }

        return ParseConnectionString(trimmed, key, out issue);
    }

    private static CloudStorageAccount? ParseConnectionString(string trimmed, string key, out TopologyIssue? issue)
    {
        issue = null;
        try
        {
            _ = new BlobServiceClient(trimmed);
            _ = new QueueServiceClient(trimmed);
            _ = new TableServiceClient(trimmed);
            return new CloudStorageAccount(trimmed);
        }
        catch (Exception error) when (error is FormatException or ArgumentException or InvalidOperationException)
        {
            issue = new TopologyIssue(key, "is neither a storage account URI nor a valid connection string.");
            return null;
        }
    }

    public static CloudStorageAccount Parse(string? value, RuntimeOptions? options = null)
        => TryParse(value, out var issue, options) ?? throw new InvalidOperationException($"{issue!.Key}: {issue.Message}");

    public BlobServiceClient Blobs() => _connectionString is { } cs ? new BlobServiceClient(cs) : new BlobServiceClient(Endpoint("blob"), _credential!.Value);
    public TableServiceClient Tables() => _connectionString is { } cs ? new TableServiceClient(cs) : new TableServiceClient(Endpoint("table"), _credential!.Value);
    public QueueServiceClient Queues() => _connectionString is { } cs ? new QueueServiceClient(cs) : new QueueServiceClient(Endpoint("queue"), _credential!.Value);

    public override string ToString() => UsesIdentity ? "CloudStorageAccount(identity)" : "CloudStorageAccount(connection string)";

    internal static TokenCredential Credential()
    {
        var clientId = Environment.GetEnvironmentVariable("AZURE_CLIENT_ID");
        return new DefaultAzureCredential(string.IsNullOrWhiteSpace(clientId)
            ? new DefaultAzureCredentialOptions()
            : new DefaultAzureCredentialOptions { ManagedIdentityClientId = clientId.Trim() });
    }

    private Uri Endpoint(string service) => new($"https://{_account}.{service}.{_suffix}/");
}
#endif
