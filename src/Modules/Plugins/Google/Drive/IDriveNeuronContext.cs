using System.Net.Http.Headers;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Storage;

namespace IntoChat.OS.Modules.Google.Drive;

internal interface IDriveNeuronContext
{
    DriveModuleOptions Options { get; }
    bool CanWrite { get; }
    NeuronId NeuronId { get; }
    Caller? CurrentCaller { get; }
    TimeProvider Time { get; }
    IStorage StorageView { get; }
    IDisposable? EnterTrace();
    Task<T> UseCredentialAsync<T>(Func<Credential, CancellationToken, Task<T>> action, CancellationToken ct);
    Task<HttpResponseMessage> RequestAsync(Uri uri, string operation, string accessToken, CancellationToken ct, RangeHeaderValue? range = null, HttpMethod? method = null, HttpContent? content = null);
    Task MarkExpiredAsync(string reason);
}
