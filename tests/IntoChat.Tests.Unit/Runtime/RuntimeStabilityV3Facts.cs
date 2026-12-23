using System.Reflection;
using System.Text.Json;
using IntoChat.Contracts;
using IntoChat.Modules.AI.Resonance.Application;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Modules.Mcp;
using Microsoft.Extensions.Logging;

namespace IntoChat.Tests.Unit.Runtime;

public sealed class RuntimeStabilityV3Facts
{
    [Fact]
    public void ExperienceIndexEntry_has_Orleans_GenerateSerializer_and_property_Ids()
    {
        var type = typeof(ExperienceIndexEntry);
        Assert.NotNull(type.GetCustomAttribute<GenerateSerializerAttribute>());

        var props = new[]
        {
            (nameof(ExperienceIndexEntry.Manifest), 0u),
            (nameof(ExperienceIndexEntry.CasHash), 1u),
            (nameof(ExperienceIndexEntry.Digest), 2u),
        };

        foreach (var (name, expectedId) in props)
        {
            var prop = type.GetProperty(name);
            Assert.NotNull(prop);
            var idAttr = prop!.GetCustomAttribute<IdAttribute>();
            Assert.NotNull(idAttr);
            Assert.Equal(expectedId, idAttr!.Id);
        }
    }

    [Fact]
    public void ToolResultJson_wraps_plain_text_without_warning_logs()
    {
        var logger = new RecordingLogger();
        var element = ToolResultJson.From("Status: OK — completed cleanly.", logger);

        Assert.Equal(JsonValueKind.Object, element.ValueKind);
        Assert.Equal("Status: OK — completed cleanly.", element.GetProperty("result").GetString());
        Assert.DoesNotContain(logger.Levels, static level => level >= LogLevel.Warning);
    }

    [Fact]
    public void ToolResultJson_parses_valid_json_without_wrapping()
    {
        var logger = new RecordingLogger();
        var element = ToolResultJson.From("{\"ok\":true,\"count\":3}", logger);

        Assert.Equal(JsonValueKind.Object, element.ValueKind);
        Assert.True(element.GetProperty("ok").GetBoolean());
        Assert.Equal(3, element.GetProperty("count").GetInt32());
        Assert.Empty(logger.Levels);
    }

    [Theory]
    [InlineData("The SSL connection could not be established, see inner exception.", true)]
    [InlineData("System.Security.Authentication.AuthenticationException: The remote certificate is invalid.", true)]
    [InlineData("Connection refused", true)]
    [InlineData("NullReferenceException in user script", false)]
    [InlineData("", false)]
    public void BehaviorHostNeuron_classifies_transient_ssl_and_transport_errors(string message, bool expected)
    {
        Assert.Equal(expected, BehaviorCompilationService.IsTransientTransportError(message));
    }

    [Fact]
    public void Resonance_and_BrainMind_wire_methods_are_marked_Interleaves()
    {
        var mindMethods = typeof(IBrainMind).GetMethods(BindingFlags.Public | BindingFlags.Instance);
        Assert.NotEmpty(mindMethods);
        foreach (var method in mindMethods)
        {
            Assert.NotNull(method.GetCustomAttribute<Orleans.Concurrency.AlwaysInterleaveAttribute>());
        }

        var resonanceType = typeof(ResonanceFieldNeuron);
        foreach (var name in new[]
        {
            nameof(ResonanceFieldNeuron.EvaluateTurn),
            nameof(ResonanceFieldNeuron.PrepareTurn),
            nameof(ResonanceFieldNeuron.Snapshot),
            nameof(ResonanceFieldNeuron.IngestSource),
            nameof(ResonanceFieldNeuron.StartProjectXRay),
            nameof(ResonanceFieldNeuron.Consolidate),
        })
        {
            var method = resonanceType.GetMethod(name);
            Assert.NotNull(method);
            Assert.NotNull(method!.GetCustomAttribute<Orleans.Concurrency.AlwaysInterleaveAttribute>());
        }
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<LogLevel> Levels { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Levels.Add(logLevel);
        }
    }
}
