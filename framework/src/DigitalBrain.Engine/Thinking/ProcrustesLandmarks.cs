namespace DigitalBrain.Engine.Thinking;

public static class ProcrustesLandmarks
{
    public const int CanonicalDimensions = 384;
    public const int LandmarkCount = 128;

    public static IReadOnlyList<string> V1 { get; } =
    [
        "Two waves interfere constructively when their phases align.",
        "Measure the temperature gradient across the metal boundary.",
        "Compare the structural difference between two immutable snapshots.",
        "Compute the shortest path through a weighted directed graph.",
        "Separate high-frequency edges from a smooth uniform background.",
        "Verify cryptographic hash integrity before storing a block.",
        "Archive the timestamped observation with its environmental context.",
        "Cancel the previous constraint and apply the new threshold.",
        "Group recurring co-activated elements into a higher-level pattern.",
        "Suppress noisy hub connections that fire on unrelated inputs.",
        "Align heterogeneous vector subspaces using orthogonal landmarks.",
        "Consolidate verified inference rules while pruning stale links.",
        "Detect anomalous vibration in the rotating mechanical assembly.",
        "Schedule recurring background consolidation during idle cycles.",
        "Translate structured data between two independent schemas.",
        "Evaluate a pure deterministic rule against local context bindings.",
        "Track causal dependencies across sequential transformation steps.",
        "Normalize vectors onto the unit hypersphere before dot product.",
        "Estimate fractal dimension across multiple spatial scales.",
        "Restore system state from an earlier content-addressed checkpoint.",
        "Filter incoming signals by spectral energy and semantic proximity.",
        "Identify callers and dependents of a named symbol in source text.",
        "Transcribe spoken audio segments into timestamped text entries.",
        "Balance resource allocation under bounded thermal and memory budgets.",
        "Solve the elliptic partial differential equation with Dirichlet boundaries.",
        "Integrate the symplectic Hamiltonian system to conserve total energy.",
        "Factor a symmetric positive-definite matrix using Cholesky decomposition.",
        "Approximate the integral using adaptive Gauss-Kronrod quadrature.",
        "Prove convergence of the Cauchy sequence in a complete metric space.",
        "Compute eigenvalues and orthonormal eigenvectors of a Hermitian operator.",
        "Bound the generalization error with Rademacher complexity inequalities.",
        "Minimize the convex objective subject to affine equality constraints.",
        "Transform the time-domain signal into frequency bins via Fourier analysis.",
        "Project the residual onto the orthogonal complement of the Krylov subspace.",
        "Estimate posterior distributions by Markov chain Monte Carlo sampling.",
        "Apply Stokes theorem to relate surface curl to boundary circulation.",
        "Linearize the nonlinear dynamical system around its hyperbolic fixed point.",
        "Propagate uncertainty through the Jacobian of a differentiable map.",
        "Compute the Wasserstein distance between two empirical probability measures.",
        "Decompose a tensor into rank-one outer products with alternating least squares.",
        "Model viscous incompressible flow with the Navier-Stokes momentum equations.",
        "Calculate radiative heat transfer across a vacuum gap between grey bodies.",
        "Track phase transitions in a ferromagnetic Ising lattice near criticality.",
        "Solve the Schrödinger equation for a particle in an anharmonic potential.",
        "Derive the dispersion relation for acoustic phonons in a crystal lattice.",
        "Measure magnetic flux quantization inside a superconducting loop.",
        "Simulate elastic wave propagation through an anisotropic layered medium.",
        "Evaluate gravitational lensing deflection near a massive compact object.",
        "Compute chemical equilibrium constants from Gibbs free energy differences.",
        "Model reaction-diffusion fronts forming stationary Turing spatial patterns.",
        "Analyze turbulent boundary layer separation over a swept airfoil.",
        "Quantify decoherence rates of a superconducting qubit coupled to phonons.",
        "Estimate seismic attenuation along crustal fault zones from waveforms.",
        "Calculate osmotic pressure across a semipermeable biological membrane.",
        "Track Brownian motion diffusion coefficients from mean squared displacement.",
        "Derive Maxwell equations in covariant electromagnetic tensor form.",
        "Replicate write-ahead log entries across a Raft consensus quorum.",
        "Isolate concurrent database transactions with serializable snapshot isolation.",
        "Compact immutable sorted string tables during background LSM merges.",
        "Route gRPC requests through a circuit breaker with exponential backoff.",
        "Pin hot memory pages to NUMA-local nodes to avoid interconnect latency.",
        "Verify zero-copy ring buffer alignment across producer and consumer threads.",
        "Enforce least-privilege capability tokens at every microservice boundary.",
        "Drain active connections gracefully before rolling out a binary upgrade.",
        "Detect lock contention hotspots using hardware performance counter profiles.",
        "Shard time-series telemetry by tenant identifier and hourly time bucket.",
        "Validate schema evolution compatibility before publishing a contract version.",
        "Reconstruct distributed request traces from W3C traceparent headers.",
        "Throttle bursty ingress traffic using a hierarchical token bucket limiter.",
        "Quarantine flaky integration tests without blocking deterministic builds.",
        "Precompile native ahead-of-time binaries with strict trimming invariants.",
        "Audit cryptographic key rotation schedules across hardware security modules.",
        "If the pressure exceeds the safety valve limit, then the vent opens.",
        "Because the upstream cache was invalidated, latency spiked temporarily.",
        "Removing the catalyst stops the exothermic reaction from accelerating.",
        "Neither the primary link nor the backup relay received the heartbeat.",
        "Although the sensor reported zero flow, the pump remained energized.",
        "Unless the checksum matches, reject the incoming archive immediately.",
        "The outage was caused by an expired certificate rather than hardware failure.",
        "Increasing the damping ratio prevents sustained oscillation after a step input.",
        "Not every correlated variable exerts a direct causal effect on the outcome.",
        "When the cooling fan fails, thermal throttling reduces clock frequency.",
        "Skipping the validation step would allow malformed packets to corrupt state.",
        "Only if all preconditions hold may the state machine transition forward.",
        "The hypothesis was falsified when the controlled experiment yielded null results.",
        "Without sufficient training diversity, the classifier overfits to spurious cues.",
        "Delaying maintenance increases the probability of catastrophic bearing wear.",
        "Reversing the polarity immediately halts the actuator and retracts the arm.",
        "Every prime number greater than two is an odd integer.",
        "If proposition A implies B and B implies C, then A implies C.",
        "A statement and its negation cannot both be true in classical logic.",
        "There exists a counterexample that disproves the universal quantification.",
        "Two sets are equal if and only if they contain the exact same elements.",
        "By mathematical induction, the recurrence identity holds for all natural numbers.",
        "Assume the contrary to derive a contradiction from the stated axioms.",
        "The contrapositive of an implication is logically equivalent to the original.",
        "A finite state automaton accepts a language if and only if it is regular.",
        "Every bounded monotone sequence of real numbers converges to a finite limit.",
        "If a function is differentiable at a point, it is necessarily continuous there.",
        "No algorithm can decide the halting problem for all arbitrary programs.",
        "Equivalence relations partition their underlying domain into disjoint classes.",
        "A binary relation is a partial order when reflexive, antisymmetric, and transitive.",
        "The intersection of any collection of closed sets remains a closed set.",
        "Every vector space over a field possesses a linearly independent basis.",
        "Boil fresh water in a kettle before pouring it over loose tea leaves.",
        "Check the weather forecast and pack an umbrella before walking to work.",
        "Lock the front door and turn off the kitchen lights before going to sleep.",
        "Rinse the vegetables thoroughly under cold water and slice them evenly.",
        "Back up important photographs to an encrypted external drive every month.",
        "Stretch your shoulders and take a short walk after sitting for an hour.",
        "Label each storage box clearly before stacking it on the garage shelf.",
        "Replace the worn bicycle brake pads before riding down a steep hill.",
        "Set a reminder on the calendar to renew the vehicle registration early.",
        "Sort recyclable paper, glass, and aluminum into separate collection bins.",
        "Measure the doorway width carefully before ordering a new wooden desk.",
        "Water the indoor plants lightly when the top layer of soil feels dry.",
        "Review the monthly budget statement and cancel any unused subscriptions.",
        "Charge the portable battery pack fully the evening before a long flight.",
        "Clean the coffee grinder burrs with a dry brush to remove stale grounds.",
        "Write a concise summary of action items immediately after the team meeting.",
        "Adjust the monitor height so the top edge sits near eye level.",
        "Keep a spare flashlight and fresh batteries in an accessible hallway drawer.",
        "Compare unit prices on grocery labels before choosing the larger package.",
        "Allow freshly painted trim to cure completely before closing the window.",
        "Verify the shipping address twice before confirming an online purchase.",
        "Store perishable leftovers in airtight containers inside the refrigerator.",
        "Test the smoke detector alarm button at the start of every season.",
        "Organize loose cables under the desk with reusable hook-and-loop straps.",
    ];

    public static float[] ReferenceBasis384 { get; } = BuildReferenceBasis384();

    private static float[] BuildReferenceBasis384()
    {
        var basis = new float[LandmarkCount * CanonicalDimensions];
        var state = 0x50524F4352555354UL;
        for (var i = 0; i < basis.Length; i++)
        {
            state = NextSplitMix64(state);
            basis[i] = ((state >> 40) / 16777216.0f) - 0.5f;
        }
        OrthogonalizeRows(basis);
        return basis;
    }

    private static void OrthogonalizeRows(float[] basis)
    {
        for (var r = 0; r < LandmarkCount; r++)
        {
            var row = basis.AsSpan(r * CanonicalDimensions, CanonicalDimensions);
            for (var prev = 0; prev < r; prev++)
            {
                var prevRow = basis.AsSpan(prev * CanonicalDimensions, CanonicalDimensions);
                var dot = VectorMath.Dot(row, prevRow);
                for (var d = 0; d < CanonicalDimensions; d++) { row[d] -= dot * prevRow[d]; }
            }
            VectorMath.NormalizeInPlace(row);
        }
    }

    private static ulong NextSplitMix64(ulong z)
    {
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
