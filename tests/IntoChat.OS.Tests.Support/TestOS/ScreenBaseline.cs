using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using IntoChat.OS.Contracts;
using IntoChat.OS.Kernel;
using IntoChat.OS.Neurons;
using IntoChat.OS.UI;
using IntoChat.OS.Units;
using Xunit;

namespace IntoChat.OS.Testing;

public sealed record ScreenOperationCase(Type ScreenType, string Signal, Action<TestOS>? Fakes = null)
{
    public string DisplayName => $"{ScreenType.Name}/{Signal}";

    public override string ToString() => DisplayName;
}

public sealed class ScreenBaselineException(string message, Exception? inner = null) : Exception(message, inner);

public static class ScreenBaseline
{
    public static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);

    public static IEnumerable<TheoryDataRow<ScreenOperationCase>> Cases(Type screenType) => Cases(screenType, fakes: null);

    public static IEnumerable<TheoryDataRow<ScreenOperationCase>> Cases(Type screenType, Action<TestOS>? fakes)
    {
        ArgumentNullException.ThrowIfNull(screenType);
        if (screenType.IsAbstract)
        {
            throw new ArgumentException($"{screenType.FullName} is abstract; screen baselines test concrete screen classes.", nameof(screenType));
        }

        var signals = ScreenSignals.For(screenType);
        if (signals.Count == 0)
        {
            throw new InvalidOperationException($"Screen '{screenType.Name}' has no [On] reactions.");
        }

        return signals.Keys.OrderBy(k => k, StringComparer.Ordinal).Select(signal =>
        {
            var testCase = new ScreenOperationCase(screenType, signal, fakes);
            return new TheoryDataRow<ScreenOperationCase>(testCase) { TestDisplayName = testCase.DisplayName };
        });
    }

    public static async Task RunAsync(ScreenOperationCase operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var watch = Stopwatch.StartNew();
        var name = operation.DisplayName;

        await using var os = TestOS.Local();
        operation.Fakes?.Invoke(os);
        os.Register(operation.ScreenType.Assembly);

        var screenId = new NeuronId(new BrainId("test"), ResolveAlias(operation.ScreenType), "default");
        var screen = os.Get<IScreen>(screenId);
        using var person = os.Edge.Enter(os.Edge.Person("baseline", "baseline-account", screenId.Brain));

        _ = await Within(screen.Read(), name, "initial read", watch).ConfigureAwait(false)
            ?? throw new ScreenBaselineException($"Baseline {name}: the screen presented no initial view upon activation.");

        await RequestEmptyAsync(screen, operation.Signal, name, watch).ConfigureAwait(false);
        await Within(os.Idle(), name, "idle", watch).ConfigureAwait(false);
        AssertNoFailures(os, name);
        await VerifyViewAndStateAsync(os, screen, screenId, operation.Signal, name, watch).ConfigureAwait(false);
    }

    private static string ResolveAlias(Type screenType)
        => PlainNeuronContracts.TypeOf(screenType)
            ?? screenType.GetCustomAttribute<NeuronAttribute>()?.Type
            ?? screenType.Name;

    private static async Task RequestEmptyAsync(IScreen screen, string signal, string name, Stopwatch watch)
    {
        try
        {
            using var emptyDoc = JsonDocument.Parse("{}");
            await Within(screen.Request(signal, emptyDoc.RootElement), name, signal, watch).ConfigureAwait(false);
        }
        catch (ScreenBaselineException) { throw; }
        catch (Exception error)
        {
            throw new ScreenBaselineException($"Baseline {name}: requesting '{signal}' with empty input threw {error.GetType().Name}: {error.Message}", error);
        }
    }

    private static void AssertNoFailures(TestOS os, string name)
    {
        if (os.Failures.Count > 0)
        {
            var failure = os.Failures.First();
            throw new ScreenBaselineException($"Baseline {name}: a neuron failed: {failure.GetType().Name}: {failure.Message}", failure);
        }
    }

    private static async Task VerifyViewAndStateAsync(TestOS os, IScreen screen, NeuronId screenId, string signal, string name, Stopwatch watch)
    {
        _ = await screen.Read().ConfigureAwait(false)
            ?? throw new ScreenBaselineException($"Baseline {name}: the screen presented no view after request.");

        if (os.Get<IStateInspectable>(screenId) is { } inspectable)
        {
            _ = await inspectable.InspectState(CancellationToken.None).ConfigureAwait(false)
                ?? throw new ScreenBaselineException($"Baseline {name}: inspectable state returned null.");
        }

        await Assert.ThrowsAsync<ActivationRefusedException>(() => screen.Dispatch(new IntoChat.OS.UI.Command("nonexistent-child-key", signal))).ConfigureAwait(false);

        if (watch.Elapsed > Budget)
        {
            throw new ScreenBaselineException($"Baseline {name}: took {watch.Elapsed.TotalSeconds:F1} s, exceeding the {Budget.TotalSeconds:F0} s budget.");
        }
    }

    private static async Task Within(Task task, string name, string step, Stopwatch watch)
    {
        var left = Budget - watch.Elapsed;
        try { await task.WaitAsync(left > TimeSpan.Zero ? left : TimeSpan.Zero).ConfigureAwait(false); }
        catch (TimeoutException error)
        {
            throw new ScreenBaselineException($"Baseline {name}: '{step}' did not finish within the {Budget.TotalSeconds:F0} s budget.", error);
        }
    }

    private static async Task<T> Within<T>(Task<T> task, string name, string step, Stopwatch watch)
    {
        await Within((Task)task, name, step, watch).ConfigureAwait(false);
        return await task.ConfigureAwait(false);
    }
}
