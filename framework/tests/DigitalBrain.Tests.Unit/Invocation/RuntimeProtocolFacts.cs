using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain.Invocation;

namespace DigitalBrain.Tests.Unit.Invocation;

public sealed record RegisteredShape(int Value);

[JsonSerializable(typeof(RegisteredShape))]
internal sealed partial class RegisteredShapeContext : JsonSerializerContext;

public sealed class RuntimeProtocolFacts
{
    [Fact]
    public void A_registered_context_resolves_its_types_and_the_runtime_envelope_is_source_generated()
    {
        var counting = new Counting(RegisteredShapeContext.Default);
        RuntimeProtocol.Register(counting);
        RuntimeProtocol.Register(counting);
        Assert.Equal("{\"value\":3}", JsonSerializer.Serialize(new RegisteredShape(3), RuntimeProtocol.Json));
        Assert.True(counting.Hits > 0);

        var call = new RuntimeInvocation("", "c", "b/t/k", "M", [JsonSerializer.SerializeToElement(1, RuntimeProtocol.Json)]);
        var back = JsonSerializer.Deserialize<RuntimeInvocation>(JsonSerializer.Serialize(call, RuntimeProtocol.Json), RuntimeProtocol.Json)!;
        Assert.Equal(1, back.Arguments[0].GetInt32());
    }

    private enum AotSampleKind
    {
        Alpha,
        Beta,
    }

    private sealed record AotSampleBag(AotSampleKind Kind, string[] Tags, IReadOnlyList<int> Scores);

    [Fact]
    public void Aot_converters_round_trip_account_union_view_enum_and_collections()
    {
        var account = new DigitalBrain.Capabilities.Identity.Account
        {
            AccountId = "u1",
            Name = "Alice",
            OwnerPrincipalId = "owner-1",
            CreatedAt = DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
        };
        var accountBytes = RuntimeTypeInfoResolver.SerializeAotBytes(account, typeof(DigitalBrain.Capabilities.Identity.Account));
        var accountBack = Assert.IsType<DigitalBrain.Capabilities.Identity.Account>(RuntimeTypeInfoResolver.DeserializeAotSpan(accountBytes, typeof(DigitalBrain.Capabilities.Identity.Account)));
        Assert.Equal(account, accountBack);

        var view = new DigitalBrain.UI.View("Demo", new DigitalBrain.UI.Text("hello"));
        var viewBytes = RuntimeTypeInfoResolver.SerializeAotBytes(view, typeof(DigitalBrain.UI.View));
        var viewBack = Assert.IsType<DigitalBrain.UI.View>(RuntimeTypeInfoResolver.DeserializeAotSpan(viewBytes, typeof(DigitalBrain.UI.View)));
        Assert.Equal("Demo", viewBack.Title);
        Assert.Equal(new DigitalBrain.UI.Text("hello"), Assert.IsType<DigitalBrain.UI.Text>(viewBack.Root));

        var bag = new AotSampleBag(AotSampleKind.Beta, ["a", "b"], [1, 2, 3]);
        var bagBytes = RuntimeTypeInfoResolver.SerializeAotBytes(bag, typeof(AotSampleBag));
        var bagBack = Assert.IsType<AotSampleBag>(RuntimeTypeInfoResolver.DeserializeAotSpan(bagBytes, typeof(AotSampleBag)));
        Assert.Equal(AotSampleKind.Beta, bagBack.Kind);
        Assert.Equal(["a", "b"], bagBack.Tags);
        Assert.Equal([1, 2, 3], bagBack.Scores);
    }

    private sealed class Counting(IJsonTypeInfoResolver inner) : IJsonTypeInfoResolver
    {
        public int Hits;

        public JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options)
        {
            var info = inner.GetTypeInfo(type, options);
            if (info is not null) { Hits++; }
            return info;
        }
    }
}
