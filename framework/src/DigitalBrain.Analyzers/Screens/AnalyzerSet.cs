using System.Collections.Immutable;
using DigitalBrain.Analyzers.Contracts;
using DigitalBrain.Analyzers.Hygiene;
using DigitalBrain.Analyzers.Log;
using DigitalBrain.Analyzers.Neurons;
using DigitalBrain.Analyzers.Reactions;
using DigitalBrain.Analyzers.Security;
using DigitalBrain.Analyzers.Synapses;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DigitalBrain.Analyzers.Screens;

public static class AnalyzerSet
{
    public static ImmutableArray<DiagnosticAnalyzer> All { get; } = ImmutableArray.Create<DiagnosticAnalyzer>(
        new ModuleShapeAnalyzer(),
        new OrleansAttributeAnalyzer(),
        new SignalLoopAnalyzer(),
        new EmptyCatchAnalyzer(),
        new UntypedJsonAnalyzer(),
        new SpecCommentAnalyzer(),
        new SuppressionAnalyzer(),
        new NullLoggerAnalyzer(),
        new ShareableContractAnalyzer(),
        new ReentrancyJustificationAnalyzer(),
        new CallCycleAnalyzer(),
        new BrainGetAnalyzer(),
        new BareInvariantAnalyzer(),
        new TurnContinuationAnalyzer(),
        new CustodyAndStatePathAnalyzer(),
        new ContextBoundaryAnalyzer(),
        new ZeroCommentsAnalyzer(),
        new FileLengthAnalyzer(),
        new MethodLengthAnalyzer(),
        new SealedTestClassAnalyzer(),
        new SuppressionAndEmptyCatchAnalyzer());

    public static ImmutableArray<DiagnosticAnalyzer> Synapses { get; } = ImmutableArray.Create<DiagnosticAnalyzer>(
        new SynapseShapeAnalyzer(),
        new StateLocalityAnalyzer(),
        new StatusStringAnalyzer(),
        new NoOnInSynapseAssemblyAnalyzer(),
        new BannedApiAnalyzer());
}
