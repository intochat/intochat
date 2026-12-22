using System.Collections;

namespace DigitalBrain.UI;

public readonly record struct EquatableList<T>(IReadOnlyList<T> Items) : IReadOnlyList<T>
{
    public T this[int index] => Items[index];
    public int Count => Items.Count;

    public IEnumerator<T> GetEnumerator() => Items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => Items.GetEnumerator();

    public bool Equals(EquatableList<T> other) => SequenceHash.Equal(Items, other.Items);
    public override int GetHashCode() => Items is null ? 0 : SequenceHash.Of(Items);

    public static implicit operator EquatableList<T>(T[] items)
    {
        return new(items);
    }

    public static implicit operator EquatableList<T>(List<T> items)
    {
        return new(items);
    }
}
