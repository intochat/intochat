using IntoChat.Operations;

namespace IntoChat.Kernel.Composition.Kernel;

internal sealed class HostInstanceLifetime : IOperationDriverLifetime
{
    private readonly string _bootId = Guid.NewGuid().ToString("N");

    public string? Capture() => _bootId;

    public bool? HasEnded(string token)
        => string.IsNullOrWhiteSpace(token) ? null : !string.Equals(token, _bootId, StringComparison.Ordinal);
}
