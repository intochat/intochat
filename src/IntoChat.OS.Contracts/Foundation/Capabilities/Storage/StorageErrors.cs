using System.Diagnostics.CodeAnalysis;

namespace DigitalBrain.Capabilities.Storage;


[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Every error carries a code.")]
public abstract class StorageException : Exception
{
    protected StorageException(string code, ItemId? item, Exception? innerException)
        : base(item is { } id ? $"storage {code}: {id.Value}" : $"storage {code}", innerException)
    {
        Code = code;
        Item = item;
    }

    public string Code { get; }

    public ItemId? Item { get; }
}

[SuppressMessage("Naming", "CA1710:Identifiers should have correct suffix", Justification = "Contract vocabulary.")]
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Every error carries a code.")]
public sealed class NotFound(ItemId? item, Exception? innerException = null) : StorageException("not-found", item, innerException);

[SuppressMessage("Naming", "CA1710:Identifiers should have correct suffix", Justification = "Contract vocabulary.")]
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Every error carries a code.")]
public sealed class Conflict(ItemId? item, Exception? innerException = null) : StorageException("conflict", item, innerException);

[SuppressMessage("Naming", "CA1710:Identifiers should have correct suffix", Justification = "Contract vocabulary.")]
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Every error carries a code.")]
public sealed class Denied(ItemId? item, Exception? innerException = null) : StorageException("denied", item, innerException);

[SuppressMessage("Naming", "CA1710:Identifiers should have correct suffix", Justification = "Contract vocabulary.")]
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Every error carries a code.")]
public sealed class QuotaExceeded(ItemId? item, Exception? innerException = null) : StorageException("quota-exceeded", item, innerException);

[SuppressMessage("Naming", "CA1710:Identifiers should have correct suffix", Justification = "Contract vocabulary.")]
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Every error carries a code.")]
public sealed class Unavailable(ItemId? item, Exception? innerException = null) : StorageException("unavailable", item, innerException);

[SuppressMessage("Naming", "CA1710:Identifiers should have correct suffix", Justification = "Contract vocabulary.")]
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Every error carries a code.")]
public sealed class NeedsAuth(ItemId? item, Exception? innerException = null) : StorageException("needs-auth", item, innerException);

[SuppressMessage("Naming", "CA1710:Identifiers should have correct suffix", Justification = "Contract vocabulary.")]
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Every error carries a code.")]
public sealed class Unsupported(ItemId? item, Exception? innerException = null) : StorageException("unsupported", item, innerException);
