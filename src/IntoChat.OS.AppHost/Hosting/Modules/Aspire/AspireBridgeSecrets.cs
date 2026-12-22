using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Aspire.Hosting;

internal sealed class AspireBridgeSecrets
{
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
        _ = services.AddSingleton(secrets);
        return secrets;
    }

    public void Add(string? secret)
    {
        if (string.IsNullOrEmpty(secret) || secret.Length < MinLength)
        {
            return;
        }

        lock (_gate)
        {
            if (!_values.Contains(secret, StringComparer.Ordinal))
            {
                _values = [.. _values, secret];
            }
        }
    }

    public void AddSource(Func<IEnumerable<string>> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        lock (_gate)
        {
            _sources = [.. _sources, source];
        }
    }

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
