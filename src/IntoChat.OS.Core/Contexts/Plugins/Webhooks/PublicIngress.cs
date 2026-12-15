using DigitalBrain.Runtime.Http.Webhooks;

namespace IntoChat.OS.Host.Webhooks;

// The one IPublicIngress of a kernel: PublicBaseUrl from configuration, or the URL a quick tunnel announced. Changed fires on
// every change, so connections register their hooks again. A tunnel starts only once a connection demands a public URL, so a
// kernel without webhook connections runs no tunnel and opens no listener.
public sealed class PublicIngress : IPublicIngress
{
    private readonly Lock _gate = new();
    private readonly TaskCompletionSource _demanded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Uri? _baseUrl;

    // Completes on the first Demand.
    public Task Demanded => _demanded.Task;

    // A connection wants hooks: start the tunnel if this kernel runs one. BaseUrl and Changed tell it when there is a URL.
    public void Demand() => _demanded.TrySetResult();

    public PublicIngress(Uri? configured = null) => _baseUrl = configured;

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

    // An origin: absolute https (http only for loopback in development) with no userinfo, path, query or fragment; null
    // otherwise. Hooks live at the origin root (WebhookRoutes.UrlFor).
    public static Uri? Parse(string? text)
        => Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var url)
            && (url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback))
            && url.UserInfo.Length == 0 && url.AbsolutePath == "/" && url.Query.Length == 0 && url.Fragment.Length == 0
                ? url
                : null;
}
