using DigitalBrain.Access;

namespace DigitalBrain.Capabilities.Secrets;

public sealed record SecretEntry(string Name, string Label, string Value)
{
    public override string ToString() => string.IsNullOrEmpty(Label) ? Name : $"{Name} ({Label})";
}

[Internal]
public interface ISecretStoreBackend
{
    ValueTask<SecretEntry?> GetAsync(string owner, string name, CancellationToken cancellationToken = default);

    ValueTask SetAsync(string owner, string name, string label, string value, CancellationToken cancellationToken = default);

    ValueTask<bool> RemoveAsync(string owner, string name, CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<string>> ListValuesAsync(string owner, CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<SecretEntry>> ListEntriesAsync(string owner, CancellationToken cancellationToken = default);
}
