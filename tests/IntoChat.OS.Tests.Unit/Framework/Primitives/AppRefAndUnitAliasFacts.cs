using System.Reflection;
using DigitalBrain;
using IntoChat.OS.Host.Primitives;

namespace IntoChat.OS.Tests.Unit.Primitives;

public sealed class AppRefAndUnitAliasFacts
{
    [Fact]
    public void PrimitivesHaveNoPublicStringConstructorAndNoImplicitStringConversion()
    {
        foreach (var type in new[] { typeof(AppRef), typeof(UnitAlias) })
        {
            Assert.Empty(type.GetConstructors(BindingFlags.Public | BindingFlags.Instance));
            var implicitOps = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == "op_Implicit" && m.ReturnType == typeof(string));
            Assert.Empty(implicitOps);
        }
    }

    [Fact]
    public void AppRefBuildsKeysAndNeuronIdsCleanly()
    {
        var brain = new BrainId("owner");
        var app = AppRef.Of(brain, "notes");

        Assert.Equal(brain, app.Brain);
        Assert.Equal("notes", app.Name);
        Assert.Equal("owner/apps/notes", app.Key);
        Assert.Equal("owner/apps/notes/view", app.ViewKey);
        Assert.Equal("apps/notes", app.RelativePath);
        Assert.Equal("apps/notes/view", app.ViewPath);
        Assert.Equal("owner/apps/notes/data", app.ChildKey("data"));
        Assert.Equal(new NeuronId(brain, AppGrainType.Name, "apps/notes"), app.Neuron);
        Assert.Equal(new NeuronId(brain, "app.notes", "default"), app.ScreenNeuron);
        Assert.Equal(new NeuronId(brain, "apps.data", "apps/notes/items"), app.ChildNeuron("apps.data", "items"));
        Assert.Equal($"{AppGrainType.Name}/owner/apps/*", AppRef.WildcardTarget(brain));
    }

    [Fact]
    public void AppRefValidatesAndRejectsMalformedOrUnsafeKeys()
    {
        foreach (var (raw, expectedBrain, expectedName) in new[] { ("owner/apps/notes", "owner", "notes"), ("brain-alpha.1/apps/my_tool-v2", "brain-alpha.1", "my_tool-v2") })
        {
            var parsed = AppRef.Parse(raw);
            Assert.Equal(new BrainId(expectedBrain), parsed.Brain);
            Assert.Equal(expectedName, parsed.Name);
            Assert.True(AppRef.TryParse(new BrainId(expectedBrain), raw, out var scoped));
            Assert.Equal(parsed, scoped);
        }

        foreach (var raw in new string?[] { null, "", "owner/notes", "owner/apps/", "/apps/notes", "owner/apps/notes/extra", "owner/apps/..", "owner/apps/bad..name", "brain:invalid/apps/notes" })
        {
            Assert.False(AppRef.TryParse(raw, out _));
        }

        foreach (var badName in new[] { "", " ", ".", "..", "a/b", @"a\b", "foo..bar", "bad\nname" })
        {
            Assert.False(AppRef.TryOf(new BrainId("owner"), badName, out _));
            Assert.ThrowsAny<ArgumentException>(() => AppRef.Of(new BrainId("owner"), badName));
        }

        Assert.False(AppRef.TryOf(default, "notes", out _));
        Assert.Throws<ArgumentException>(() => AppRef.Of(default, "notes"));
    }

    [Fact]
    public void UnitAliasValidatesCanonicalAddressesAndRejectsReservedOrUnsafeNames()
    {
        var brain = new BrainId("owner");
        foreach (var raw in new[] { "ino", "chat", "my-app_1.v2" })
        {
            var alias = UnitAlias.Parse(raw);
            Assert.Equal(raw, alias.Value);
            Assert.Equal(new NeuronId(brain, raw, "default"), alias.StateNeuron(brain));
            Assert.Equal(new NeuronId(brain, "app." + raw, "default"), alias.ScreenNeuron(brain));
        }

        foreach (var bad in new string?[] { null, "", "UpperCase", "has/slash", @"has\slash", "..", ".", "foo..bar", ".leading", "trailing.", "apps", "images", "applications", "units" })
        {
            Assert.False(UnitAlias.TryParse(bad, out _));
        }

        foreach (var (address, expected) in new[] { ("ino", "ino"), ("owner/ino", "ino"), ("owner/units/ino", "ino"), ("owner/ino/view", "ino"), ("owner/units/ino/view", "ino") })
        {
            Assert.True(UnitAlias.TryFromAddress(brain, address, out var alias));
            Assert.Equal(expected, alias.Value);
        }

        foreach (var badAddr in new[] { "other/ino", "owner/apps/ino", "owner/ino/extra", "owner/units/ino/side" })
        {
            Assert.False(UnitAlias.TryFromAddress(brain, badAddr, out _));
        }
    }
}
