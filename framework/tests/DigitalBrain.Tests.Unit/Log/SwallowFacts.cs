using DigitalBrain.Log;
using DigitalBrain.Neurons;
using DigitalBrain.Tests.Unit.Neurons;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DigitalBrain.Tests.Unit.Log;

public sealed class SwallowFacts
{
    private sealed class RecordingLogger : ILogger
    {
        public List<(LogLevel Level, Exception? Exception, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, exception, formatter(state, exception)));
    }

    private sealed class RecordingLoggerFactory(RecordingLogger logger) : ILoggerFactory
    {
        public string? LastCategory { get; private set; }
        public void AddProvider(ILoggerProvider provider) { }

        public ILogger CreateLogger(string categoryName)
        {
            LastCategory = categoryName;
            return logger;
        }

        public void Dispose() { }
    }

    private sealed class LoggerServiceProvider(object? factory) : IServiceProvider
    {
        public object? GetService(Type serviceType)
            => serviceType == typeof(ILoggerFactory) ? factory : null;
    }

    private sealed class ThrowingServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => throw new NotSupportedException("No services wired.");
    }

    [Fact]
    public void LogSwallowed_emits_at_warning_level_with_exception_and_context()
    {
        var logger = new RecordingLogger();
        var error = new InvalidOperationException("boom");

        logger.LogSwallowed(error, "cleanup failed");

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Same(error, entry.Exception);
        Assert.Contains("cleanup failed", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LogSwallowed_accepts_null_logger_instance_and_rejects_null()
    {
        var error = new InvalidOperationException("boom");

        NullLogger.Instance.LogSwallowed(error, "cleanup failed");
        Assert.Throws<ArgumentNullException>(() => ((ILogger)null!).LogSwallowed(error, "cleanup failed"));
    }

    [Fact]
    public void LogSwallowed_accepts_generic_null_logger()
    {
        var error = new InvalidOperationException("boom");

        NullLogger<SwallowFacts>.Instance.LogSwallowed(error, "cleanup failed");
    }

    [Fact]
    public async Task TryAsync_accepts_null_logger_and_rejects_null_before_running_work()
    {
        var ran = false;

        await Assert.ThrowsAsync<ArgumentNullException>(() => Swallow.TryAsync(() =>
        {
            ran = true;
            return Task.CompletedTask;
        }, null!, "op"));

        Assert.False(ran);

        await Swallow.TryAsync(() =>
        {
            ran = true;
            return Task.CompletedTask;
        }, NullLogger.Instance, "op");

        Assert.True(ran);
    }

    [Fact]
    public void NeuronServices_resolves_generic_logger_from_host_factory_when_available()
    {
        var recording = new RecordingLogger();
        var factory = new RecordingLoggerFactory(recording);
        var services = new NeuronServices(new LoggerServiceProvider(factory), new(new BrainId("b"), "test", "k"), []);

        var logger = services.GetService(typeof(ILogger<SwallowFacts>)) as ILogger<SwallowFacts>;

        Assert.NotNull(logger);
        logger.LogSwallowed(new InvalidOperationException("err"), "custom failure");

        Assert.Equal(typeof(SwallowFacts).FullName, factory.LastCategory);
        Assert.Single(recording.Entries);
    }

    [Fact]
    public void NeuronServices_falls_back_to_null_logger_when_host_has_no_factory()
    {
        var withoutFactory = new NeuronServices(new LoggerServiceProvider(null), new(new BrainId("b"), "test", "k"), []);
        var logger = withoutFactory.GetService(typeof(ILogger<SwallowFacts>)) as ILogger<SwallowFacts>;
        Assert.Same(NullLogger<SwallowFacts>.Instance, logger);

        var throwing = new NeuronServices(new ThrowingServiceProvider(), new(new BrainId("b"), "test", "k"), []);
        Assert.Throws<NotSupportedException>(() => throwing.GetService(typeof(ILogger<SwallowFacts>)));
    }
}
