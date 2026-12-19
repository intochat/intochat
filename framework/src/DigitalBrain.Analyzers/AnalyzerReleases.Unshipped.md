; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
DB0001 | DigitalBrain | Error | Module class needs [Module] and a public static ModuleManifest Manifest
DB0003 | DigitalBrain | Warning | Orleans attribute on a DigitalBrain identity type
DB0013 | DigitalBrain | Error | Signal loop inside a Neuron or App
DB0022 | DigitalBrain.Screens | Error | Empty or swallow-only catch
DB0025 | DigitalBrain.Screens | Warning | Hand-written JSON
DB0027 | DigitalBrain.Screens | Error | Missing spec file
DB0028 | DigitalBrain.Screens | Error | Suppressing a DigitalBrain rule
DB0030 | DigitalBrain | Error | Direct NullLogger usage drops production telemetry
DB0031 | DigitalBrain | Error | Cross-brain contract interface requires [Shareable]
DB0032 | DigitalBrain | Error | Neuron reentrancy requires explicit Justification
DB0033 | DigitalBrain | Error | Synchronous contract call cycle detected
DB0034 | DigitalBrain | Error | IBrain.Get<T> and IBrain.On<T> require valid contract or signal types
DB0040 | DigitalBrain | Disabled | Bare exception for an invariant inside a neuron or app
DB0041 | DigitalBrain | Error | Synapse signature outside reaction, view
DB0042 | DigitalBrain | Error | Synapse state declared in another assembly
DB0043 | DigitalBrain | Warning | Synapse state carries a status-like member
DB0044 | DigitalBrain | Error | [On] reaction in a synapse assembly
DB0045 | DigitalBrain | Error | Banned API in a synapse assembly
DB0050 | DigitalBrain | Error | ConfigureAwait(false) inside a neuron turn
DB0052 | DigitalBrain | Error | Raw KeyFileMachineKeyProtector or unguarded temporary path in custody or secret sealer
DB0053 | DigitalBrain | Error | Context names an implementation type of a context the DAG does not allow
DB0060 | DigitalBrain | Warning | Hand-written comments are disallowed
DB0061 | DigitalBrain | Warning | Source file exceeds 250 lines
DB0062 | DigitalBrain | Warning | Method exceeds 30 lines
DB0063 | DigitalBrain | Warning | Test class must be sealed
DB0064 | DigitalBrain | Warning | Pragma warning disable or empty catch block
