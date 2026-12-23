using IntoChat.Capabilities.Storage.Confinement;
using IntoChat.Host;
using IntoChat.Neurons;

namespace IntoChat.Modules.Infrastructure.HostEdge;

[GenerateSerializer, Alias("host.access-state")]
internal sealed record HostAccessState
{
    [Id(0)] public string[] Roots { get; set; } = [];
}

[Neuron("host.access", State = "host.access")]
internal sealed class HostAccessNeuron : Neuron<HostAccessState>, IHostAccess
{
    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public Task<string[]> Roots() => Task.FromResult(State.Roots);

    public async Task AllowRoot(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = PathConfinement.Normalize(path);
        if (!Directory.Exists(full))
        {
            throw new DirectoryNotFoundException($"'{full}' is not a folder on this machine.");
        }

        if (State.Roots.Contains(full, PathComparer))
        {
            return;
        }

        await Save(State with { Roots = [.. State.Roots, full] }, []).ConfigureAwait(true);
    }

    public async Task RevokeRoot(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = PathConfinement.Normalize(path);
        var remaining = State.Roots.Where(r => !PathComparer.Equals(r, full)).ToArray();
        if (remaining.Length == State.Roots.Length)
        {
            return;
        }

        await Save(State with { Roots = remaining }, []).ConfigureAwait(true);
    }
}
