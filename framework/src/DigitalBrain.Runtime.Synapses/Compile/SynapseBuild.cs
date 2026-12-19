using DigitalBrain.Units;

namespace DigitalBrain.Runtime.Synapses;

public sealed record SynapseBuild(bool Success, IReadOnlyList<SynapseDiagnostic> Diagnostics, byte[] Assembly, byte[] Symbols, string Hash, string AssemblyName, string ContractAbiHash = "");
