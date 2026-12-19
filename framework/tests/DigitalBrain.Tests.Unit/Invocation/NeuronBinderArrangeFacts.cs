using System.Text.Json;
using DigitalBrain.Invocation;
using static DigitalBrain.Tests.Unit.Invocation.NeuronBinderFacts;

namespace DigitalBrain.Tests.Unit.Invocation;

public sealed class NeuronBinderArrangeFacts
{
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
