namespace DigitalBrain.Decisions;

/// <summary>
/// Provenance metadata binding an embedding vector or slab to its exact encoder,
/// reader revision, representation schema, dimensionality, and source fields.
/// Mismatched <see cref="ReaderRevision"/>, <see cref="Representation"/>, or <see cref="Dimensions"/>
/// are rejected hard rather than silently compared across incompatible vector spaces.
/// </summary>
public sealed record VectorTag(
    string Encoder,
    int ReaderRevision,
    string Representation,
    int Dimensions,
    string[] Fields)
{
    public VectorTag() : this("deterministic-384", 1, "aligned-384", 384, []) { }

    public bool IsCompatibleWith(VectorTag? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReaderRevision != other.ReaderRevision
            || Dimensions != other.Dimensions
            || !string.Equals(Representation, other.Representation, StringComparison.Ordinal))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(Encoder)
            && !string.IsNullOrWhiteSpace(other.Encoder)
            && !string.Equals(Encoder, other.Encoder, StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }

    public void EnsureCompatible(VectorTag? other)
    {
        if (other is null)
        {
            throw new InvalidOperationException("VectorTag provenance cannot be null when validating slab compatibility.");
        }

        if (ReaderRevision != other.ReaderRevision)
        {
            throw new InvalidOperationException(
                $"VectorTag ReaderRevision mismatch: expected {ReaderRevision}, got {other.ReaderRevision}.");
        }

        if (!string.Equals(Representation, other.Representation, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"VectorTag Representation mismatch: expected '{Representation}', got '{other.Representation}'.");
        }

        if (Dimensions != other.Dimensions)
        {
            throw new InvalidOperationException(
                $"VectorTag Dimensions mismatch: expected {Dimensions}, got {other.Dimensions}.");
        }

        if (!string.IsNullOrWhiteSpace(Encoder)
            && !string.IsNullOrWhiteSpace(other.Encoder)
            && !string.Equals(Encoder, other.Encoder, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"VectorTag Encoder mismatch: expected '{Encoder}', got '{other.Encoder}'.");
        }
    }
}
