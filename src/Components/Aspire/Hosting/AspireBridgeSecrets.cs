using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Aspire.Hosting;

// Secret values this AppHost itself holds (every presence token it can reach). AspireBridgeServer replaces each literal value
// with [redacted] in every line it writes to the socket, on top of AspireRedaction's patterns, so a secret printed in any shape
// is masked. One instance per AppHost, found through Of(services): a value is added directly, or a source (config, a file, the
// environment) is read when the bridge starts and again for each kernel that connects.
internal sealed class AspireBridgeSecrets
{
    // Shorter values would mask ordinary words; every secret added here is a 256-bit token.
    private const int MinLength = 16;

    private readonly Lock _gate = new();
    private string[] _values = [];
    private Func<IEnumerable<string>>[] _sources = [];

    public static AspireBridgeSecrets Of(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.FirstOrDefault(static d => d.ServiceType == typeof(AspireBridgeSecrets) && d.ImplementationInstance is AspireBridgeSecrets)
            ?.ImplementationInstance is AspireBridgeSecrets existing)
        {
            return existing;
        }
        var secrets = new AspireBridgeSecrets();
        services.AddSingleton(secrets);
        return secrets;
    }

    public void Add(string? secret)
    {
        if (string.IsNullOrEmpty(secret) || secret.Length < MinLength) { return; }
        lock (_gate)
        {
            if (!_values.Contains(secret, StringComparer.Ordinal)) { _values = [.. _values, secret]; }
        }
    }

    public void AddSource(Func<IEnumerable<string>> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        lock (_gate) { _sources = [.. _sources, source]; }
    }

    // Reads every source again; a source that cannot be read throws, and the bridge then sends nothing.
    public void Resolve()
    {
        foreach (var source in _sources)
        {
            foreach (var value in source())
            {
                Add(value);
            }
        }
    }

    public string Mask(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (var secret in _values)
        {
            text = text.Replace(secret, AspireRedaction.Redacted, StringComparison.Ordinal);
        }
        return text;
    }
}
