using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings;

/// <summary>
/// Scoped turn context passed explicitly from <see cref="SettingsApp"/> into bounded Settings domain collaborators.
/// Preserves Orleans turn affinity and <c>[OwnerSurface]</c> caller provenance without exposing <see cref="IServiceProvider"/>.
/// </summary>
public readonly record struct SettingsTurn(
    INeuronContext Context,
    IBrain Brain,
    BrainId? BrainId,
    ILogger Log)
{
    public Caller? Caller => Context.Caller;
    public TimeProvider Time => Context.Time;
    public IOffers Offers => Context.Offers;
    public IUserSettings UserSettings => Brain.Get<IUserSettings>("settings");
    public IAppearanceSettings? OptionalAppearance => OptionalNeuron<IAppearanceSettings>(IAppearanceSettings.DefaultKey);

    public T? OptionalNeuron<T>(string key) where T : class
        => DefaultNeuronTypeAttribute.Of(typeof(T)) is { } type && Context.ClassOf(type) is not null ? Brain.Get<T>(key) : null;

    public T? OptionalSingleton<T>() where T : class
        => DefaultNeuronTypeAttribute.Of(typeof(T)) is { } type && Context.ClassOf(type) is not null ? Brain.Get<T>() : null;

    public async Task<UserSettingsState?> TryReadUserSettingsAsync()
    {
        try { return await UserSettings.Read(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IUserSettings optional."); return null; }
    }

    public async Task TrySetToggleVariableAsync(string key, bool isOn)
    {
        try { await UserSettings.SetVariable($"settings.toggle.{key}", isOn ? "true" : "false"); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Skipping toggle {Key} persistence.", key); }
    }
}
