using IntoChat.Access;
using IntoChat.Neurons;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Software.DataStudio.Contracts;
using IntoChat.Tests.Integration.Security;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Integration.Modules.DataStudio;

// The real kernel with its local defaults: every database neuron is loaded, and Postgres is switched off.
public sealed class DataStudioSourceFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Cypher_ReadsTheGraphOfThePersonAsking()
    {
        await using var host = await EdgeKernelHarness.StartAsync(Ct, dashboard: false);
        var alice = new BrainId("alice-studio");

        var names = await As(host, alice, async neurons =>
        {
            await neurons.Get<IGraphDatabase>(alice).UpsertNodeAsync("Invoice", "name", "from-alice", ct: Ct);
            return await InvoiceNames(neurons, alice);
        });
        var bob = new BrainId(host.Scope);

        Assert.Equal(["from-alice"], names);
        Assert.Empty(await As(host, bob, neurons => InvoiceNames(neurons, bob)));
    }

    [Fact]
    public async Task Sql_ReachesTheNamedEngine_AndRefusesOneThatIsSwitchedOff()
    {
        await using var host = await EdgeKernelHarness.StartAsync(Ct, dashboard: false);
        var brain = new BrainId(host.Scope);

        var result = await As(host, brain, neurons => neurons.Get<IDataStudio>(brain).QuerySqlAsync("sqlite", "SELECT 1 AS ok", ct: Ct));
        var refusal = await Assert.ThrowsAsync<ArgumentException>(
            () => As(host, brain, neurons => neurons.Get<IDataStudio>(brain).QuerySqlAsync("postgres", "SELECT 1", ct: Ct)));

        Assert.Equal(["ok"], result.Columns);
        Assert.Equal([["1"]], result.Rows);
        Assert.Equal("'postgres' cannot be queried with SQL. Use one of: clickhouse, sqlite.", refusal.Message);
    }

    private static async Task<string?[]> InvoiceNames(INeuronProxies neurons, BrainId brain)
        => [.. (await neurons.Get<IDataStudio>(brain).QueryCypherAsync("MATCH (n:Invoice) RETURN n.name AS name", ct: Ct)).Rows.Select(static row => row["name"])];

    private static async Task<T> As<T>(EdgeKernelHarness host, BrainId brain, Func<INeuronProxies, Task<T>> ask)
    {
        var edge = host.Services.GetRequiredService<CallerAuthority>();
        using (edge.Enter(Stamp.Of(edge, Who.Person, brain, principal: brain.Value)))
        {
            return await ask(host.Services.GetRequiredService<INeuronProxies>());
        }
    }
}
