using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace DigitalBrain.Analyzers.Log;

/// <summary>
/// DB0030: bans direct <c>NullLogger.Instance</c> / <c>NullLogger&lt;T&gt;.Instance</c> logging invocations
/// and unconditional <c>NullLogger</c> field/property assignments outside test projects.
/// Coalescing fallbacks (<c>logger ?? NullLogger&lt;T&gt;.Instance</c> or conditional ternaries) remain allowed at library boundaries.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NullLoggerAnalyzer : DiagnosticAnalyzer
{
    private const string NullLoggerMetadataName = "Microsoft.Extensions.Logging.Abstractions.NullLogger";
    private const string GenericNullLoggerMetadataName = "Microsoft.Extensions.Logging.Abstractions.NullLogger`1";
    private const string NullLoggerFactoryMetadataName = "Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory";

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rules.DirectNullLogger);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (TestProjectExclusion.IsTestProject(start.Compilation, start.Options))
            {
                return;
            }

            start.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
            start.RegisterOperationAction(AnalyzeFieldInitializer, OperationKind.FieldInitializer);
            start.RegisterOperationAction(AnalyzePropertyInitializer, OperationKind.PropertyInitializer);
            start.RegisterOperationAction(AnalyzeVariableDeclarator, OperationKind.VariableDeclarator);
            start.RegisterOperationAction(AnalyzeSimpleAssignment, OperationKind.SimpleAssignment);
            start.RegisterOperationAction(AnalyzeMethodBody, OperationKind.MethodBody, OperationKind.Block);
        });
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var method = invocation.TargetMethod;

        if (invocation.Instance is not null && IsDirectNullLoggerValue(invocation.Instance))
        {
            if (IsLoggingMethod(method))
            {
                Report(context, invocation.Instance.Syntax.GetLocation());
                return;
            }
        }

        if (!IsLoggingMethod(method))
        {
            return;
        }

        foreach (var argument in invocation.Arguments)
        {
            if (IsDirectNullLoggerValue(argument.Value))
            {
                Report(context, argument.Value.Syntax.GetLocation());
                return;
            }
        }
    }

    private static void AnalyzeFieldInitializer(OperationAnalysisContext context)
    {
        var initializer = (IFieldInitializerOperation)context.Operation;
        if (IsDirectNullLoggerValue(initializer.Value))
        {
            Report(context, initializer.Value.Syntax.GetLocation());
        }
    }

    private static void AnalyzePropertyInitializer(OperationAnalysisContext context)
    {
        var initializer = (IPropertyInitializerOperation)context.Operation;
        if (IsDirectNullLoggerValue(initializer.Value))
        {
            Report(context, initializer.Value.Syntax.GetLocation());
        }
    }

    private static void AnalyzeVariableDeclarator(OperationAnalysisContext context)
    {
        var declarator = (IVariableDeclaratorOperation)context.Operation;
        if (declarator.Initializer is { Value: { } value } && IsDirectNullLoggerValue(value))
        {
            Report(context, value.Syntax.GetLocation());
        }
    }

    private static void AnalyzeSimpleAssignment(OperationAnalysisContext context)
    {
        var assignment = (ISimpleAssignmentOperation)context.Operation;
        if (IsDirectNullLoggerValue(assignment.Value))
        {
            Report(context, assignment.Value.Syntax.GetLocation());
        }
    }

    private static void AnalyzeMethodBody(OperationAnalysisContext context)
    {
        if (context.ContainingSymbol is not IMethodSymbol { MethodKind: MethodKind.PropertyGet } getter)
        {
            return;
        }

        if (!IsLoggerType(getter.ReturnType))
        {
            return;
        }

        foreach (var child in context.Operation.ChildOperations)
        {
            if (child is IReturnOperation { ReturnedValue: { } returned } && IsDirectNullLoggerValue(returned))
            {
                Report(context, returned.Syntax.GetLocation());
            }
        }
    }

    private static bool IsLoggingMethod(IMethodSymbol method)
    {
        var containing = Rules.FullName(method.ContainingType?.OriginalDefinition);
        if (containing == "DigitalBrain.Log.Swallow")
        {
            return true;
        }

        if (containing is "Microsoft.Extensions.Logging.ILogger"
            or "Microsoft.Extensions.Logging.LoggerExtensions")
        {
            return method.Name.StartsWith("Log", StringComparison.Ordinal) || method.Name == "BeginScope";
        }

        if (IsNullLoggerType(method.ContainingType))
        {
            return method.Name.StartsWith("Log", StringComparison.Ordinal) || method.Name == "BeginScope";
        }

        return false;
    }

    private static bool IsLoggerType(ITypeSymbol? type)
    {
        var name = Rules.FullName((type as INamedTypeSymbol)?.OriginalDefinition);
        return name is "Microsoft.Extensions.Logging.ILogger"
            or "Microsoft.Extensions.Logging.ILogger`1"
            || IsNullLoggerType(type as INamedTypeSymbol);
    }

    private static bool IsDirectNullLoggerValue(IOperation? operation)
    {
        while (operation is IConversionOperation { Operand: var operand })
        {
            operation = operand;
        }

        if (operation is null)
        {
            return false;
        }

        // NullLogger.Instance (property) or NullLogger<T>.Instance (static readonly field)
        if (operation is IPropertyReferenceOperation prop && prop.Property.Name == "Instance" && IsNullLoggerType(prop.Property.ContainingType))
        {
            return true;
        }

        if (operation is IFieldReferenceOperation field && field.Field.Name == "Instance" && IsNullLoggerType(field.Field.ContainingType))
        {
            return true;
        }

        // new NullLogger<T>()
        if (operation is IObjectCreationOperation creation && IsNullLoggerType(creation.Type as INamedTypeSymbol))
        {
            return true;
        }

        // NullLoggerFactory.Instance.CreateLogger(...)
        if (operation is IInvocationOperation { TargetMethod.Name: "CreateLogger", Instance: { } factoryInstance })
        {
            var unwrapped = UnwrapConversion(factoryInstance);
            var factoryType = unwrapped switch
            {
                IPropertyReferenceOperation { Property.Name: "Instance" } p => p.Property.ContainingType,
                IFieldReferenceOperation { Field.Name: "Instance" } f => f.Field.ContainingType,
                _ => null,
            };
            if (Rules.FullName(factoryType?.OriginalDefinition) == NullLoggerFactoryMetadataName)
            {
                return true;
            }
        }

        return false;
    }

    private static IOperation? UnwrapConversion(IOperation? operation)
    {
        while (operation is IConversionOperation { Operand: var operand })
        {
            operation = operand;
        }
        return operation;
    }

    private static bool IsNullLoggerType(INamedTypeSymbol? type)
    {
        var fullName = Rules.FullName(type?.OriginalDefinition);
        return fullName is NullLoggerMetadataName or GenericNullLoggerMetadataName;
    }

    private static void Report(OperationAnalysisContext context, Location location)
    {
        var containingType = context.ContainingSymbol?.ContainingType;
        if (IsNullLoggerType(containingType) || Rules.FullName(containingType?.OriginalDefinition) == NullLoggerFactoryMetadataName)
        {
            return;
        }

        var owner = containingType?.Name ?? context.ContainingSymbol?.Name ?? "unknown";
        context.ReportDiagnostic(Diagnostic.Create(Rules.DirectNullLogger, location, owner));
    }
}
