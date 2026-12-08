using System.Text.Json;

namespace DigitalBrain.Tests.Unit;

public sealed class NeuronIdFacts
{
    [Fact]
    public void ParseValidationKernelGuardConstructorAndJsonRoundTrip()
    {
        var id = NeuronId.Parse("b1/files/folder/a/b");
        Assert.Equal(new NeuronId(new BrainId("b1"), "files", "folder/a/b"), id);
        Assert.Equal("b1/files/folder/a/b", id.ToString());

        foreach (var text in new[] { "", "b1", "b1/files", "b1/files/", "b1//key", "b:1/files/key", "@kernel/files/key", "@other/files/key" })
        {
            var error = Assert.Throws<FormatException>(() => NeuronId.Parse(text));
            Assert.Contains("brain/type/key", error.Message, StringComparison.Ordinal);
            Assert.False(NeuronId.TryParse(text, out _));
        }

        var kernelId = new NeuronId(BrainId.Kernel, "ledger", "main");
        Assert.Equal("@kernel/ledger/main", kernelId.ToString());
        Assert.False(NeuronId.TryParse(kernelId.ToString(), out _));

        Assert.Throws<ArgumentException>(() => new NeuronId(new BrainId("b1"), "", "k"));
        Assert.Throws<ArgumentException>(() => new NeuronId(new BrainId("b1"), "a/b", "k"));
        Assert.Throws<ArgumentException>(() => new NeuronId(new BrainId("b1"), "t", ""));

        var jsonId = new NeuronId(new BrainId("b1"), "files", "folder/a");
        var json = JsonSerializer.Serialize(jsonId);
        Assert.Equal("\"b1/files/folder/a\"", json);
        Assert.Equal(jsonId, JsonSerializer.Deserialize<NeuronId>(json));
    }
}
