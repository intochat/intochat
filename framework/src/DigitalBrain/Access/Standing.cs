namespace DigitalBrain.Access;

/// <summary>
/// The relation of the human behind a call (<see cref="Caller.For"/>) to <see cref="Caller.Brain"/>. Computed at the edge from
/// the membership the edge already reads, recomputed at every edge and never accepted from outside the cluster. The kernel,
/// the scheduler and a module act for nobody and stand at <see cref="None"/>.
/// </summary>
public enum Standing
{
    /// <summary>No standing was proven at the edge for this brain (also the kernel, the scheduler and modules).</summary>
    None = 0,

    /// <summary>The human behind the call is the brain's owner.</summary>
    Owner = 1,

    /// <summary>The human behind the call is a person the brain was shared with.</summary>
    Member = 2,

    /// <summary>A guest session on its own ephemeral brain.</summary>
    Guest = 3,

    /// <summary>A person of another brain. Reserved: no edge proves it yet (the cross-cloud relay mints at <see cref="None"/>).</summary>
    Foreign = 4,
}
