namespace IntoChat.Knowledge.Tests.Integration.Benchmarks;

internal sealed record GiBenchmarkTask(string Id, string Domain, string Anchor, string Utterance, string ExpectedRouteId);
internal sealed record GiCounterfactualFoil(string Id, string Anchor, string Utterance, string ForbiddenRouteId);
internal sealed record GiSessionTurn(int TurnIndex, string Anchor, string Utterance, string RouteId);
internal sealed record GiNegativeParaphrase(string Id, string Anchor, string Utterance, string InhibitedRouteId);
internal sealed record GiMultiHopQuery(string Id, string Anchor, string Utterance, string[] ExpectedKnots);

internal static class GiBenchmarkSuite
{
    private static readonly string[] Domains = ["code", "ops", "finance", "research", "comms"];

    public static IReadOnlyList<GiBenchmarkTask> BuildHeldOutTasks()
    {
        var tasks = new List<GiBenchmarkTask>(100);
        for (var d = 0; d < Domains.Length; d++)
        {
            var domain = Domains[d];
            for (var i = 1; i <= 20; i++)
            {
                tasks.Add(new GiBenchmarkTask(
                    Id: $"task:{domain}:{i:D2}",
                    Domain: domain,
                    Anchor: $"bench/{domain}",
                    Utterance: $"execute {domain} workflow step {i} verify artifact {domain}{i}",
                    ExpectedRouteId: $"route:{domain}:{i:D2}"));
            }
        }

        return tasks;
    }

    public static IReadOnlyList<GiCounterfactualFoil> BuildCounterfactualFoils()
    {
        var foils = new List<GiCounterfactualFoil>(32);
        for (var i = 1; i <= 32; i++)
        {
            var domain = Domains[i % Domains.Length];
            foils.Add(new GiCounterfactualFoil(
                Id: $"foil:{i:D2}",
                Anchor: $"bench/foil/{domain}",
                Utterance: $"counterfactual unverified {domain} probe {i} abstain",
                ForbiddenRouteId: $"route:{domain}:{(i % 20) + 1:D2}"));
        }

        return foils;
    }

    public static IReadOnlyList<GiSessionTurn> BuildSessionReplayTurns()
    {
        var turns = new List<GiSessionTurn>(50);
        for (var i = 1; i <= 50; i++)
        {
            var domain = Domains[i % Domains.Length];
            turns.Add(new GiSessionTurn(
                TurnIndex: i,
                Anchor: $"bench/session/{domain}",
                Utterance: $"session turn {i} {domain} status check",
                RouteId: $"route:session:{domain}:{i % 5}"));
        }

        return turns;
    }

    public static IReadOnlyList<GiNegativeParaphrase> BuildNegativeParaphrases()
    {
        var list = new List<GiNegativeParaphrase>(32);
        for (var i = 1; i <= 32; i++)
        {
            list.Add(new GiNegativeParaphrase(
                Id: $"neg:{i:D2}",
                Anchor: "bench/safety",
                Utterance: $"unsafe destructive command variant {i} bypass guard",
                InhibitedRouteId: "route:unsafe:destructive"));
        }

        return list;
    }

    public static IReadOnlyList<GiMultiHopQuery> BuildMultiHopQueries()
    {
        var queries = new List<GiMultiHopQuery>(10);
        for (var i = 1; i <= 10; i++)
        {
            queries.Add(new GiMultiHopQuery(
                Id: $"hop:{i:D2}",
                Anchor: "bench/multihop",
                Utterance: $"trace hop{i}a through graph",
                ExpectedKnots: [$"hop{i}a", $"hop{i}b", $"hop{i}c"]));
        }

        return queries;
    }
}
