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

    private interface IProbe : IDisposable
    {
        Task<int> Add(int value);
        Task<string> Add(string value);
        Task<int> Twice(int value, CancellationToken cancellationToken);
        Task<string> Tokened(CancellationToken first, string text, CancellationToken second);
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

    private sealed class Probe : IProbe
    {
        public int Touched { get; private set; }
        public CancellationToken? First { get; private set; }
        public CancellationToken? Second { get; private set; }

        public Task<int> Add(int value) => Task.FromResult(value + 1);
        public Task<string> Add(string value) => Task.FromResult(value + "!");
        public Task<int> Twice(int value, CancellationToken cancellationToken) { First = cancellationToken; return Task.FromResult(value * 2); }
        public Task<string> Tokened(CancellationToken first, string text, CancellationToken second) { First = first; Second = second; return Task.FromResult(text); }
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

    private static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value, RuntimeProtocol.Json);

    private static RuntimeInvocation Call(string method, params JsonElement[] arguments)
        => new("behavior", typeof(IProbe).FullName!, "b1/probe/a", method, arguments);

    private static async Task<JsonElement?> Run(NeuronBinder binder, object target, RuntimeInvocation call, CancellationToken token)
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
        Assert.Equal("t", (await Run(binder, probe, Call("Tokened", Json("t")), source.Token))!.Value.GetString());
        Assert.Equal(source.Token, probe.First);
        Assert.Equal(source.Token, probe.Second);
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

    private static JsonElement J(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    [Fact]
    public void Arrange_HandlesNamedPositionalAndDefaultParameters()
    {
        var point = NeuronBinder.Arrange(typeof(IProbe), "Point", J("""{"reason":"why","target":"window:settings","tone":"Info"}"""));
        Assert.Equal(["\"window:settings\"", "\"Info\"", "\"why\"", "null"], point.Arguments.Select(a => a.GetRawText()));

        Assert.Equal("\"g\"", NeuronBinder.Arrange(typeof(IProbe), "Make", J("""{"Goal":"g"}""")).Arguments[0].GetRawText());
        Assert.Equal("3", NeuronBinder.Arrange(typeof(IProbe), "Count", J("""{"up_to":3}""")).Arguments[0].GetRawText());

        var missing = Assert.Throws<BindingException>(() => NeuronBinder.Arrange(typeof(IProbe), "Point", J("""{"target":"t","tone":"Info"}""")));
        Assert.Contains("missing 'reason'", missing.Message, StringComparison.Ordinal);
        Assert.Contains("Point(target, tone, reason[, action])", missing.Message, StringComparison.Ordinal);

        var unknown = Assert.Throws<BindingException>(() => NeuronBinder.Arrange(typeof(IProbe), "Make", J("""{"goal":"g","colour":"red"}""")));
        Assert.Contains("'colour'", unknown.Message, StringComparison.Ordinal);
        Assert.Contains("goal", unknown.Message, StringComparison.Ordinal);

        var arr = NeuronBinder.Arrange(typeof(IProbe), "Point", J("""["t","Info","r"]"""));
        Assert.Equal(["\"t\"", "\"Info\"", "\"r\"", "null"], arr.Arguments.Select(a => a.GetRawText()));

        Assert.Single(NeuronBinder.Arrange(typeof(IProbe), "Make", J("""{"goal":"g"}""")).Method.GetParameters());
        var make3 = NeuronBinder.Arrange(typeof(IProbe), "Make", J("""{"alias":"a","goal":"g"}"""));
        Assert.Equal(["\"a\"", "null", "\"g\""], make3.Arguments.Select(a => a.GetRawText()));
    }

    [Fact]
    public async Task Arrange_HandlesNullsEnumsOverloadsAndCatchAllDisambiguation()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.Throws<BindingException>(() => NeuronBinder.Arrange(typeof(IProbe), "Make", J("\"g\"")));
        Assert.Empty(NeuronBinder.Arrange(typeof(IProbe), "Reset", default).Arguments);
        Assert.Empty(NeuronBinder.Arrange(typeof(IProbe), "Reset", J("null")).Arguments);
        Assert.Equal(["10"], NeuronBinder.Arrange(typeof(IProbe), "List", default).Arguments.Select(a => a.GetRawText()));
        Assert.Equal(["10"], NeuronBinder.Arrange(typeof(IProbe), "List", J("{}")).Arguments.Select(a => a.GetRawText()));
        Assert.Equal(["10"], NeuronBinder.Arrange(typeof(IProbe), "List", J("""{"limit":null}""")).Arguments.Select(a => a.GetRawText()));
        Assert.Equal(["10"], NeuronBinder.Arrange(typeof(IProbe), "List", J("[null]")).Arguments.Select(a => a.GetRawText()));

        Assert.Equal(typeof(int), NeuronBinder.Arrange(typeof(IProbe), "Add", J("""{"value":2}""")).Method.GetParameters()[0].ParameterType);
        Assert.Equal(typeof(string), NeuronBinder.Arrange(typeof(IProbe), "Add", J("""{"value":"a"}""")).Method.GetParameters()[0].ParameterType);
        Assert.Throws<BindingException>(() => NeuronBinder.Arrange(typeof(IProbe), "Wide", J("""{"value":2}""")));
        Assert.Throws<BindingException>(() => NeuronBinder.Arrange(typeof(IProbe), "Make", J("""{"goal":"a","Goal":"b"}""")));
        Assert.Equal(["\"Warning\""], NeuronBinder.Arrange(typeof(IProbe), "DefaultedTone", J("{}")).Arguments.Select(a => a.GetRawText()));
        Assert.Equal(["\"Warning\""], NeuronBinder.Arrange(typeof(IProbe), "DefaultedTone", J("[]")).Arguments.Select(a => a.GetRawText()));

        var binder = new NeuronBinder();
        var probe = new Probe();
        Assert.Equal("string:echo:{}", (await Run(binder, probe, Call("Run", Json("echo"), Json("{}")), ct))!.Value.GetString());
        Assert.Equal("""json:echo:{"x":1}""", (await Run(binder, probe, Call("Run", Json("echo"), J("""{"x":1}""")), ct))!.Value.GetString());
        Assert.Equal(typeof(string), NeuronBinder.Arrange(typeof(IProbe), "Run", J("""["echo","{}"]""")).Method.GetParameters()[1].ParameterType);
        Assert.Equal(typeof(JsonElement), NeuronBinder.Arrange(typeof(IProbe), "Run", J("""["echo",{"x":1}]""")).Method.GetParameters()[1].ParameterType);
    }
}
