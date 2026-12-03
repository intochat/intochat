using System.Globalization;
using Reqnroll;

namespace DigitalBrain.Testing.Bdd;

/// <summary>Shared Reqnroll step definitions for <see cref="TestOS"/>, <see cref="TestClock"/>, and journaled signals.</summary>
[Binding]
public sealed class CoreBrainSteps
{
    private readonly TestOsBddContext _context;

    /// <summary>Initializes a new instance bound to the scenario's <see cref="TestOsBddContext"/>.</summary>
    /// <param name="context">The per-scenario <see cref="TestOS"/> context.</param>
    public CoreBrainSteps(TestOsBddContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <summary>Resets the scenario context to a fresh in-process <see cref="TestOS"/>.</summary>
    [Given(@"a clean DigitalBrain TestOS")]
    public Task GivenACleanDigitalBrainTestOs() => _context.ResetAsync();

    /// <summary>Advances the deterministic <see cref="TestClock"/> by <paramref name="durationText"/> and waits for idle.</summary>
    /// <param name="durationText">A duration literal such as <c>"5s"</c>, <c>"2m"</c>, <c>"500ms"</c>, or <c>"00:01:00"</c>.</param>
    [When(@"the clock advances by ""(.*)""")]
    public async Task WhenTheClockAdvancesBy(string durationText)
    {
        var duration = ParseDuration(durationText);
        _context.Clock.Advance(duration);
        await _context.IdleAsync().ConfigureAwait(false);
    }

    /// <summary>Asserts that at least one signal matching <paramref name="signalAlias"/> was journaled.</summary>
    /// <param name="signalAlias">The expected <see cref="SignalAttribute.Alias"/> or CLR type name.</param>
    [Then(@"signal ""(.*)"" is journaled")]
    public async Task ThenSignalIsJournaled(string signalAlias)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signalAlias);
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(3);
        IReadOnlyList<DigitalBrain.Kernel.JournaledSignal> signals = [];
        while (true)
        {
            await _context.IdleAsync().ConfigureAwait(false);
            signals = await _context.ReadJournaledSignalsAsync().ConfigureAwait(false);
            if (signals.Any(entry => TestOsBddContext.SignalMatches(entry.Signal, signalAlias))
                || DateTimeOffset.UtcNow >= deadline)
            {
                break;
            }

            await Task.Delay(20).ConfigureAwait(false);
        }

        if (!signals.Any(entry => TestOsBddContext.SignalMatches(entry.Signal, signalAlias)))
        {
            var observed = signals.Count == 0
                ? "(none)"
                : string.Join(", ", signals.Select(static s => TestOsBddContext.SignalAliasOf(s.Signal)).Distinct(StringComparer.Ordinal));
            throw new BddAssertionException(
                $"Expected signal \"{signalAlias}\" to be journaled, but observed signals were: [{observed}].");
        }
    }

    /// <summary>Asserts that at least <paramref name="minimumCount"/> signals matching <paramref name="signalAlias"/> were journaled.</summary>
    /// <param name="minimumCount">The minimum required count.</param>
    /// <param name="signalAlias">The expected <see cref="SignalAttribute.Alias"/> or CLR type name.</param>
    [Then(@"at least (\d+) ""(.*)"" signals are journaled")]
    public async Task ThenAtLeastSignalsAreJournaled(int minimumCount, string signalAlias)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minimumCount);
        ArgumentException.ThrowIfNullOrWhiteSpace(signalAlias);
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(3);
        var actualCount = 0;
        while (true)
        {
            await _context.IdleAsync().ConfigureAwait(false);
            var signals = await _context.ReadJournaledSignalsAsync().ConfigureAwait(false);
            actualCount = signals.Count(entry => TestOsBddContext.SignalMatches(entry.Signal, signalAlias));
            if (actualCount >= minimumCount || DateTimeOffset.UtcNow >= deadline)
            {
                break;
            }

            await Task.Delay(20).ConfigureAwait(false);
        }

        if (actualCount < minimumCount)
        {
            throw new BddAssertionException(
                $"Expected at least {minimumCount} \"{signalAlias}\" signal(s) to be journaled, but found {actualCount}.");
        }
    }

    /// <summary>Disposes the scenario's <see cref="TestOsBddContext"/> after the scenario finishes.</summary>
    [AfterScenario(Order = int.MaxValue)]
    public ValueTask CleanupScenarioAsync() => _context.DisposeAsync();

    /// <summary>Parses a human-readable duration string such as <c>"5s"</c>, <c>"2m"</c>, <c>"500ms"</c>, <c>"1h"</c>, or <c>"00:01:00"</c>.</summary>
    /// <param name="text">The duration text to parse.</param>
    public static TimeSpan ParseDuration(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var trimmed = text.Trim();

        if (TimeSpan.TryParse(trimmed, CultureInfo.InvariantCulture, out var parsed)
            && !double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            return parsed;
        }

        if (TryParseSuffixed(trimmed, "ms", static v => TimeSpan.FromMilliseconds(v), out var ms)
            || TryParseSuffixed(trimmed, "s", static v => TimeSpan.FromSeconds(v), out ms)
            || TryParseSuffixed(trimmed, "m", static v => TimeSpan.FromMinutes(v), out ms)
            || TryParseSuffixed(trimmed, "h", static v => TimeSpan.FromHours(v), out ms)
            || TryParseSuffixed(trimmed, "d", static v => TimeSpan.FromDays(v), out ms))
        {
            return ms;
        }

        throw new FormatException($"Could not parse duration '{text}'. Expected values like '5s', '2m', '500ms', or '00:01:00'.");
    }

    private static bool TryParseSuffixed(
        string text,
        string suffix,
        Func<double, TimeSpan> factory,
        out TimeSpan result)
    {
        if (text.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        {
            var numberPart = text[..^suffix.Length].Trim();
            if (double.TryParse(numberPart, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                result = factory(value);
                return true;
            }
        }

        result = default;
        return false;
    }
}
