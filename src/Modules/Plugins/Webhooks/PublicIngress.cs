using DigitalBrain.Runtime.Http.Webhooks;

namespace IntoChat.OS.Host.Webhooks;

public sealed class PublicIngress(Uri? configured = null) : IPublicIngress
{
    private readonly Lock _gate = new();
    private readonly TaskCompletionSource _demanded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Uri? _baseUrl = configured;

    public Task Demanded => _demanded.Task;

    public void Demand() => _demanded.TrySetResult();

    public Uri? BaseUrl { get { lock (_gate) { return _baseUrl; } } }

    public event Action<Uri?>? Changed;

    public void Publish(Uri? baseUrl)
    {
        lock (_gate)
        {
            if (Equals(_baseUrl, baseUrl)) { return; }
            _baseUrl = baseUrl;
        }
        Changed?.Invoke(baseUrl);
    }

    public static Uri? Parse(string? text)
        => Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var url)
            && (url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback))
            && url.UserInfo.Length == 0 && url.AbsolutePath == "/" && url.Query.Length == 0 && url.Fragment.Length == 0
                ? url
                : null;
}
