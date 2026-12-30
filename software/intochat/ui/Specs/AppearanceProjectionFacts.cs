using System.Text.Json;
using IntoChat.Access;
using IntoChat.Host.Kernel;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Settings;
using IntoChat.Signals.Watch;
using IntoChat.Software.UI.Internal.Shell.Shared;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.Software.UI.Specs;

public sealed class AppearanceProjectionFacts
{
    [Fact]
    public async Task ReadDesktopProjection_IncludesThemeModePresetDensityAndReducedMotion()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId("owner");
        var settings = new StubUserSettings(new UserSettingsState(
            DisplayName: "Owner",
            Theme: "dark",
            DefaultModel: "",
            Variables:
            [
                new UserVariableEntry(AppearanceSettingsKeys.Density, "compact"),
                new UserVariableEntry(AppearanceSettingsKeys.Motion, "reduced"),
            ],
            StylePreset: "nordic-slate",
            ThemeMode: "dark"));
        var proxies = new StubNeuronProxies(settings);
        var caller = Caller.OfPerson(brainId, "owner");

        var result = await WorkspaceProjectionEndpoints.ReadDesktopProjection(proxies, "owner", ct, caller);

        var httpContext = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider(),
        };
        httpContext.Response.Body = new MemoryStream();
        await result.ExecuteAsync(httpContext);
        httpContext.Response.Body.Position = 0;

        using var doc = await JsonDocument.ParseAsync(httpContext.Response.Body, cancellationToken: ct);
        var root = doc.RootElement;
        Assert.Equal("dark", root.GetProperty("themeMode").GetString());
        Assert.Equal("nordic-slate", root.GetProperty("stylePreset").GetString());
        Assert.Equal("compact", root.GetProperty("density").GetString());
        Assert.True(root.GetProperty("reducedMotion").GetBoolean());
    }

    [Fact]
    public async Task StreamWorkspaceEventsAsync_EmitsAppearanceChangedEvent_OnUserSettingsChanged()
    {
        var ct = TestContext.Current.CancellationToken;
        var brain = new StubOpenBrain(new UserSettingsChanged(
            DisplayName: "Owner",
            Theme: "light",
            DefaultModel: "",
            StylePreset: "terracotta",
            ThemeMode: "light",
            Density: "spacious",
            ReducedMotion: true));
        var brains = new StubBrains(brain);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(5));

        string? eventType = null;
        string? payload = null;
        await foreach (var item in WorkspaceEventStream.StreamWorkspaceEventsAsync(brains, "owner", TimeProvider.System, cts.Token))
        {
            if (item.EventType == "appearance-changed")
            {
                eventType = item.EventType;
                payload = item.Data;
                break;
            }
        }

        Assert.Equal("appearance-changed", eventType);
        Assert.NotNull(payload);
        using var doc = JsonDocument.Parse(payload);
        Assert.Equal("light", doc.RootElement.GetProperty("themeMode").GetString());
        Assert.Equal("terracotta", doc.RootElement.GetProperty("stylePreset").GetString());
        Assert.Equal("spacious", doc.RootElement.GetProperty("density").GetString());
        Assert.True(doc.RootElement.GetProperty("reducedMotion").GetBoolean());
    }

    private sealed class StubNeuronProxies(IUserSettings settings) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class
        {
            if (typeof(T) == typeof(IUserSettings))
            {
                return (T)(object)settings;
            }

            throw new InvalidOperationException($"Stub proxy does not provide {typeof(T).Name}");
        }
    }

    private sealed class StubUserSettings(UserSettingsState state) : IUserSettings
    {
        public Task<UserSettingsState> Read() => Task.FromResult(state);
        public Task<SettingChangeOutcome> RequestOrApplyPatch(PreferencesPatch patch, string? confirmationId = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<UserSettingsState?> ApplyPendingChange(string changeId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> RejectPendingChange(string changeId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<UserSettingsState> Open(string section, string? item = null) => throw new NotSupportedException();
        public Task<UserSettingsState> SetInference(string? model = null, float? temperature = null) => throw new NotSupportedException();
        public Task<UserSettingsState> SetProfile(string displayName, string theme, string defaultModel) => throw new NotSupportedException();
        public Task<UserSettingsState> SetUiIdentity(string stylePreset, string barLayout) => throw new NotSupportedException();
        public Task<UserSettingsState> SetBarLayout(string barLayout) => throw new NotSupportedException();
        public Task<UserSettingsState> SetPreferences(string? themeMode = null, string? desktopTone = null, string? language = null, string? timeZone = null, string? dateFormat = null, string? artCraftDefaultMode = null) => throw new NotSupportedException();
        public Task<UserSettingsState> SetVariable(string key, string value) => throw new NotSupportedException();
        public Task<UserSettingsState> SetRole(IntoChat.Sdk.AI.ModelRole role, IntoChat.Sdk.AI.ModelId model) => throw new NotSupportedException();
        public Task<UserSettingsState> Patch(PreferencesPatch patch) => throw new NotSupportedException();
        public Task<UserSettingsState> SetOnboardingCompleted(bool completed = true) => throw new NotSupportedException();
    }

    private sealed class StubBrains(ISignalWatch brain) : IIntoChatOSBrains
    {
        public ISignalWatch Open(string brainId) => brain;
    }

    private sealed class StubOpenBrain(UserSettingsChanged changed) : ISignalWatch
    {
        public async IAsyncEnumerable<TSignal> On<TSignal>(
            object neuron,
            Func<Task> onSubscribed,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
            where TSignal : Signal
        {
            await onSubscribed().ConfigureAwait(false);
            if (typeof(TSignal) == typeof(UserSettingsChanged))
            {
                yield return (TSignal)(object)changed;
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        }
    }
}
