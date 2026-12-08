using DigitalBrain.Brains;

namespace DigitalBrain.Tests.Unit;

public sealed class BrainIdFacts
{
    [Fact]
    public void BrainId_ValidatesLegacyGrammarLengthLimitAndReservedSystemScope()
    {
        foreach (var (value, valid) in new[]
        {
            ("b1", true),
            ("brain-42", true),
            ("a.b_c", true),
            ("", false),
            ("   ", false),
            ("@kernel", false),
            ("a/b", false),
            ("a\\b", false),
            ("a:b", false),
            ("a\tb", false),
        })
        {
            Assert.Equal(valid, BrainId.IsValid(value));
            if (valid) { Assert.Equal(value, new BrainId(value).Value); }
            else { Assert.Throws<ArgumentException>(() => new BrainId(value)); }
        }

        Assert.True(BrainId.IsValid(new string('a', 200)));
        Assert.False(BrainId.IsValid(new string('a', 201)));
        Assert.Equal("@kernel", BrainId.Kernel.Value);
        Assert.True(BrainId.Kernel.IsSystem);
        Assert.Equal(BrainId.Kernel, BrainId.System("kernel"));
        Assert.False(new BrainId("b1").IsSystem);
        Assert.Throws<ArgumentException>(() => BrainId.System("a/b"));
        Assert.Throws<ArgumentException>(() => BrainId.System("@x"));
    }
}
