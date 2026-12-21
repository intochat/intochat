using Orleans.Placement;
using Orleans.Runtime.Placement;

namespace DigitalBrain.Runtime.Orleans.Placement;

[Serializable, GenerateSerializer, Immutable, SuppressReferenceTracking, Alias("digitalbrain.brain-affine-placement")]
public sealed class BrainAffinePlacementStrategy : PlacementStrategy;

[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class BrainAffinePlacementAttribute() : PlacementAttribute(new BrainAffinePlacementStrategy());

public sealed class BrainAffinePlacementDirector : IPlacementDirector
{
    public Task<SiloAddress> OnAddActivation(PlacementStrategy strategy, PlacementTarget target, IPlacementContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var silos = context.GetCompatibleSilos(target);
        if (silos.Length == 0) { throw new OrleansException($"No silo can host {target.GrainIdentity}."); }
        if (silos.Length == 1) { return Task.FromResult(silos[0]); }

        var brain = BrainOf(target.GrainIdentity.Key.ToString() ?? string.Empty);
        return Task.FromResult(SelectTargetSilo(brain, silos));
    }

    public static string BrainOf(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var slash = key.IndexOf('/', StringComparison.Ordinal);
        return slash < 0 ? key : key[..slash];
    }

    public static ulong ComputeWeight(string brainId, string siloAddress)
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

    private static SiloAddress SelectTargetSilo(string brain, SiloAddress[] silos)
    {
        var bestSilo = silos[0];
        var highestWeight = ComputeWeight(brain, silos[0].ToParsableString());
        for (var i = 1; i < silos.Length; i++)
        {
            var weight = ComputeWeight(brain, silos[i].ToParsableString());
            if (weight > highestWeight)
            {
                highestWeight = weight;
                bestSilo = silos[i];
            }
        }

        return bestSilo;
    }
}
