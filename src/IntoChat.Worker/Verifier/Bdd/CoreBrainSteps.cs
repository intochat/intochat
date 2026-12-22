using System.Globalization;
using IntoChat.Kernel;
using Reqnroll;

namespace IntoChat.SkillVerifier.Testing.Bdd;

[Binding]
public sealed class CoreBrainSteps(TestOsBddContext context)
{
    private readonly TestOsBddContext _context = context ?? throw new ArgumentNullException(nameof(context));

    [Given(@"a clean DigitalBrain TestOS")]
    public Task GivenACleanDigitalBrainTestOs() => _context.ResetAsync();

    [When(@"the clock advances by ""(.*)""")]
    public async Task WhenTheClockAdvancesBy(string durationText)
    {
        var duration = ParseDuration(durationText);
        _context.Clock.Advance(duration);
        await _context.IdleAsync().ConfigureAwait(false);
    }

    [Then(@"signal ""(.*)"" is journaled")]
    public async Task ThenSignalIsJournaled(string signalAlias)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signalAlias);
        IReadOnlyList<JournaledSignal> signals = [];
        try
        {
            await AsyncWait.EventuallyAsync(async () =>
            {
                signals = await _context.ReadJournaledSignalsAsync().ConfigureAwait(false);
                return signals.Any(entry => TestOsBddContext.SignalMatches(entry.Signal, signalAlias));
            }, timeout: TimeSpan.FromSeconds(3), beforeCheck: _context.IdleAsync).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            var observed = signals.Count == 0
                ? "(none)"
                : string.Join(", ", signals.Select(static s => TestOsBddContext.SignalAliasOf(s.Signal)).Distinct(StringComparer.Ordinal));
            throw new BddAssertionException($"Expected signal \"{signalAlias}\" to be journaled, but observed signals were: [{observed}].");
        }
    }

    [Then(@"at least (\d+) ""(.*)"" signals are journaled")]
    public async Task ThenAtLeastSignalsAreJournaled(int minimumCount, string signalAlias)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minimumCount);
        ArgumentException.ThrowIfNullOrWhiteSpace(signalAlias);
        var actualCount = 0;
        try
        {
            await AsyncWait.EventuallyAsync(async () =>
            {
                var signals = await _context.ReadJournaledSignalsAsync().ConfigureAwait(false);
                actualCount = signals.Count(entry => TestOsBddContext.SignalMatches(entry.Signal, signalAlias));
                return actualCount >= minimumCount;
            }, timeout: TimeSpan.FromSeconds(3), beforeCheck: _context.IdleAsync).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new BddAssertionException($"Expected at least {minimumCount} \"{signalAlias}\" signal(s) to be journaled, but found {actualCount}.");
        }
    }

    [AfterScenario(Order = int.MaxValue)]
    public ValueTask CleanupScenarioAsync() => _context.DisposeAsync();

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

    private static bool TryParseSuffixed(string text, string suffix, Func<double, TimeSpan> factory, out TimeSpan result)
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
