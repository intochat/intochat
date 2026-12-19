using DigitalBrain.Access;
using DigitalBrain.Units;
using Xunit;

namespace DigitalBrain.Testing;

public sealed class AppSession<TScreen>(IAppSessionDriver driver, PublishedView initialView, NeuronId? screenId = null) : IAsyncDisposable
{
    private readonly IAppSessionDriver _driver = driver ?? throw new ArgumentNullException(nameof(driver));

    public NeuronId? ScreenId { get; } = screenId;

    public PublishedView CurrentView { get; private set; } = initialView ?? throw new ArgumentNullException(nameof(initialView));

    public async Task<PublishedView> Click(string key, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        CurrentView = await _driver.ClickAsync(key, ct).ConfigureAwait(false);
        return CurrentView;
    }

    public async Task<PublishedView> Type(string key, string text, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(text);
        CurrentView = await _driver.TypeAsync(key, text, ct).ConfigureAwait(false);
        return CurrentView;
    }

    public async Task<PublishedView> Send<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(signal);
        CurrentView = await _driver.SendAsync(signal, ct).ConfigureAwait(false);
        return CurrentView;
    }

    public async Task<PublishedView> Refresh(CancellationToken ct = default)
    {
        CurrentView = await _driver.ReadViewAsync(ct).ConfigureAwait(false);
        return CurrentView;
    }

    public Task WaitForIdleAsync(CancellationToken ct = default) => _driver.WaitForIdleAsync(ct);

    public AppSession<TScreen> ShouldDisplayText(string expectedText)
    {
        ArgumentException.ThrowIfNullOrEmpty(expectedText);
        var rendered = AppSessionViewInspector.ExtractRenderedText(CurrentView.View);
        Assert.True(
            rendered.Contains(expectedText, StringComparison.Ordinal),
            $"Expected view of {typeof(TScreen).Name} (generation {CurrentView.Generation}) to display \"{expectedText}\", but rendered text was: \"{rendered}\".");
        return this;
    }

    public AppSession<TScreen> ShouldNotDisplayText(string unexpectedText)
    {
        ArgumentException.ThrowIfNullOrEmpty(unexpectedText);
        var rendered = AppSessionViewInspector.ExtractRenderedText(CurrentView.View);
        Assert.False(
            rendered.Contains(unexpectedText, StringComparison.Ordinal),
            $"Expected view of {typeof(TScreen).Name} (generation {CurrentView.Generation}) not to display \"{unexpectedText}\", but rendered text was: \"{rendered}\".");
        return this;
    }

    public AppSession<TScreen> ShouldNotHaveEnabled(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (AppSessionViewInspector.FindNodeByKey(CurrentView.View, key) is { } node)
        {
            var isEnabled = !node.TryGetProperty("enabled", out var enabledProp)
                || enabledProp.ValueKind != System.Text.Json.JsonValueKind.False;
            Assert.False(
                isEnabled,
                $"Expected node '{key}' in view of {typeof(TScreen).Name} (generation {CurrentView.Generation}) not to be enabled, but it was enabled.");
        }
        return this;
    }

    public AppSession<TScreen> ShouldHaveGeneration(long expectedGeneration)
    {
        Assert.Equal(expectedGeneration, CurrentView.Generation);
        return this;
    }

    public ValueTask DisposeAsync() => _driver.DisposeAsync();
}

public static class AppSession
{
    public static Task<AppSession<TScreen>> OpenAsync<TScreen>(
        INeuronRuntime runtime,
        string? key = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        return Open<TScreen>(new DirectNeuronSessionDriver(runtime, typeof(TScreen), key), ct);
    }

    public static Task<AppSession<TScreen>> OpenAsync<TScreen>(
        INeuronRuntime runtime,
        BrainId brain,
        Caller caller,
        string? key = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(caller);
        return Open<TScreen>(new DirectNeuronSessionDriver(runtime, typeof(TScreen), key, brain, caller), ct);
    }

    public static Task<AppSession<TScreen>> OpenAsync<TScreen>(
        TestOS os,
        string? key = null,
        BrainId? brain = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(os);
        return Open<TScreen>(new DirectNeuronSessionDriver(os, typeof(TScreen), key, brain), ct);
    }

    public static Task<AppSession<IScreen>> OpenAsync(
        TestOS os,
        string neuronType,
        string? key = null,
        BrainId? brain = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(os);
        ArgumentException.ThrowIfNullOrWhiteSpace(neuronType);
        return Open<IScreen>(new DirectNeuronSessionDriver(os, neuronType, key, brain), ct);
    }

    private static async Task<AppSession<TScreen>> Open<TScreen>(DirectNeuronSessionDriver driver, CancellationToken ct)
    {
        try
        {
            var initialView = await driver.ReadViewAsync(ct).ConfigureAwait(false);
            return new AppSession<TScreen>(driver, initialView, driver.ScreenId);
        }
        catch
        {
            await driver.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
