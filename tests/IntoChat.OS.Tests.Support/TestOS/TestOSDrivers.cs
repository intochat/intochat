using DigitalBrain.Capabilities.Storage;
using DigitalBrain.UI;
using DigitalBrain.Units;
using Xunit;

namespace DigitalBrain.Testing
{
    public static class NeuronRuntimeKinds
    {
        public static TheoryData<NeuronRuntimeKind> Both => new() { NeuronRuntimeKind.TestOS };

        public static TheoryData<NeuronRuntimeKind> All => Both;
    }

    public interface IAppSessionDriver : IAsyncDisposable
    {
        Task<PublishedView> OpenAsync(string input = "{}", CancellationToken ct = default);
        Task<PublishedView> ReadViewAsync(CancellationToken ct = default);
        Task<PublishedView> ClickAsync(string key, CancellationToken ct = default);
        Task<PublishedView> TypeAsync(string key, string text, CancellationToken ct = default);
        Task<PublishedView> SendAsync<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal;
        Task WaitForIdleAsync(CancellationToken ct = default);
    }

    public sealed record PresentedView(PublishedView? Published, View? View = null)
    {
        public PresentedView(string name, View? view) : this((PublishedView?)null, view)
        {
            _ = name;
        }

        public static PresentedView From(PublishedView? published) => new(published);
        public static PresentedView From(View? view) => new((PublishedView?)null, view);
    }
}

namespace DigitalBrain.Testing.Views
{
    public sealed record ViewFixture(string AppId, string Scenario, View? Side, View? Main);

    public sealed class ViewFixtureMismatchException(string message) : Exception(message);

    public static class ViewFixtures
    {
        public static ViewFixture From(string appId, string scenario, View? side = null, View? main = null)
            => new(appId, scenario, side, main);
    }
}

namespace DigitalBrain.Testing.Conformance.Storage
{
    public sealed record StorageSubject(IStorage Storage, ItemId Root, Func<ValueTask>? Cleanup = null)
    {
        public StorageSubject(IStorage storage, string root = "/") : this(storage, new ItemId(root)) { }
        public StorageSubject(IStorage storage, InMemoryOperations operations, IReadOnlyList<object> disposables)
            : this(storage, new ItemId("/"))
        {
            _ = operations;
            _ = disposables;
        }
    }

    public abstract class StorageConformance<TStorage> : ConformanceHarness<StorageSubject>
    {
        protected abstract Task<StorageSubject> Connect(StorageSeed seed, CancellationToken ct);

        protected virtual ItemId MissingId() => new("missing-item-id");

        protected sealed override Task<StorageSubject> ConnectSubject(CancellationToken ct)
            => Connect(StorageSeed.Canonical, ct);
    }
}
