using System.Collections.Concurrent;
using System.Reflection;
using DigitalBrain.Modules;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DigitalBrain.Testing;

public abstract class BothRuntimesFixture : IAsyncLifetime
{
    private readonly ConcurrentDictionary<NeuronRuntimeKind, Lazy<Task<INeuronRuntime>>> _shared = new();

    protected abstract IReadOnlyList<Type> Modules { get; }

    public virtual BrainId Brain { get; } = new("facts");

    protected virtual void ConfigureSilo(IServiceCollection services) { }

    protected virtual void ConfigureTestOS(IServiceCollection services) { }

    protected virtual IReadOnlyDictionary<string, string?> SiloConfiguration { get; } = new Dictionary<string, string?>();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public Task<INeuronRuntime> Runtime(NeuronRuntimeKind kind)
        => _shared.GetOrAdd(kind, value => new Lazy<Task<INeuronRuntime>>(() => Start(value, CancellationToken.None))).Value;

    public async Task<AppSession<TScreen>> Open<TScreen>(NeuronRuntimeKind kind, string? key = null, CancellationToken ct = default)
        where TScreen : class
    {
        var runtime = await Runtime(kind).ConfigureAwait(false);
        return await AppSession.OpenAsync<TScreen>(runtime, key, ct).ConfigureAwait(false);
    }

    [Module("both-runtimes-core")]
    private sealed class CoreModule : DigitalBrain.Modules.Module
    {
        public static ModuleManifest Manifest { get; } = new([], [], [], [], []);
    }

    public async Task<INeuronRuntime> Start(NeuronRuntimeKind kind, CancellationToken ct, string? home = null, Action<IServiceCollection>? siloServices = null)
    {
        var modules = Modules.Count == 0 ? [typeof(CoreModule)] : Modules;
        return kind switch
        {
            NeuronRuntimeKind.TestOS => TestOSRuntime.Start(Brain, modules, ConfigureTestOS),
            NeuronRuntimeKind.Silo => await SiloRuntime.Start(Brain, modules, services => { ConfigureSilo(services); siloServices?.Invoke(services); },
                SiloConfiguration, home, ct).ConfigureAwait(false),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            foreach (var runtime in _shared.Values.Where(lazy => lazy.IsValueCreated).Select(lazy => lazy.Value))
            {
                if (runtime.IsCompletedSuccessfully) { await runtime.Result.DisposeAsync().ConfigureAwait(false); }
            }
        }
        finally
        {
            await DisposeCoreAsync().ConfigureAwait(false);
            GC.SuppressFinalize(this);
        }
    }

    protected virtual ValueTask DisposeCoreAsync() => ValueTask.CompletedTask;

    internal static string AliasOf(Type signal) => signal.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias ?? signal.FullName!;
}
