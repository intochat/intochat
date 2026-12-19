using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Examples.Calculator;
using DigitalBrain.Hosting;
using DigitalBrain.Identity.Local;
using DigitalBrain.Identity.Local.Directory;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Testing;
using DigitalBrain.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Calculator.Tests.Integration;

public sealed class StandaloneIdentityFacts
{
    [Fact]
    public async Task AGrantSurvivesASiloRestart()
    {
        var ct = TestContext.Current.CancellationToken;
        using var home = new TempDirectory("db-calc-id-");

        Member owner;
        await using (var first = await StartHost(home.Path, ct))
        {
            owner = await GrantCalculatorAccessAsync(first, ct);
        }

        await using (var second = await StartHost(home.Path, ct))
        {
            await AssertCalculatorAuthorizedAsync(second, owner, ct);
        }
    }

    private static async Task<Member> GrantCalculatorAccessAsync(IInProcessHost host, CancellationToken ct)
    {
        var identity = host.Services.GetRequiredService<IIdentity>();
        var grants = host.Services.GetRequiredService<IGrants>();
        var owner = await LocalOwner.Ensure(identity, ct);
        var edge = host.Services.GetRequiredService<EdgeAuthority>();

        using (edge.Enter(edge.Person(owner.PrincipalId, owner.AccountId, new BrainId(owner.BrainId))))
        {
            await grants.GrantAsOwner(
                new Grant
                {
                    AppId = "calculator",
                    SemanticTypeId = "calculator.history",
                    Mode = GrantMode.Always,
                    WorkspaceId = owner.BrainId,
                },
                ct);
        }

        return owner;
    }

    private static async Task AssertCalculatorAuthorizedAsync(IInProcessHost host, Member owner, CancellationToken ct)
    {
        var grants = host.Services.GetRequiredService<IGrants>();
        var edge = host.Services.GetRequiredService<EdgeAuthority>();

        using (edge.Enter(edge.App("calculator", new Actor.Person(owner.PrincipalId, owner.AccountId), new BrainId(owner.BrainId))))
        {
            var decision = await grants.Authorize(
                new CallRequest
                {
                    TargetNeuron = $"{owner.BrainId}/app.calculator/default",
                    Operation = "Record",
                    SemanticTypeIds = ["calculator.history"],
                },
                ct);
            Assert.NotNull(decision);
            Assert.True(decision.Allowed);
        }
    }

    private static Task<IInProcessHost> StartHost(string home, CancellationToken ct)
        => new LocalSiloHostFactory(null, services => services.AddLocalIdentity(SiloNeurons.Get, home))
            .Start(new InProcessHostOptions { Home = home, Modules = [typeof(CalculatorScreen)] }, ct);
}
