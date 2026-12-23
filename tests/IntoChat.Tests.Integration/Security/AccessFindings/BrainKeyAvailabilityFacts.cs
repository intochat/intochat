using DigitalBrain;
using IntoChat.Access;
using IntoChat.Modules.AI;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.Identity.Accounts;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Integration.Security.AccessFindings;

// Whether a brain holds its own provider key is asked on every model resolution, by code that runs inside a caller's turn
// and by workers that hold only a brain id. The check reads IBrainEntries.Version, a plain grain: on the real host (where
// SiloAccessCallFilter is registered) it has to carry a caller in both positions.
[Trait("Category", "AccessFindings")]
public sealed class BrainKeyAvailabilityFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheKeyCheck_ReadsTheVault_WithNoCallerAndUnderAPerson()
    {
        await using var host = await Gate20EdgeApprovalWallFacts.EdgeKernelHarness.StartAsync(Ct);
        var credentials = host.Services.GetRequiredService<ICredentialResolver>();
        var edge = host.Services.GetRequiredService<CallerAuthority>();
        var brainId = new BrainId(host.Scope);

        // A worker with only the brain id: no caller is stamped.
        Orleans.Runtime.RequestContext.Clear();
        var resolved = await credentials.ResolveAsync(brainId, AiProvider.OpenAI, Ct);
        Assert.False(resolved.IsConfigured);
        Assert.Null(edge.Current);

        // Inside a person's request the stamped caller stays the person.
        using (edge.Enter(edge.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, brainId)))
        {
            Assert.False((await credentials.ResolveAsync(brainId, AiProvider.OpenAI, Ct)).IsConfigured);
            Assert.IsType<Actor.Person>(edge.Current!.Actor);
        }
    }
}
