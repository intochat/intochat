using System.Threading.Tasks;
using DigitalBrain.Analyzers.Log;
using Microsoft.CodeAnalysis;

namespace DigitalBrain.Analyzers.Tests.Unit.Log;

public sealed class NullLoggerAnalyzerFacts
{
    private const string LoggingStubs = """
        namespace Microsoft.Extensions.Logging
        {
            public interface ILogger
            {
                void Log(string message);
                System.IDisposable? BeginScope<TState>(TState state) where TState : notnull;
            }
            public interface ILogger<out TCategoryName> : ILogger { }
            public interface ILoggerFactory
            {
                ILogger CreateLogger(string categoryName);
            }
            public static class LoggerExtensions
            {
                public static void LogWarning(this ILogger logger, System.Exception? exception, string? message, params object?[] args) { }
                public static void LogInformation(this ILogger logger, string? message, params object?[] args) { }
                public static void LogDebug(this ILogger logger, System.Exception? exception, string? message) { }
            }
        }
        namespace Microsoft.Extensions.Logging.Abstractions
        {
            public sealed class NullLogger : Microsoft.Extensions.Logging.ILogger
            {
                public static NullLogger Instance { get; } = new();
                public void Log(string message) { }
                public System.IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            }
            public sealed class NullLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
            {
                public static NullLogger<T> Instance { get; } = new();
                public void Log(string message) { }
                public System.IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            }
            public sealed class NullLoggerFactory : Microsoft.Extensions.Logging.ILoggerFactory
            {
                public static readonly NullLoggerFactory Instance = new();
                public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => NullLogger.Instance;
            }
        }
        namespace DigitalBrain.Log
        {
            public static class Swallow
            {
                public static void LogSwallowed(this Microsoft.Extensions.Logging.ILogger logger, System.Exception exception, string what) { }
                public static System.Threading.Tasks.Task TryAsync(System.Func<System.Threading.Tasks.Task> work, Microsoft.Extensions.Logging.ILogger logger, string what)
                    => System.Threading.Tasks.Task.CompletedTask;
            }
        }
        """;

    private static Task Diagnostics(string source, string? assemblyName = null)
    {
        var test = Verify<NullLoggerAnalyzer>.Create(source);
        test.TestState.Sources.Add(("LoggingStubs.cs", LoggingStubs));
        if (assemblyName is not null)
        {
            test.SolutionTransforms.Add((solution, projectId) =>
                solution.GetProject(projectId)!.WithAssemblyName(assemblyName).Solution);
        }
        return test.RunAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public void IsAnErrorEnabledByDefault()
    {
        Assert.Equal("DB0030", Rules.DirectNullLogger.Id);
        Assert.Equal(DiagnosticSeverity.Error, Rules.DirectNullLogger.DefaultSeverity);
        Assert.True(Rules.DirectNullLogger.IsEnabledByDefault);
    }

    [Fact]
    public Task ReportsDirectNullLoggerInvocationsAndHardcodedMembers() => Diagnostics("""
        using System;
        using System.Threading.Tasks;
        using DigitalBrain.Log;
        using Microsoft.Extensions.Logging;
        using Microsoft.Extensions.Logging.Abstractions;

        public sealed class ProductionService
        {
            private static readonly ILogger HardcodedStatic = {|DB0030:NullLogger.Instance|};
            private ILogger HardcodedProp => {|DB0030:NullLogger<ProductionService>.Instance|};
            private ILogger AutoProp { get; } = {|DB0030:NullLogger<ProductionService>.Instance|};

            public async Task Run(Exception ex)
            {
                {|DB0030:NullLogger.Instance|}.LogSwallowed(ex, "op");
                {|DB0030:NullLogger<ProductionService>.Instance|}.LogWarning(ex, "warn");
                Swallow.LogSwallowed({|DB0030:NullLogger<ProductionService>.Instance|}, ex, "static call");
                await Swallow.TryAsync(() => Task.CompletedTask, {|DB0030:NullLogger.Instance|}, "try");
                {|DB0030:NullLoggerFactory.Instance.CreateLogger("cat")|}.LogInformation("dropped");
                var local = {|DB0030:NullLogger.Instance|};
                local.LogSwallowed(ex, "via local");
            }
        }
        """);

    [Fact]
    public Task AllowsNullCoalescingFallbacksAtLibraryBoundaries() => Diagnostics("""
        using System;
        using DigitalBrain.Log;
        using Microsoft.Extensions.Logging;
        using Microsoft.Extensions.Logging.Abstractions;

        public sealed class BoundaryHelper(ILogger<BoundaryHelper>? logger = null)
        {
            private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<BoundaryHelper>.Instance;

            public static void Run(Exception ex, ILogger? log = null)
            {
                var effective = log ?? NullLogger.Instance;
                effective.LogSwallowed(ex, "allowed boundary fallback");
                (log ?? NullLogger.Instance).LogWarning(ex, "inline coalesce allowed");
            }
        }
        """);

    [Fact]
    public Task SkipsTestProjects() => Diagnostics("""
        using System;
        using DigitalBrain.Log;
        using Microsoft.Extensions.Logging.Abstractions;

        public sealed class SomeUnitFacts
        {
            public void PassesNullLoggerInTest()
            {
                NullLogger.Instance.LogSwallowed(new Exception(), "unit test");
            }
        }
        """, assemblyName: "Sample.Tests.Unit");
}
