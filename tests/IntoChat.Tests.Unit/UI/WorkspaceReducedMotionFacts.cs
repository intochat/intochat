using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using IntoChat.Access;
using IntoChat.Neurons;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Orleans.Runtime;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Signals.Watch;
using IntoChat.Software.Settings.Internal.Preferences;
using IntoChat.Software.UI.Internal.Shell.Shared;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.Tests.Unit.UI;

public sealed class WorkspaceReducedMotionFacts
{
    private sealed class FakeSignalWatch : ISignalWatch
    {
        private readonly Channel<DigitalBrain.Signal> _signals = Channel.CreateUnbounded<DigitalBrain.Signal>();

        public void Publish(DigitalBrain.Signal signal) => _signals.Writer.TryWrite(signal);

        public void Complete() => _signals.Writer.TryComplete();

        public async IAsyncEnumerable<T> On<T>(
            object neuron,
            Func<Task> onSubscribed,
            [EnumeratorCancellation] CancellationToken cancellationToken = default) where T : DigitalBrain.Signal
        {
            await onSubscribed().ConfigureAwait(false);
            if (typeof(T) != typeof(UserSettingsChanged))
            {
                try { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                yield break;
            }

            await foreach (var sig in _signals.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                if (sig is T typed)
                {
                    yield return typed;
                }
            }
        }
    }

    private sealed class FakeBrains(ISignalWatch watch) : IIntoChatOSBrains
    {
        public ISignalWatch Open(string brainId) => watch;
    }

    private sealed class FakeUserSettings(UserSettingsState state) : IUserSettings
    {
        public Task<UserSettingsState> Read() => Task.FromResult(state);
        public Task<SettingChangeOutcome> RequestOrApplyPatch(PreferencesPatch patch, string? confirmationId = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<UserSettingsState?> ApplyPendingChange(string changeId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> RejectPendingChange(string changeId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<UserSettingsState> Open(string section, string? item = null) => throw new NotImplementedException();
        public Task<UserSettingsState> SetInference(string? model = null, float? temperature = null) => throw new NotImplementedException();
        public Task<UserSettingsState> SetProfile(string displayName, string theme, string defaultModel) => throw new NotImplementedException();
        public Task<UserSettingsState> SetUiIdentity(string stylePreset, string barLayout) => throw new NotImplementedException();
        public Task<UserSettingsState> SetBarLayout(string barLayout) => throw new NotImplementedException();
        public Task<UserSettingsState> SetPreferences(string? themeMode = null, string? desktopTone = null, string? language = null, string? timeZone = null, string? dateFormat = null, string? artCraftDefaultMode = null) => throw new NotImplementedException();
        public Task<UserSettingsState> SetVariable(string key, string value) => throw new NotImplementedException();
        public Task<UserSettingsState> SetRole(ModelRole role, ModelId model) => throw new NotImplementedException();
        public Task<UserSettingsState> Patch(PreferencesPatch patch) => throw new NotImplementedException();
        public Task<UserSettingsState> SetOnboardingCompleted(bool completed = true) => throw new NotImplementedException();
    }

    private sealed class FakeNeuronProxies(IUserSettings userSettings) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class
        {
            if (typeof(T) == typeof(IUserSettings))
            {
                return (T)(object)userSettings;
            }
            throw new InvalidOperationException($"Unexpected proxy request for {typeof(T).Name}");
        }

        public T Get<T>(string id) where T : class => throw new NotImplementedException();
    }

    [Fact]
    public void UserSettingsPatchApplier_EmitsReducedMotionFlagOnMotionToggle()
    {
        var initial = new UserSettingsState();
        var reducedState = UserSettingsPatchApplier.ApplyPatch(
            initial,
            new PreferencesPatch(Appearance: new AppearancePatch(Motion: "reduced")));
        var reducedSignal = UserSettingsPatchApplier.Changed(reducedState, initial);
        Assert.True(reducedSignal.ReducedMotion);

        var standardState = UserSettingsPatchApplier.ApplyPatch(
            reducedState,
            new PreferencesPatch(Appearance: new AppearancePatch(Motion: "standard")));
        var standardSignal = UserSettingsPatchApplier.Changed(standardState, reducedState);
        Assert.False(standardSignal.ReducedMotion);
    }

    [Fact]
    public async Task ReadDesktopProjection_SerializesReducedMotionFromUserSettings()
    {
        var patched = UserSettingsPatchApplier.ApplyPatch(
            new UserSettingsState(),
            new PreferencesPatch(Appearance: new AppearancePatch(Motion: "reduced")));
        var proxies = new FakeNeuronProxies(new FakeUserSettings(patched));
        var caller = new Caller(new Actor.Person("user-1", "user-1"), new BrainId("local"));

        var result = await WorkspaceProjectionEndpoints.ReadDesktopProjection(
            proxies,
            "local",
            TestContext.Current.CancellationToken,
            caller);

        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider(),
        };
        using var body = new MemoryStream();
        http.Response.Body = body;
        await result.ExecuteAsync(http);

        using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(body.ToArray()));
        Assert.True(doc.RootElement.GetProperty("reducedMotion").GetBoolean());
    }

    [Fact]
    public async Task StreamWorkspaceEventsAsync_BroadcastsPreferencesUpdatedOnUserSettingsChanged()
    {
        var watch = new FakeSignalWatch();
        var brains = new FakeBrains(watch);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(5));

        var items = new List<System.Net.ServerSentEvents.SseItem<string>>();
        var streamTask = Task.Run(async () =>
        {
            await foreach (var item in WorkspaceEventStream.StreamWorkspaceEventsAsync(brains, "local", TimeProvider.System, cts.Token))
            {
                items.Add(item);
                if (items.Count >= 2)
                {
                    await cts.CancelAsync();
                    break;
                }
            }
        }, TestContext.Current.CancellationToken);

        watch.Publish(new UserSettingsChanged("User", "dark", "", ReducedMotion: true));
        watch.Publish(new UserSettingsChanged("User", "dark", "", ReducedMotion: false));

        try { await streamTask; }
        catch (OperationCanceledException) { }

        Assert.Equal(2, items.Count);
        Assert.Equal("preferences-updated", items[0].EventType);
        using var firstDoc = JsonDocument.Parse(items[0].Data);
        Assert.True(firstDoc.RootElement.GetProperty("reducedMotion").GetBoolean());

        Assert.Equal("preferences-updated", items[1].EventType);
        using var secondDoc = JsonDocument.Parse(items[1].Data);
        Assert.False(secondDoc.RootElement.GetProperty("reducedMotion").GetBoolean());
    }
}
