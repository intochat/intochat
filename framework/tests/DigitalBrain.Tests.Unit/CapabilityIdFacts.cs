using System.Reflection;
using System.Text.Json;
using DigitalBrain.Capabilities;

namespace DigitalBrain.Tests.Unit;

public sealed class CapabilityIdFacts
{
    [Fact]
    public void CapabilityId_ParsesValidGrammarRejectsMalformedAndRoundTripsJson()
    {
        Assert.Equal(new CapabilityId("storage", 1), CapabilityId.Parse("storage@1"));
        var id = new CapabilityId("mail-send", 12);
        Assert.Equal(id, CapabilityId.Parse(id.ToString()));
        Assert.Equal(new CapabilityId("google.drive", 1), CapabilityId.Parse("google.drive@1"));

        foreach (var text in new[] { "storage", "storage@0", "storage@01", "storage@x", "@1", "Storage@1", "storage@-1", "1storage@1", "storage@1@2", "" })
        {
            Assert.Throws<FormatException>(() => CapabilityId.Parse(text));
            Assert.False(CapabilityId.TryParse(text, out _));
        }

        var name64 = "a" + new string('b', 63);
        Assert.Equal(name64, CapabilityId.Parse(name64 + "@1").Name);
        Assert.Throws<FormatException>(() => CapabilityId.Parse(name64 + "b@1"));
        Assert.Throws<ArgumentException>(() => new CapabilityId("Bad Name", 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CapabilityId("ok", 0));

        Assert.True(new CapabilityId("storage", 1).Satisfies(new CapabilityId("storage", 1)));
        Assert.False(new CapabilityId("storage", 2).Satisfies(new CapabilityId("storage", 1)));
        Assert.False(new CapabilityId("secrets", 1).Satisfies(new CapabilityId("storage", 1)));

        var json = JsonSerializer.Serialize(new[] { Capability.Storage.V1 });
        Assert.Equal("[\"storage@1\"]", json);
        Assert.Equal([Capability.Storage.V1], JsonSerializer.Deserialize<CapabilityId[]>(json)!);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CapabilityId>("\"storage\""));

        Assert.Equal(["Compute", "Connections", "Http", "Identity", "Secrets", "Storage", "Tools"],
            typeof(Capability).GetNestedTypes(BindingFlags.Public).Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.Equal(new CapabilityId("storage", 1), new CapabilityAttribute("storage", 1).Id);
    }
}
