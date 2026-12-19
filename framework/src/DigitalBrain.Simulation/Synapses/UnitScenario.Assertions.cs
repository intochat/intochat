using System.Text.Json;
using DigitalBrain.Kernel;
using DigitalBrain.Signals;
using DigitalBrain.Units;

namespace DigitalBrain.Testing.Synapses;

public static partial class UnitScenario
{
    private static async Task CheckExpectStateAsync(TestOS os, ExpectState expect, int index, List<string> failures, CancellationToken ct)
    {
        if (await CheckState(os, expect, ct).ConfigureAwait(false) is { } problem)
        {
            failures.Add(problem == NoState ? $"step {index} ExpectState: no state saved for {expect.Alias}" : $"step {index} ExpectState {expect.Alias} {expect.JsonPath}: {problem}");
        }
    }

    private static void CheckExpectSignal(ExpectSignal expect, int index, List<ScenarioEvent> events, List<string> failures, StepWindow state)
    {
        if (!events.Skip(state.Window).Any(e => string.Equals(SignalAliases.Of(e.Signal.Signal), expect.Alias, StringComparison.Ordinal)))
        {
            failures.Add($"step {index} ExpectSignal {expect.Alias}: no such signal since the previous step");
        }
    }

    private static void CheckExpectNoSignal(ExpectNoSignal expect, int index, List<ScenarioEvent> events, List<string> failures)
    {
        if (events.FirstOrDefault(e => string.Equals(SignalAliases.Of(e.Signal.Signal), expect.Alias, StringComparison.Ordinal)) is { } found)
        {
            failures.Add($"step {index} ExpectNoSignal {expect.Alias}: journaled at step {found.Step}");
        }
    }

    private static async Task CheckExpectViewAsync(TestOS os, ExpectView expect, int index, List<string> failures)
    {
        if (await os.Get<IViewReader>(NeuronId.Parse($"{Brain}/{expect.Alias}/default")).Read(expect.Alias).ConfigureAwait(false) is not { } view)
        {
            failures.Add($"step {index} ExpectView {expect.Alias}: no view published");
        }
        else if (!ContainsText(view.View, expect.Contains))
        {
            failures.Add($"step {index} ExpectView {expect.Alias}: no text contains \"{expect.Contains}\"");
        }
    }

    private static void CheckExpectFailure(ExpectFailure expect, int index, List<ScenarioEvent> events, List<string> failures, StepWindow state)
    {
        var failed = events.Skip(state.Window).Select(e => e.Signal.Signal).OfType<SynapseFailed>().ToList();
        if (failed.Count == 0)
        {
            failures.Add($"step {index} ExpectFailure: no reaction failed since the previous step");
            return;
        }
        if (expect.Function is { } fn && !failed.Any(f => string.Equals(f.Function, fn, StringComparison.Ordinal) || f.Function.EndsWith("." + fn, StringComparison.Ordinal)))
        {
            failures.Add($"step {index} ExpectFailure {fn}: the functions that failed were {string.Join(", ", failed.Select(f => f.Function))}");
            return;
        }
        failures.RemoveRange(state.StimulusFailureStart, state.StimulusFailureCount);
        state.StimulusFailureCount = 0;
    }

    private static async Task<List<PublishedView>> CollectViewsAsync(TestOS os, IReadOnlyList<string> aliases)
    {
        var views = new List<PublishedView>();
        foreach (var alias in aliases)
        {
            if (await os.Get<IViewReader>(NeuronId.Parse($"{Brain}/{alias}/default")).Read(alias).ConfigureAwait(false) is { } view) { views.Add(view); }
        }
        return views;
    }

    private static async Task<string?> CheckState(TestOS os, ExpectState expect, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var root = await os.Get<IStateReader>(NeuronId.Parse($"{Brain}/{expect.Alias}/default")).Read(expect.Alias).ConfigureAwait(false);
        if (root.ValueKind == JsonValueKind.Null) { return NoState; }
        var node = root;
        foreach (var part in expect.JsonPath.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (node.ValueKind != JsonValueKind.Object || !TryProperty(node, part, out node)) { return $"no '{part}' in {Short(root)}"; }
        }
        return JsonElement.DeepEquals(node, expect.Expected) ? null : $"expected {expect.Expected.GetRawText()}, was {node.GetRawText()}";
    }

    private static bool TryProperty(JsonElement node, string name, out JsonElement value)
    {
        foreach (var property in node.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) { value = property.Value; return true; }
        }
        value = default;
        return false;
    }

    private static string Short(JsonElement json)
    {
        var text = json.GetRawText();
        return text.Length <= 200 ? text : string.Concat(text.AsSpan(0, 200), "...");
    }

    private static bool ContainsText(JsonElement node, string contains) => node.ValueKind switch
    {
        JsonValueKind.String => node.GetString()?.Contains(contains, StringComparison.Ordinal) == true,
        JsonValueKind.Array => node.EnumerateArray().Any(item => ContainsText(item, contains)),
        JsonValueKind.Object => node.EnumerateObject().Any(property => ContainsText(property.Value, contains)),
        _ => false,
    };

    private sealed class StepWindow
    {
        public int Window { get; private set; }
        public int StimulusFailureStart { get; private set; }
        public int StimulusFailureCount { get; set; }

        public void Reset(int window, int failureStart)
        {
            Window = window;
            StimulusFailureStart = failureStart;
            StimulusFailureCount = 0;
        }
    }
}
