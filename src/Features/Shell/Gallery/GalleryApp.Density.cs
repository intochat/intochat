using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Gallery;

public sealed partial class GalleryApp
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
        if (!Implements<IUserSettings>(settingsId))
        {
            return;
        }

        try
        {
            var stored = await Get<IUserSettings>(settingsId).Read();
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
        if (Implements<IAppearanceSettings>(appearanceId))
        {
            try
            {
                var resolver = Get<IAppearanceSettings>(appearanceId);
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
        if (!Implements<IUserSettings>(settingsId))
        {
            return;
        }

        try { await Get<IUserSettings>(settingsId).SetVariable(AppearanceSettingsKeys.Density, density); }
        catch (Exception ex) when (ex is not OperationCanceledException) { WarnWriteDensityFailed(_logger, ex); }
    }

    private GalleryState Log<TSignal>(TSignal signal) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(signal);
        return State.Logged(new GalleryEvent(
            SignalChild ?? "(outside)",
            GallerySignalMap.AliasOf(typeof(TSignal)),
            RuntimeProtocol.SerializeToElement(signal, typeof(TSignal)).GetRawText(),
            Context.Time.GetUtcNow()));
    }

    private async Task ShowPage(string page, GalleryState basis)
    {
        await Show(basis with { Page = page });
        if (GalleryPages.Seed(page) is { Count: > 0 } seed)
        {
            await SendTo(page, new ImportMessages(seed));
        }

        if (page is "liveChart" or GalleryPages.LiveChart)
        {
            foreach (var point in GalleryPages.ChartSeed)
            {
                await SendTo(page, new Append(point));
            }
        }
    }

    private Task SendTo<TCommand>(string slot, TCommand command) where TCommand : Signal
        => Send(new Command(slot, GallerySignalMap.AliasOf(typeof(TCommand)), RuntimeProtocol.SerializeToElement(command, typeof(TCommand))));

    [LoggerMessage(Level = LogLevel.Warning, Message = "reading stored OS density for Gallery preview")]
    private static partial void WarnReadDensityFailed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "applying OS density via IAppearanceSettings")]
    private static partial void WarnApplyDensityFailed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "writing OS density variable to os.settings")]
    private static partial void WarnWriteDensityFailed(ILogger logger, Exception exception);
}
