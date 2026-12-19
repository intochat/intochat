using System.Reflection;
using IntoChat.Aspire;
using IntoChat.OS.Host.Kernel;
using Orleans;

namespace IntoChat.OS.Tests.Unit.Components.Aspire;

public sealed class AspireStoredStateFacts
{
    private const string Namespace = "IntoChat.Aspire";

    [Fact]
    public void EverySerializableAspireTypeHasAnAlias()
    {
        var types = typeof(IAspire).Assembly.GetTypes()
            .Concat(typeof(AspireModule).Assembly.GetTypes())
            .Distinct()
            .Where(type => type.Namespace is { } ns && (ns == Namespace || ns.StartsWith(Namespace + ".", StringComparison.Ordinal)))
            .Where(type => type.GetCustomAttribute<GenerateSerializerAttribute>(inherit: false) is not null)
            .ToArray();

        var missing = types.Where(type => string.IsNullOrWhiteSpace(type.GetCustomAttribute<AliasAttribute>(inherit: false)?.Alias)).Select(type => type.FullName).ToArray();
        Assert.True(missing.Length == 0, "Serializable types without [Alias]: " + string.Join(", ", missing));
    }

    [Theory]
    [InlineData("aspire", typeof(IAspire))]
    public void TheContractsResolveByAlias(string alias, Type expected)
    {
        var compiled = new CompiledTypes([typeof(IAspire).Assembly]);

        var entry = Assert.Single(compiled.Entries, entry => entry.Alias == alias);
        var contract = compiled.Contract(entry.Name);

        Assert.Same(expected, contract);
    }
}
