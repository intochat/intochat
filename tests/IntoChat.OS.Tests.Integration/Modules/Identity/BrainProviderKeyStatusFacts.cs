using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using IntoChat.OS.Tests.Integration.Security;
using Microsoft.Extensions.DependencyInjection;
using Orleans;

namespace IntoChat.OS.Tests.Integration.Modules.Identity;

// IBrainProviderKeyStatus tells Settings which provider keys a brain holds. It answers with provider ids and nothing else,
// and only about the stamped caller's own brain: the brainId argument alone never decides.
public sealed class BrainProviderKeyStatusFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Key = "sk-proj-status-fact-0123456789-tail";

    [Fact]
    public async Task Configured_names_provider_ids_only_never_a_value_tail_or_length()
    {
        await using var host = await Gate20EdgeApprovalWallFacts.EdgeKernelHarness.StartAsync(Ct);
        var status = host.Services.GetRequiredService<IBrainProviderKeyStatus>();
        var edge = host.Services.GetRequiredService<EdgeAuthority>();
        var entries = host.Services.GetRequiredService<IGrainFactory>().GetGrain<IBrainEntries>(host.Scope);

        using (edge.Enter(edge.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, new BrainId(host.Scope))))
        {
            Assert.Empty(await status.Configured(host.Scope, Ct));

            await entries.Put(BrainEntries.ProviderEntry("openai"), EntryKind.Secret, Key);
            await entries.Put("NOT_A_PROVIDER", EntryKind.Secret, Key);
            await entries.Put("PLAIN_VARIABLE", EntryKind.Variable, "visible");

            var configured = await status.Configured(host.Scope, Ct);

            Assert.Equal(["openai"], configured);
            Assert.All(configured, id => Assert.Contains(id, BrainEntries.KeyedProviderIds.Concat(BrainEntries.WebSearchKeyIds)));
            Assert.DoesNotContain(configured, id => id.Contains(Key[^4..], StringComparison.Ordinal)
                || id.Contains(Key.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Configured_answers_only_for_the_stamped_callers_own_brain()
    {
        await using var host = await Gate20EdgeApprovalWallFacts.EdgeKernelHarness.StartAsync(Ct);
        var status = host.Services.GetRequiredService<IBrainProviderKeyStatus>();
        var edge = host.Services.GetRequiredService<EdgeAuthority>();
        var brain = new BrainId(host.Scope);

        // A person of this brain names another brain: the stamped caller's brain decides, not the argument.
        using (edge.Enter(edge.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, brain)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => status.Configured("someone-else", Ct));
        }

        // A person stamped for another brain names this one: refused the same way.
        using (edge.Enter(edge.Person("someone-else", "someone-else", new BrainId("someone-else"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => status.Configured(host.Scope, Ct));
        }

        // No stamped caller at all.
        Orleans.Runtime.RequestContext.Clear();
        using (edge.ClearCaller())
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => status.Configured(host.Scope, Ct));
        }
    }
}
