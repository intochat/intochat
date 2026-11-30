using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Access;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Grants;

namespace IntoChat.OS.Architecture.Tests.Unit;

public sealed class TriRepoCreatorBoundaryFacts
{
    [Fact]
    public void CallerPrimitivesResideExclusivelyInDigitalBrain()
    {
        var digitalBrain = typeof(DigitalBrain.Neurons.Neuron<>).Assembly;
        Assert.Equal(digitalBrain, typeof(Caller).Assembly);
        Assert.Equal(digitalBrain, typeof(Actor).Assembly);
        Assert.Equal(digitalBrain, typeof(EdgeAuthority).Assembly);
        Assert.Equal(digitalBrain, typeof(AppPrincipal).Assembly);
        Assert.DoesNotContain(typeof(CallerApps).Assembly.GetTypes(), t => t.Name is "Caller" or "Actor" or "EdgeAuthority" or "AppPrincipal");
    }
}
