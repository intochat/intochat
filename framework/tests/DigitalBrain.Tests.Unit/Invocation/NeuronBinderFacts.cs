using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Invocation;

namespace DigitalBrain.Tests.Unit.Invocation;

public sealed class NeuronBinderFacts
{
    public sealed record Item(string Name, int Count);
    public enum Tone { Info, Warning }
    [JsonConverter(typeof(JsonStringEnumConverter<StringTone>))]
    public enum StringTone { Info, Warning }
    public sealed record Action(string Kind, string Argument);
    private static readonly int[] TwoInts = [1, 2];

    internal interface IProbe : IDisposable
    {
        Task<int> Add(int value);
        Task<string> Add(string value);
        Task<int> Twice(int value, CancellationToken cancellationToken);
        void Touch();
        Task Reset();
        ValueTask Clear();
        ValueTask<Item> Find(string name);
        IAsyncEnumerable<int> Count(int upTo, CancellationToken cancellationToken);
        IAsyncEnumerable<int> Forever(CancellationToken cancellationToken);
        Task<long> Wide(long value);
        Task<double> Wide(double value);
        Task Fail();
        Task Put(Item item);
        Task<string> Point(string target, Tone tone, string reason, Action? action = null);
        Task<string> Make(string goal);
        Task<string> Make(string? alias, string? title, string goal);
        Task<int> List(int limit = 10);
        Task<string> DefaultedTone(StringTone? tone = StringTone.Warning);
        Task<string> Run(string tool, string arguments);
        Task<string> Run(string tool, JsonElement args);
    }

    internal sealed class Probe : IProbe
    {
        public int Touched { get; private set; }
        public CancellationToken? First { get; private set; }

        public Task<int> Add(int value) => Task.FromResult(value + 1);
        public Task<string> Add(string value) => Task.FromResult(value + "!");
        public Task<int> Twice(int value, CancellationToken cancellationToken) { First = cancellationToken; return Task.FromResult(value * 2); }
        public void Touch() => Touched++;
        public Task Reset() => Task.CompletedTask;
        public ValueTask Clear() => ValueTask.CompletedTask;
        public async ValueTask<Item> Find(string name) { await Task.Yield(); return new Item(name, 3); }
        public async IAsyncEnumerable<int> Count(int upTo, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            for (var i = 1; i <= upTo; i++) { await Task.Yield(); yield return i; }
        }
        public async IAsyncEnumerable<int> Forever([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1));
            for (var i = 0; ; i++) { await timer.WaitForNextTickAsync(cancellationToken); yield return i; }
        }
        public Task<long> Wide(long value) => Task.FromResult(value);
        public Task<double> Wide(double value) => Task.FromResult(value);
        public Task Fail() => throw new InvalidTimeZoneException("boom");
        public Task Put(Item item) => Task.CompletedTask;
        public Task<string> Point(string target, Tone tone, string reason, Action? action = null) => Task.FromResult($"{target}:{tone}:{reason}:{action?.Kind}");
        public Task<string> Make(string goal) => Task.FromResult(goal);
        public Task<string> Make(string? alias, string? title, string goal) => Task.FromResult($"{alias}:{title}:{goal}");
        public Task<int> List(int limit = 10) => Task.FromResult(limit);
        public Task<string> DefaultedTone(StringTone? tone = StringTone.Warning) => Task.FromResult(tone?.ToString() ?? "none");
        public Task<string> Run(string tool, string arguments) => Task.FromResult($"string:{tool}:{arguments}");
        public Task<string> Run(string tool, JsonElement args) => Task.FromResult($"json:{tool}:{args.GetRawText()}");
        public void Dispose() { }
    }

    internal static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value, RuntimeProtocol.Json);

    internal static RuntimeInvocation Call(string method, params JsonElement[] arguments)
        => new("behavior", typeof(IProbe).FullName!, "b1/probe/a", method, arguments);

    internal static async Task<JsonElement?> Run(NeuronBinder binder, object target, RuntimeInvocation call, CancellationToken token)
        => await binder.Bind(typeof(IProbe), call).InvokeAsync(target, call.Arguments, token);

    [Fact]
    public async Task BindAndInvoke_HandlesOverloadsErrorsAndTokens()
    {
        var ct = TestContext.Current.CancellationToken;
        var binder = new NeuronBinder();
        var probe = new Probe();

        Assert.Equal(3, (await Run(binder, probe, Call("Add", Json(2)), ct))!.Value.GetInt32());
        Assert.Equal("a!", (await Run(binder, probe, Call("Add", Json("a")), ct))!.Value.GetString());
        var wideErr = Assert.Throws<BindingException>(() => binder.Bind(typeof(IProbe), Call("Wide", Json(2))));
        Assert.Contains("IProbe", wideErr.Message, StringComparison.Ordinal);
        Assert.Contains("Wide", wideErr.Message, StringComparison.Ordinal);

        await AssertRefusedBindingsAsync(binder, probe, ct);

        using var source = new CancellationTokenSource();
        Assert.Equal(8, (await Run(binder, probe, Call("Twice", Json(4)), source.Token))!.Value.GetInt32());
        Assert.Equal(source.Token, probe.First);
        await VerifyTokenedMultiCancellationAsync(binder, source.Token);
    }

    private static async Task VerifyTokenedMultiCancellationAsync(NeuronBinder binder, CancellationToken token)
    {
        var (contractType, implType) = BuildTokenedProbe();
        var instance = Activator.CreateInstance(implType)!;
        var call = new RuntimeInvocation("behavior", contractType.FullName!, "b1/probe/a", "Tokened", [Json("t")]);
        var result = await binder.Bind(contractType, call).InvokeAsync(instance, call.Arguments, token);
        Assert.Equal("t", result!.Value.GetString());
        Assert.Equal(token, (CancellationToken)implType.GetField("First")!.GetValue(instance)!);
        Assert.Equal(token, (CancellationToken)implType.GetField("Second")!.GetValue(instance)!);
        Assert.Same(binder.Bind(contractType, call), binder.Bind(contractType, Call("Tokened", Json("y"))));
    }

    private static (Type Contract, Type Impl) BuildTokenedProbe()
    {
        var module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("TokenedBinderProbe"), AssemblyBuilderAccess.Run).DefineDynamicModule("Main");
        var contract = module.DefineType("ITokenedProbe", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
        contract.DefineMethod("Tokened", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, typeof(Task<string>), [typeof(CancellationToken), typeof(string), typeof(CancellationToken)]);
        var contractType = contract.CreateType();

        var impl = module.DefineType("TokenedProbeImpl", TypeAttributes.Public, typeof(object), [contractType]);
        var f1 = impl.DefineField("First", typeof(CancellationToken), FieldAttributes.Public);
        var f2 = impl.DefineField("Second", typeof(CancellationToken), FieldAttributes.Public);
        var m = impl.DefineMethod("Tokened", MethodAttributes.Public | MethodAttributes.Virtual, typeof(Task<string>), [typeof(CancellationToken), typeof(string), typeof(CancellationToken)]);
        var il = m.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stfld, f1);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_3);
        il.Emit(OpCodes.Stfld, f2);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Call, typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(typeof(string)));
        il.Emit(OpCodes.Ret);
        return (contractType, impl.CreateType());
    }

    [Fact]
    public async Task BindAndInvoke_HandlesVoidsStreamsExceptionsAndCaching()
    {
        var ct = TestContext.Current.CancellationToken;
        var binder = new NeuronBinder();
        var probe = new Probe();

        Assert.Null(await Run(binder, probe, Call("Touch"), ct));
        Assert.Equal(1, probe.Touched);
        Assert.Null(await Run(binder, probe, Call("Reset"), ct));
        Assert.Null(await Run(binder, probe, Call("Clear"), ct));
        Assert.Equal(new Item("n", 3), (await Run(binder, probe, Call("Find", Json("n")), ct))!.Value.Deserialize<Item>(RuntimeProtocol.Json));

        await VerifyStreamsAsync(binder, probe, ct);

        await Assert.ThrowsAsync<InvalidTimeZoneException>(() => Run(new NeuronBinder(), new Probe(), Call("Fail"), ct));
        Assert.Same(binder.Bind(typeof(IProbe), Call("Twice", Json(1))), binder.Bind(typeof(IProbe), Call("Twice", Json(5))));
    }

    private static async Task AssertRefusedBindingsAsync(NeuronBinder binder, Probe probe, CancellationToken ct)
    {
        var smallBinder = new NeuronBinder(maximumArgumentBytes: 64);
        Assert.Throws<BindingException>(() => smallBinder.Bind(typeof(IProbe), Call("Nope")));
        Assert.Throws<BindingException>(() => smallBinder.Bind(typeof(IProbe), Call("Reset", Json(1))));
        Assert.Throws<BindingException>(() => smallBinder.Bind(typeof(IProbe), Call("Add", Json(TwoInts))));
        await Assert.ThrowsAsync<BindingException>(() => Run(smallBinder, probe, Call("Find", Json(5)), ct));
        Assert.Throws<BindingException>(() => smallBinder.Bind(typeof(IProbe), Call("Find", Json(new string('x', 100)))));
        Assert.Throws<BindingException>(() => smallBinder.Bind(typeof(IProbe), null!));

        Assert.Throws<BindingException>(() => binder.Bind(typeof(IProbe), Call("Dispose")));
        Assert.Throws<BindingException>(() => binder.Bind(typeof(IProbe), Call("GetHashCode")));
        Assert.Throws<BindingException>(() => binder.Bind(typeof(Probe), Call("ToString")));
        Assert.Throws<BindingException>(() => binder.Bind(typeof(Probe), Call("Dispose")));
    }

    private static async Task VerifyStreamsAsync(NeuronBinder binder, Probe probe, CancellationToken ct)
    {
        var count = Call("Count", Json(3));
        List<int> items = [];
        await foreach (var item in binder.Bind(typeof(IProbe), count).StreamAsync(probe, count.Arguments, ct))
        {
            items.Add(item.GetInt32());
        }
        Assert.Equal([1, 2, 3], items);

        var forever = Call("Forever");
        using var streamCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var seen = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in binder.Bind(typeof(IProbe), forever).StreamAsync(probe, forever.Arguments, streamCts.Token))
            {
                if (++seen == 2) { await streamCts.CancelAsync(); }
            }
        });
        Assert.Equal(2, seen);
    }
}
