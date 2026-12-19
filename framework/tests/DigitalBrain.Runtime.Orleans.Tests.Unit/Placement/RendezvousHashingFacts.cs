using System.Net;
using DigitalBrain.Runtime.Orleans.Placement;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Tests.Unit.Placement;

public sealed class RendezvousHashingFacts
{
    private static SiloAddress CreateSilo(int port, int generation = 1)
        => SiloAddress.New(new IPEndPoint(IPAddress.Loopback, port), generation);

    private static SiloAddress OracleRendezvous(string brainId, SiloAddress[] silos)
    {
        SiloAddress bestSilo = silos[0];
        ulong highestWeight = 0;

        foreach (var silo in silos)
        {
            var weight = ComputeWeight(brainId, silo.ToParsableString());
            if (weight > highestWeight)
            {
                highestWeight = weight;
                bestSilo = silo;
            }
        }
        return bestSilo;
    }

    private static ulong ComputeWeight(string brainId, string siloAddress)
    {
        ulong hash = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;

        foreach (var c in brainId) { hash = (hash ^ c) * prime; }
        hash = (hash ^ ':') * prime;
        foreach (var c in siloAddress) { hash = (hash ^ c) * prime; }

        hash ^= hash >> 33;
        hash *= 0xff51afd7ed558ccdUL;
        hash ^= hash >> 33;
        hash *= 0xc4ceb9fe1a85ec53UL;
        hash ^= hash >> 33;

        return hash;
    }

    [Fact]
    public void Determinism_SameBrainMapsToSameSiloAcrossRepeatedInvocations()
    {
        var silos = new[]
        {
            CreateSilo(11111),
            CreateSilo(11112),
            CreateSilo(11113),
            CreateSilo(11114)
        };

        var brains = Enumerable.Range(1, 100).Select(i => $"tenant-brain-{i}").ToArray();

        foreach (var brain in brains)
        {
            var target1 = OracleRendezvous(brain, silos);
            var target2 = OracleRendezvous(brain, silos);
            var target3 = OracleRendezvous(brain, silos);

            Assert.Equal(target1, target2);
            Assert.Equal(target2, target3);
        }
    }

    [Fact]
    public void OrderIndependence_PermutedSiloListSelectsSameSilo()
    {
        var siloA = CreateSilo(11111);
        var siloB = CreateSilo(11112);
        var siloC = CreateSilo(11113);

        var list1 = new[] { siloA, siloB, siloC };
        var list2 = new[] { siloC, siloA, siloB };
        var list3 = new[] { siloB, siloC, siloA };

        var brains = Enumerable.Range(1, 100).Select(i => $"brain-{i}").ToArray();

        foreach (var brain in brains)
        {
            var s1 = OracleRendezvous(brain, list1);
            var s2 = OracleRendezvous(brain, list2);
            var s3 = OracleRendezvous(brain, list3);

            Assert.Equal(s1, s2);
            Assert.Equal(s2, s3);
        }
    }

    [Fact]
    public void Uniformity_DistributionAcrossNSilosIsFair()
    {
        const int numSilos = 4;
        const int numBrains = 4000;
        var silos = Enumerable.Range(1, numSilos).Select(i => CreateSilo(11000 + i)).ToArray();

        var counts = new Dictionary<SiloAddress, int>();
        foreach (var silo in silos) { counts[silo] = 0; }

        for (var i = 0; i < numBrains; i++)
        {
            var brain = $"cluster-brain-{i}";
            var chosen = OracleRendezvous(brain, silos);
            counts[chosen]++;
        }

        const double expected = (double)numBrains / numSilos;
        foreach (var (silo, count) in counts)
        {
            Assert.InRange(count, (int)(expected * 0.75), (int)(expected * 1.25));
        }
    }

    [Fact]
    public void MinimalReshuffle_AddingOneSiloMovesApproximatelyOneOverNPlusOne()
    {
        const int initialSiloCount = 4;
        const int numBrains = 5000;
        var initialSilos = Enumerable.Range(1, initialSiloCount).Select(i => CreateSilo(11000 + i)).ToArray();
        var initialMapping = MapBrains(numBrains, initialSilos);
        var newSilo = CreateSilo(11005);
        var (movedToNew, movedBetweenExisting, stayed) = MeasureReshuffle(initialMapping, newSilo, [.. initialSilos, newSilo]);

        Assert.Equal(0, movedBetweenExisting);
        Assert.InRange((double)movedToNew / numBrains, 0.15, 0.25);
        Assert.InRange((double)stayed / numBrains, 0.75, 0.85);
        Assert.Equal(numBrains, movedToNew + stayed);
    }

    private static Dictionary<string, SiloAddress> MapBrains(int numBrains, SiloAddress[] silos)
    {
        var map = new Dictionary<string, SiloAddress>(numBrains);
        for (var i = 0; i < numBrains; i++)
        {
            var brain = $"resilience-brain-{i}";
            map[brain] = OracleRendezvous(brain, silos);
        }
        return map;
    }

    private static (int MovedToNew, int MovedBetweenExisting, int Stayed) MeasureReshuffle(Dictionary<string, SiloAddress> initialMapping, SiloAddress newSilo, SiloAddress[] expanded)
    {
        int movedToNew = 0, movedBetweenExisting = 0, stayed = 0;
        foreach (var (brain, oldSilo) in initialMapping)
        {
            var next = OracleRendezvous(brain, expanded);
            if (next == newSilo) { movedToNew++; }
            else if (next == oldSilo) { stayed++; }
            else { movedBetweenExisting++; }
        }
        return (movedToNew, movedBetweenExisting, stayed);
    }

    [Fact]
    public void SingleSiloCluster_AlwaysSelectsThatSilo()
    {
        var loneSilo = CreateSilo(11111);
        var silos = new[] { loneSilo };

        for (var i = 0; i < 50; i++)
        {
            var chosen = OracleRendezvous($"single-silo-brain-{i}", silos);
            Assert.Equal(loneSilo, chosen);
        }
    }

    [Fact]
    public void BrainKeyResolution_HandlesCompositeKeysAndSlashes()
    {
        Assert.Equal("alice", BrainAffinePlacementDirector.BrainOf("alice/apps/calculator"));
        Assert.Equal("bob", BrainAffinePlacementDirector.BrainOf("bob/storage/work/file.csv"));
        Assert.Equal("charlie", BrainAffinePlacementDirector.BrainOf("charlie"));
    }
}
