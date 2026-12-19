using System.Collections.Concurrent;

namespace DigitalBrain.Units;

public sealed class LiveBindings
{
    private readonly ConcurrentDictionary<(BrainId Brain, string SourceKey), string> _current = new();

    public void Set(BrainId brain, BuildRef build)
    {
        _current[(brain, build.SourceKey)] = build.Hash;
    }

    public void Retire(BrainId brain, string sourceKey)
    {
        _current[(brain, sourceKey)] = string.Empty;
    }

    public bool IsCurrent(BrainId brain, BuildRef build)
    {
        if (!_current.TryGetValue((brain, build.SourceKey), out var currentHash))
        {
            return true;
        }
        return !string.IsNullOrEmpty(currentHash) && string.Equals(currentHash, build.Hash, StringComparison.Ordinal);
    }

    public bool TryGet(BrainId brain, string sourceKey, out string hash)
    {
        if (_current.TryGetValue((brain, sourceKey), out var found) && !string.IsNullOrEmpty(found))
        {
            hash = found;
            return true;
        }
        hash = string.Empty;
        return false;
    }
}
