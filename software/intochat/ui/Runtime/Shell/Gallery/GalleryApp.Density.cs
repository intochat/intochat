using IntoChat.Invocation;
using Microsoft.Extensions.Logging;

namespace IntoChat.Apps.Gallery;

internal sealed partial class GalleryApp
{
    private static string NormalizeDensity(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "compact" => "compact",
        "spacious" => "spacious",
        _ => "comfortable",
    };

    private async Task SyncDensityFromSettingsAsync(CancellationToken cancellationToken)
    {
        var settingsId = new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey);
        if (!this.Implements<IUserSettings>(settingsId))
        {
            return;
        }

        try
        {
            var stored = await ResolveContract<IUserSettings>(settingsId).Read();
            var density = NormalizeDensity(AppearanceSettingsMapping.From(stored).Density);
            if (!string.Equals(State.Density, density, StringComparison.Ordinal))
            {
                await Show(State with { Density = density });
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = cancellationToken;
            WarnReadDensityFailed(_logger, ex);
        }
    }

    private async Task ApplyBrainDensityAsync(string density)
    {
        var appearanceId = new NeuronId(Id.Brain, "os.appearance", IAppearanceSettings.DefaultKey);
        if (this.Implements<IAppearanceSettings>(appearanceId))
        {
            try
            {
                var resolver = ResolveContract<IAppearanceSettings>(appearanceId);
                await resolver.Apply(await resolver.Read() with { Density = density });
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                WarnApplyDensityFailed(_logger, ex);
            }
        }

        await WriteDensityVariableAsync(density);
    }

    private async Task WriteDensityVariableAsync(string density)
    {
        var settingsId = new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey);
        if (!this.Implements<IUserSettings>(settingsId))
        {
            return;
        }

        try { await ResolveContract<IUserSettings>(settingsId).SetVariable(AppearanceSettingsKeys.Density, density); }
        catch (Exception ex) when (ex is not OperationCanceledException) { WarnWriteDensityFailed(_logger, ex); }
    }

    private GalleryState Log<TSignal>(TSignal signal) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(signal);
        return State.Logged(new GalleryEvent(
            SignalChild ?? typeof(TSignal).Name,
            (typeof(TSignal).GetCustomAttributes(typeof(SignalAttribute), inherit: false).FirstOrDefault() as SignalAttribute)?.Alias ?? typeof(TSignal).Name,
            RuntimeProtocol.SerializeToElement(signal, typeof(TSignal)).GetRawText(),
            Clock.GetUtcNow()));
    }

    private Task ShowPage(string page, GalleryState basis)
        => Show(basis with { Page = page });

    [LoggerMessage(Level = LogLevel.Warning, Message = "reading stored OS density for Gallery preview")]
    private static partial void WarnReadDensityFailed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "applying OS density via IAppearanceSettings")]
    private static partial void WarnApplyDensityFailed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "writing OS density variable to os.settings")]
    private static partial void WarnWriteDensityFailed(ILogger logger, Exception exception);
}