namespace IntoChat.Access;

/// <summary>
/// Portable SDK abstraction for reading the ambient caller identity without depending on OS internals.
/// </summary>
public interface ICallerContext
{
    Caller Current { get; }

    BrainId Brain => Current.Brain;
}
