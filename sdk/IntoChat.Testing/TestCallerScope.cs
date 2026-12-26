using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Testing;

public sealed class TestCallerScope : ICallerAmbient
{
    private static readonly AsyncLocal<Caller?> CurrentLocal = new();

    public static TestCallerScope Instance { get; } = new();

    public Caller? Current => CurrentLocal.Value;

    public IDisposable Enter(Caller? caller)
    {
        var previous = CurrentLocal.Value;
        CurrentLocal.Value = caller;
        return new Scope(previous);
    }

    public static IDisposable EnterPerson(string handle, string brainId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(handle);
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        var caller = Caller.OfPerson(new BrainId(brainId), handle);
        return Instance.Enter(caller);
    }

    private sealed class Scope(Caller? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) { return; }
            _disposed = true;
            CurrentLocal.Value = previous;
        }
    }
}

public sealed class FakeCallerContext(BrainId defaultBrain, string defaultHandle = "test-user")
{
    public Caller Current => TestCallerScope.Instance.Current ?? Caller.OfPerson(defaultBrain, defaultHandle);

    public BrainId Brain => Current.Brain;
}
