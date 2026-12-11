using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Confirmation;
using DigitalBrain.Operations;
using DigitalBrain.Runtime.Orleans.Capabilities;
using IntoChat.OS.Modules.Google.Auth;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Google.Drive;

[GenerateSerializer, Alias("db.google-drive.state")]
internal sealed record DriveState : ConnectionState;

// One Google Drive as storage. Locations are Drive file ids; "root" is My Drive.
// Google documents are exported as plain text; other Google formats are not text.
[DigitalBrain.Neurons.Neuron(DriveScopes.Connector, State = "google-drive")]
internal sealed class DriveNeuron(
    IOperations operations, IConfirmations? confirmations = null, IStorageWriteAuthorizer? authorizer = null)
    : ConnectionNeuron<DriveState>, IStorage, IStorageUpload
{
    internal const string ShortcutType = DriveStorageOperations.ShortcutType;

    private DriveStorageOperations? _storage;
    private DriveWriteOperations? _writes;

    private bool CanWrite => DriveScopes.GrantsWrite(Snapshot.Scopes);

    private DriveStorageOperations StorageOps => _storage ??= new(
        () => Options,
        EnterTrace,
        UseCredentialAsync,
        RequestAsync,
        MarkExpired,
        () => CanWrite);

    private DriveWriteOperations WriteOps => _writes ??= new(
        StorageOps,
        this,
        operations,
        confirmations,
        authorizer,
        () => Context.Id,
        () => Context.Caller,
        () => Context.Time,
        () => Options,
        EnterTrace,
        UseCredentialAsync,
        UseCredentialAsync,
        RequestAsync,
        MarkExpired,
        () => CanWrite);

    protected override async Task<OAuthGrant> AcceptGrantAsync(OAuthGrant grant)
    {
        using var about = await AboutAsync(grant.AccessToken, CancellationToken.None);
        if (!about.IsSuccessStatusCode) { throw new DriveUnavailableException("Google did not verify the Drive account. Reconnect Google Drive."); }
        using var json = JsonDocument.Parse(await about.Content.ReadAsStringAsync());
        var account = json.RootElement.TryGetProperty("user", out var user) && user.TryGetProperty("emailAddress", out var email) ? email.GetString() : null;
        if (string.IsNullOrWhiteSpace(account)) { throw new DriveUnavailableException("Google did not verify the Drive account. Reconnect Google Drive."); }
        await SaveQuietly(Snapshot with { Account = account });
        return grant;
    }

    protected override async Task<ConnectionProbeResult> ProbeAsync(Credential credential, CancellationToken ct)
    {
        using var about = await AboutAsync(credential.Value, ct);
        return about.StatusCode switch
        {
            HttpStatusCode.OK => ConnectionProbeResult.Connected(),
            HttpStatusCode.Unauthorized => ConnectionProbeResult.Expired("The Google Drive access token was refused."),
            var status => ConnectionProbeResult.Failing($"Google answered the Drive check with HTTP {(int)status}."),
        };
    }

    protected override async Task OnDeactivate(DigitalBrain.Neurons.DeactivationCause cause, CancellationToken cancellationToken)
    {
        if (_writes is { } writes) { await writes.DisposeAsync(); }
        await base.OnDeactivate(cause, cancellationToken);
    }

    Task<StorageDescriptor> IStorage.Describe(CancellationToken ct) => StorageOps.DescribeAsync(ct);
    Task<IReadOnlyList<Item>> IStorage.Roots(CancellationToken ct) => StorageOps.RootsAsync(ct);
    Task<Page<Item>> IStorage.List(ItemId folder, ListQuery query, CancellationToken ct) => StorageOps.ListAsync(folder, query, ct);
    Task<Item> IStorage.Stat(ItemId id, CancellationToken ct) => StorageOps.StatAsync(id, ct);
    Task<Content> IStorage.Read(ItemId id, ByteRange? range, CancellationToken ct) => StorageOps.ReadAsync(id, range, ct);
    Task<Page<Item>> IStorage.Search(SearchQuery query, CancellationToken ct) => StorageOps.SearchAsync(query, ct);
    Task<IReadOnlyList<Item>> IStorage.Ancestors(ItemId id, CancellationToken ct) => StorageOps.AncestorsAsync(id, ct);
    Task<StorageReadStream> IStorage.OpenRead(ItemId item, ByteRange? range, CancellationToken ct) => StorageOps.OpenReadAsync(item, range, ct);

    Task<OperationId> IStorage.Write(WritePlan plan, CancellationToken ct) => WriteOps.WriteAsync(plan, ct);
    Task<StorageWriteStream> IStorage.OpenWrite(WritePlan plan, CancellationToken ct) => WriteOps.OpenWriteAsync(plan, ct);

    public Task<string> BeginUpload(WritePlan plan, CancellationToken ct = default) => WriteOps.BeginUploadAsync(plan, ct);
    public Task AppendUpload(string upload, long offset, byte[] bytes, CancellationToken ct = default) => WriteOps.AppendUploadAsync(upload, offset, bytes, ct);
    public Task<ItemId> CommitUpload(string upload, long length, CancellationToken ct = default) => WriteOps.CommitUploadAsync(upload, length, ct);
    public Task AbortUpload(string upload, CancellationToken ct = default) => WriteOps.AbortUploadAsync(upload, ct);

    private Task<HttpResponseMessage> AboutAsync(string accessToken, CancellationToken ct) =>
        RequestAsync(new Uri(Options.Endpoint, "about?fields=user(emailAddress)"), GoogleDriveOperations.About, accessToken, ct);

    private async Task<HttpResponseMessage> RequestAsync(Uri uri, string operation, string accessToken, CancellationToken ct, RangeHeaderValue? range = null,
        HttpMethod? method = null, HttpContent? content = null)
    {
        using var trace = EnterTrace();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        using var client = ServiceProvider.GetRequiredService<IHttpClientFactory>().CreateClient(GoogleHttp.ClientName);
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, uri) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.Range = range;
        request.SetExternalCall(new(operation, Funding.OwnConnection, new(Neuron: FullKey), Guid.NewGuid().ToString("N")));
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token);
    }

    private IDisposable? EnterTrace()
    {
        var caller = Context.Caller ?? throw new UnauthorizedAccessException("The Drive connection is called only with a stamped caller.");
        if (caller.Brain.Value != Key.Brain)
        { throw new UnauthorizedAccessException("The Drive connection belongs to another brain."); }
        if (TraceContext.Current is not null) { return null; }
        var payer = caller.For?.Account ?? throw new UnauthorizedAccessException("Drive calls outside a trace are paid by a person.");
        return TraceContext.Enter(TraceContext.Begin(payer, Key.Brain, TraceContext.OriginOf(Key.Brain, FullKey)));
    }

    private DriveModuleOptions Options => ServiceProvider.GetRequiredService<DriveModuleOptions>();
}
