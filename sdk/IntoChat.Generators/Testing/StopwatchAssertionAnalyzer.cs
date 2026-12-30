using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace IntoChat.Generators.Testing;

/// <summary>
/// Flags wall-clock <c>Stopwatch.Elapsed*</c> assertions inside xUnit test methods and Reqnroll
/// <c>[Then]</c> steps to prevent CI timing flakes. Scoped strictly to compilations referencing
/// xUnit assertions and methods decorated with xUnit test attributes or Reqnroll <c>[Then]</c>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class StopwatchAssertionAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "ICTEST001";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: "Avoid wall-clock Stopwatch assertions in tests",
        messageFormat: "Do not assert on Stopwatch.{0} in test methods or Reqnroll [Then] steps; use deterministic signals or FakeTimeProvider instead",
        category: "Testing",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Wall-clock Stopwatch.Elapsed* assertions cause timing flakiness under CI load. Synchronize async workflows with TestSignalBarrier, AsyncCancellationTestHelper, or FakeTimeProvider.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        if (context is null)
        {
            return;
        }

        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(OnCompilationStart);
    }

    private static void OnCompilationStart(CompilationStartAnalysisContext compilationContext)
    {
        var compilation = compilationContext.Compilation;
        var stopwatchType = compilation.GetTypeByMetadataName("System.Diagnostics.Stopwatch");
        var assertType = compilation.GetTypeByMetadataName("Xunit.Assert");
        var factAttributeType = compilation.GetTypeByMetadataName("Xunit.FactAttribute");
        var thenAttributeType = compilation.GetTypeByMetadataName("Reqnroll.ThenAttribute");

        // Pure production assemblies do not reference xUnit Assert or test attributes.
        if (stopwatchType is null || assertType is null || (factAttributeType is null && thenAttributeType is null))
        {
            return;
        }

        compilationContext.RegisterSymbolStartAction(symbolStartContext =>
        {
            if (symbolStartContext.Symbol is not INamedTypeSymbol containingType)
            {
                return;
            }

            if (!HasAnyTestOrThenMethod(containingType, factAttributeType, thenAttributeType))
            {
                return;
            }

            var taintedMembers = new ConcurrentDictionary<ISymbol, string>(SymbolEqualityComparer.Default);
            var memberAssertChecks = new ConcurrentBag<(Location Location, ImmutableArray<ISymbol> ReferencedMembers)>();

            // Track any field/property on this type assigned from Stopwatch.Elapsed* or Stopwatch.GetElapsedTime(...)
            // across all methods (e.g., [When] step assigning _latencyMs, [Then] step asserting on _latencyMs).
            symbolStartContext.RegisterOperationAction(opContext =>
            {
                var assignment = (ISimpleAssignmentOperation)opContext.Operation;
                ISymbol? targetSymbol = assignment.Target switch
                {
                    IFieldReferenceOperation fieldRef => fieldRef.Field,
                    IPropertyReferenceOperation propRef => propRef.Property,
                    _ => null,
                };

                if (targetSymbol is null
                    || !SymbolEqualityComparer.Default.Equals(targetSymbol.ContainingType, containingType))
                {
                    return;
                }

                if (TryFindDirectStopwatchElapsedReference(assignment.Value, stopwatchType, out var memberName))
                {
                    _ = taintedMembers.TryAdd(targetSymbol, memberName);
                }
            }, OperationKind.SimpleAssignment);

            symbolStartContext.RegisterOperationBlockStartAction(blockContext =>
            {
                if (blockContext.OwningSymbol is not IMethodSymbol method
                    || !IsTestOrThenMethod(method, factAttributeType, thenAttributeType))
                {
                    return;
                }

                var taintedLocals = new Dictionary<ILocalSymbol, string>(SymbolEqualityComparer.Default);
                foreach (var block in blockContext.OperationBlocks)
                {
                    CollectTaintedLocals(block, stopwatchType, taintedLocals);
                }

                blockContext.RegisterOperationAction(opContext =>
                {
                    var invocation = (IInvocationOperation)opContext.Operation;
                    if (!SymbolEqualityComparer.Default.Equals(invocation.TargetMethod.ContainingType, assertType))
                    {
                        return;
                    }

                    ImmutableArray<ISymbol>.Builder? referencedMembers = null;
                    foreach (var argument in invocation.Arguments)
                    {
                        if (IsMessageParameter(argument))
                        {
                            continue;
                        }

                        if (TryFindImmediateStopwatchElapsedReference(
                            argument.Value,
                            stopwatchType,
                            taintedLocals,
                            out var memberName))
                        {
                            opContext.ReportDiagnostic(Diagnostic.Create(
                                Rule,
                                invocation.Syntax.GetLocation(),
                                memberName));
                            return;
                        }

                        CollectReferencedTypeMembers(argument.Value, containingType, ref referencedMembers);
                    }

                    if (referencedMembers is { Count: > 0 })
                    {
                        memberAssertChecks.Add((invocation.Syntax.GetLocation(), referencedMembers.ToImmutable()));
                    }
                }, OperationKind.Invocation);
            });

            symbolStartContext.RegisterSymbolEndAction(endContext =>
            {
                if (taintedMembers.IsEmpty || memberAssertChecks.IsEmpty)
                {
                    return;
                }

                foreach (var (location, referencedMembers) in memberAssertChecks)
                {
                    foreach (var member in referencedMembers)
                    {
                        if (taintedMembers.TryGetValue(member, out var stopwatchMember))
                        {
                            endContext.ReportDiagnostic(Diagnostic.Create(
                                Rule,
                                location,
                                stopwatchMember));
                            break;
                        }
                    }
                }
            });
        }, SymbolKind.NamedType);
    }

    private static bool HasAnyTestOrThenMethod(
        INamedTypeSymbol type,
        INamedTypeSymbol? factAttributeType,
        INamedTypeSymbol? thenAttributeType)
    {
        foreach (var member in type.GetMembers())
        {
            if (member is IMethodSymbol method && IsTestOrThenMethod(method, factAttributeType, thenAttributeType))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsTestOrThenMethod(
        IMethodSymbol method,
        INamedTypeSymbol? factAttributeType,
        INamedTypeSymbol? thenAttributeType)
    {
        foreach (var attribute in method.GetAttributes())
        {
            var attrClass = attribute.AttributeClass;
            if (attrClass is null)
            {
                continue;
            }

            if (factAttributeType is not null && DerivesFromOrEquals(attrClass, factAttributeType))
            {
                return true;
            }

            if (thenAttributeType is not null && DerivesFromOrEquals(attrClass, thenAttributeType))
            {
                return true;
            }
        }

        return false;
    }

    private static bool DerivesFromOrEquals(INamedTypeSymbol candidate, INamedTypeSymbol target)
    {
        for (var current = candidate; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, target))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsMessageParameter(IArgumentOperation argument)
    {
        var param = argument.Parameter;
        if (param is null || param.Type.SpecialType != SpecialType.System_String)
        {
            return false;
        }

        return param.Name.IndexOf("message", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static void CollectTaintedLocals(
        IOperation root,
        INamedTypeSymbol stopwatchType,
        Dictionary<ILocalSymbol, string> taintedLocals)
    {
        foreach (var op in root.DescendantsAndSelf())
        {
            if (op is IVariableDeclaratorOperation declarator
                && declarator.Initializer is { Value: var initValue }
                && TryFindDirectStopwatchElapsedReference(initValue, stopwatchType, out var initMember))
            {
                taintedLocals[declarator.Symbol] = initMember;
            }
            else if (op is ISimpleAssignmentOperation assignment
                && assignment.Target is ILocalReferenceOperation localRef
                && TryFindDirectStopwatchElapsedReference(assignment.Value, stopwatchType, out var assignMember))
            {
                taintedLocals[localRef.Local] = assignMember;
            }
        }
    }

    private static void CollectReferencedTypeMembers(
        IOperation root,
        INamedTypeSymbol containingType,
        ref ImmutableArray<ISymbol>.Builder? builder)
    {
        foreach (var op in root.DescendantsAndSelf())
        {
            ISymbol? member = op switch
            {
                IFieldReferenceOperation fieldRef when SymbolEqualityComparer.Default.Equals(fieldRef.Field.ContainingType, containingType) => fieldRef.Field,
                IPropertyReferenceOperation propRef when SymbolEqualityComparer.Default.Equals(propRef.Property.ContainingType, containingType) => propRef.Property,
                _ => null,
            };

            if (member is not null)
            {
                builder ??= ImmutableArray.CreateBuilder<ISymbol>();
                builder.Add(member);
            }
        }
    }

    private static bool TryFindImmediateStopwatchElapsedReference(
        IOperation root,
        INamedTypeSymbol stopwatchType,
        Dictionary<ILocalSymbol, string> taintedLocals,
        out string memberName)
    {
        foreach (var op in root.DescendantsAndSelf())
        {
            if (IsDirectStopwatchElapsedOp(op, stopwatchType, out memberName))
            {
                return true;
            }

            if (op is ILocalReferenceOperation localRef && taintedLocals.TryGetValue(localRef.Local, out memberName))
            {
                return true;
            }
        }

        memberName = string.Empty;
        return false;
    }

    private static bool TryFindDirectStopwatchElapsedReference(
        IOperation root,
        INamedTypeSymbol stopwatchType,
        out string memberName)
    {
        foreach (var op in root.DescendantsAndSelf())
        {
            if (IsDirectStopwatchElapsedOp(op, stopwatchType, out memberName))
            {
                return true;
            }
        }

        memberName = string.Empty;
        return false;
    }

    private static bool IsDirectStopwatchElapsedOp(
        IOperation op,
        INamedTypeSymbol stopwatchType,
        out string memberName)
    {
        if (op is IPropertyReferenceOperation propRef
            && SymbolEqualityComparer.Default.Equals(propRef.Property.ContainingType, stopwatchType)
            && propRef.Property.Name.StartsWith("Elapsed", StringComparison.Ordinal))
        {
            memberName = propRef.Property.Name;
            return true;
        }

        if (op is IInvocationOperation invoke
            && SymbolEqualityComparer.Default.Equals(invoke.TargetMethod.ContainingType, stopwatchType)
            && string.Equals(invoke.TargetMethod.Name, "GetElapsedTime", StringComparison.Ordinal))
        {
            memberName = invoke.TargetMethod.Name;
            return true;
        }

        memberName = string.Empty;
        return false;
    }
}
