using IntoChat.Sdk.Identity.Access;
using Microsoft.Software.Orleans.Kernel;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Tests.Unit.Kernel;

public sealed class OsKernelInstancesInFacts
{
    private static readonly DateTimeOffset FixedCreated = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task UnfilteredInstancesInRunsBoundedParallelAndPreservesDeterministicOrder()
    {
        const string brain = "alice";
        const int typeCount = OsKernel.MaxDirectoryReadConcurrency * 2 + 4;
        var types = Enumerable.Range(0, typeCount).Select(i => $"neuron.type.{i:D2}").ToArray();
        var expected = new List<BrainInstance>(typeCount * 2);
        var entriesByType = new Dictionary<string, BrainInstance[]>(StringComparer.Ordinal);
        foreach (var type in types)
        {
            var instances = new[]
            {
                new BrainInstance(type, $"{brain}/{type}/a", FixedCreated, "alice"),
                new BrainInstance(type, $"{brain}/{type}/b", FixedCreated.AddSeconds(1), "alice"),
            };
            entriesByType[type] = instances;
            expected.AddRange(instances);
        }

        var waveReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = 0;
        var peak = 0;

        var factory = new FakeGrainFactory(
            listTypes: _ => Task.FromResult(types),
            listDirectory: async key =>
            {
                var current = Interlocked.Increment(ref active);
                UpdateMax(ref peak, current);
                if (current >= OsKernel.MaxDirectoryReadConcurrency)
                {
                    waveReached.TrySetResult();
                }

                try
                {
                    await waveReached.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    var typeName = key[(brain.Length + 1)..];
                    var ordinal = int.Parse(typeName[^2..], System.Globalization.CultureInfo.InvariantCulture);
                    // Make earlier types finish later than later types to prove deterministic ordering.
                    if (ordinal % 2 == 0)
                    {
                        await Task.Delay(10);
                    }

                    return entriesByType[typeName];
                }
                finally
                {
                    Interlocked.Decrement(ref active);
                }
            });

        var kernel = new OsKernel(factory);
        var actual = new List<BrainInstance>();
        await foreach (var item in kernel.InstancesIn(brain, null, TestContext.Current.CancellationToken))
        {
            actual.Add(item);
        }

        Assert.Equal(expected, actual);
        Assert.Equal(OsKernel.MaxDirectoryReadConcurrency, peak);
        Assert.Equal(1, factory.InstanceTypesListCalls);
        Assert.Equal(typeCount, factory.InstanceDirectoryListCalls);
    }

    [Fact]
    public async Task FilteredInstancesInQueriesOnlySpecifiedTypeWithoutListingTypes()
    {
        const string brain = "alice";
        const string targetType = "neuron.chat";
        var expected = new[]
        {
            new BrainInstance(targetType, $"{brain}/{targetType}/room-1", FixedCreated, "alice"),
        };

        var requestedKeys = new List<string>();
        var factory = new FakeGrainFactory(
            listTypes: _ => throw new InvalidOperationException("IInstanceTypes.List should not be called when type is specified."),
            listDirectory: key =>
            {
                lock (requestedKeys) { requestedKeys.Add(key); }
                return Task.FromResult(expected);
            });

        var kernel = new OsKernel(factory);
        var actual = new List<BrainInstance>();
        await foreach (var item in kernel.InstancesIn(brain, targetType, TestContext.Current.CancellationToken))
        {
            actual.Add(item);
        }

        Assert.Equal(expected, actual);
        Assert.Equal(0, factory.InstanceTypesListCalls);
        Assert.Equal([$"{brain}/{targetType}"], requestedKeys);
    }

    [Fact]
    public async Task UnfilteredInstancesInHandlesEmptyAndSingleTypeFastPaths()
    {
        const string brain = "alice";

        var emptyFactory = new FakeGrainFactory(
            listTypes: _ => Task.FromResult(Array.Empty<string>()),
            listDirectory: _ => throw new InvalidOperationException("No directory should be queried when there are no types."));
        var emptyKernel = new OsKernel(emptyFactory);
        var emptyActual = new List<BrainInstance>();
        await foreach (var item in emptyKernel.InstancesIn(brain, null, TestContext.Current.CancellationToken))
        {
            emptyActual.Add(item);
        }

        Assert.Empty(emptyActual);
        Assert.Equal(1, emptyFactory.InstanceTypesListCalls);
        Assert.Equal(0, emptyFactory.InstanceDirectoryListCalls);

        var singleExpected = new[]
        {
            new BrainInstance("neuron.only", $"{brain}/neuron.only/1", FixedCreated, "alice"),
        };
        var singleFactory = new FakeGrainFactory(
            listTypes: _ => Task.FromResult(new[] { "neuron.only" }),
            listDirectory: _ => Task.FromResult(singleExpected));
        var singleKernel = new OsKernel(singleFactory);
        var singleActual = new List<BrainInstance>();
        await foreach (var item in singleKernel.InstancesIn(brain, null, TestContext.Current.CancellationToken))
        {
            singleActual.Add(item);
        }

        Assert.Equal(singleExpected, singleActual);
        Assert.Equal(1, singleFactory.InstanceTypesListCalls);
        Assert.Equal(1, singleFactory.InstanceDirectoryListCalls);
    }

    [Fact]
    public async Task UnfilteredInstancesInPropagatesCancellationAcrossDirectoryReads()
    {
        const string brain = "alice";
        const int typeCount = OsKernel.MaxDirectoryReadConcurrency * 3;
        var types = Enumerable.Range(0, typeCount).Select(i => $"neuron.slow.{i:D2}").ToArray();
        var firstWaveStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var neverCompletes = new TaskCompletionSource<BrainInstance[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var startedCount = 0;

        var factory = new FakeGrainFactory(
            listTypes: _ => Task.FromResult(types),
            listDirectory: _ =>
            {
                if (Interlocked.Increment(ref startedCount) >= 1)
                {
                    firstWaveStarted.TrySetResult();
                }

                return neverCompletes.Task;
            });

        var kernel = new OsKernel(factory);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var enumerationTask = Task.Run(async () =>
        {
            await foreach (var _ in kernel.InstancesIn(brain, null, cts.Token))
            {
            }
        }, TestContext.Current.CancellationToken);

        await firstWaveStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => enumerationTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.True(
            factory.InstanceDirectoryListCalls <= OsKernel.MaxDirectoryReadConcurrency,
            $"Expected at most {OsKernel.MaxDirectoryReadConcurrency} dispatched calls before cancellation, observed {factory.InstanceDirectoryListCalls}.");
    }

    private static void UpdateMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target)))
        {
            if (Interlocked.CompareExchange(ref target, value, current) == current)
            {
                return;
            }
        }
    }

    private sealed class FakeGrainFactory(
        Func<string, Task<string[]>> listTypes,
        Func<string, Task<BrainInstance[]>> listDirectory) : IGrainFactory
    {
        private int _instanceTypesListCalls;
        private int _instanceDirectoryListCalls;

        public int InstanceTypesListCalls => Volatile.Read(ref _instanceTypesListCalls);
        public int InstanceDirectoryListCalls => Volatile.Read(ref _instanceDirectoryListCalls);

        public TGrainInterface GetGrain<TGrainInterface>(string primaryKey, string? grainClassNamePrefix = null)
            where TGrainInterface : IGrainWithStringKey
        {
            if (typeof(TGrainInterface) == typeof(IInstanceTypes))
            {
                return (TGrainInterface)(object)new FakeInstanceTypes(primaryKey, this, listTypes);
            }

            if (typeof(TGrainInterface) == typeof(IInstanceDirectory))
            {
                return (TGrainInterface)(object)new FakeInstanceDirectory(primaryKey, this, listDirectory);
            }

            throw new NotSupportedException($"Unexpected grain interface '{typeof(TGrainInterface).Name}'.");
        }

        internal void RecordTypesList() => Interlocked.Increment(ref _instanceTypesListCalls);
        internal void RecordDirectoryList() => Interlocked.Increment(ref _instanceDirectoryListCalls);

        public TGrainInterface GetGrain<TGrainInterface>(Guid primaryKey, string? grainClassNamePrefix = null) where TGrainInterface : IGrainWithGuidKey => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(long primaryKey, string? grainClassNamePrefix = null) where TGrainInterface : IGrainWithIntegerKey => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(Guid primaryKey, string keyExtension, string? grainClassNamePrefix = null) where TGrainInterface : IGrainWithGuidCompoundKey => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(long primaryKey, string keyExtension, string? grainClassNamePrefix = null) where TGrainInterface : IGrainWithIntegerCompoundKey => throw new NotSupportedException();
        public TGrainObserverInterface CreateObjectReference<TGrainObserverInterface>(IGrainObserver obj) where TGrainObserverInterface : IGrainObserver => throw new NotSupportedException();
        public void DeleteObjectReference<TGrainObserverInterface>(IGrainObserver obj) where TGrainObserverInterface : IGrainObserver => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, Guid grainPrimaryKey) => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, long grainPrimaryKey) => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, string grainPrimaryKey) => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, Guid grainPrimaryKey, string keyExtension) => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, long grainPrimaryKey, string keyExtension) => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(GrainId grainId) where TGrainInterface : IAddressable => throw new NotSupportedException();
        public IAddressable GetGrain(GrainId grainId) => throw new NotSupportedException();
        public IAddressable GetGrain(GrainId grainId, GrainInterfaceType interfaceType) => throw new NotSupportedException();
        public IAddressable GetGrain(Type grainInterfaceType, IdSpan grainPrimaryKey, string? grainClassNamePrefix = null) => throw new NotSupportedException();
        public IAddressable GetGrain(Type grainInterfaceType, IdSpan grainPrimaryKey) => throw new NotSupportedException();
    }

    private sealed class FakeInstanceTypes(
        string key,
        FakeGrainFactory owner,
        Func<string, Task<string[]>> listTypes) : IInstanceTypes
    {
        public Task Add(string type) => throw new NotSupportedException();

        public Task<string[]> List()
        {
            owner.RecordTypesList();
            return listTypes(key);
        }
    }

    private sealed class FakeInstanceDirectory(
        string key,
        FakeGrainFactory owner,
        Func<string, Task<BrainInstance[]>> listDirectory) : IInstanceDirectory
    {
        public Task Register(string instanceKey, string? creator) => throw new NotSupportedException();
        public Task Retire(string instanceKey) => throw new NotSupportedException();

        public Task<BrainInstance[]> List()
        {
            owner.RecordDirectoryList();
            return listDirectory(key);
        }
    }
}
