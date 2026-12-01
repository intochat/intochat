using DigitalBrain.Contracts;

namespace DigitalBrain.Tests.Unit.Contracts;

public sealed class DefaultNeuronKeyFacts
{
    [DefaultNeuronKey("keys/base")]
    public interface IKeyedBase;

    public interface IInheritsAKey : IKeyedBase;

    [DefaultNeuronKey("keys/own")]
    public interface IOverridesAKey : IKeyedBase;

    public interface IUnkeyed;

    [Fact]
    public void AContractsOwnAttributeIsItsDefaultKey()
    {
        Assert.Equal("keys/base", DefaultNeuronKeyAttribute.Of(typeof(IKeyedBase)));
        Assert.Equal("keys/own", DefaultNeuronKeyAttribute.Of(typeof(IOverridesAKey)));
    }

    [Fact]
    public void AContractWithoutOneInheritsTheKeyOfAnInterfaceItExtends()
        => Assert.Equal("keys/base", DefaultNeuronKeyAttribute.Of(typeof(IInheritsAKey)));

    [Fact]
    public void AContractWithNoAttributeHasNoDefaultKey()
        => Assert.Null(DefaultNeuronKeyAttribute.Of(typeof(IUnkeyed)));
}
