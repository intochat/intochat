namespace DigitalBrain.Units;

/// <summary>
/// Rebuilds a stale unit deployment from its durable C# source against the current contract ABI and proposes the fresh
/// build through the deployment aggregate. Implemented by the synapse compiler host; the resolver never compiles itself.
/// </summary>
public interface IUnitSourceRebuilder
{
    /// <summary>
    /// Recompiles the stored source of <paramref name="sourceKey"/> for <paramref name="brain"/> and proposes the fresh
    /// build. Returns true when a fresh build was deployed or staged for the requested source.
    /// </summary>
    Task<bool> Rebuild(BrainId brain, string sourceKey, CancellationToken ct = default);
}
