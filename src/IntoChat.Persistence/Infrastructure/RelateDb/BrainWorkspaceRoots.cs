using IntoChat.Capabilities.Storage.Confinement;
using IntoChat.Host.Primitives;

namespace IntoChat.Modules.RelateDb;

internal sealed class BrainWorkspaceRoots(string home, string temp)
{
    public string For(BrainId brain) => Path.Combine(PathConfinement.Normalize(home), "brains", Segment(brain), "workspace");

    public string Legacy(BrainId brain) => Path.Combine(PathConfinement.Normalize(temp), "intochat-vfs", Segment(brain));

    public string Sandbox(BrainId brain, string key) => Path.Combine(PathConfinement.Normalize(home), "brains", Segment(brain), "sandbox", key);

    public string Relate(BrainId brain) => Path.Combine(PathConfinement.Normalize(home), "brains", Segment(brain), "relate.rl");

    private static string Segment(BrainId brain)
    {
        var value = brain.Value;
        if (string.IsNullOrWhiteSpace(value) || value.Contains(':', StringComparison.Ordinal)
            || !SafeRelativePath.TryParse(value, out var safe) || safe.Value.Contains('/') || safe.Value != value)
        {
            throw new ArgumentException("The brain id is not a folder name.", nameof(brain));
        }

        return value;
    }
}
