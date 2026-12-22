using System.Diagnostics.CodeAnalysis;

namespace DigitalBrain.Capabilities.Http;

[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Contract errors carry the host only.")]
public sealed class HostNotAllowedException : Exception
{
    public HostNotAllowedException(string host)
        : this(host, null)
    {
    }

    public HostNotAllowedException(string host, string? scheme)
        : base($"http host-not-allowed: {(scheme is null ? host : scheme + "://" + host)}")
    {
        Host = host;
    }

    public string Host { get; }
}
