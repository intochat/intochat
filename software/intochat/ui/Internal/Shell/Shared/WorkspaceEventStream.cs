using System.Globalization;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using IntoChat.Host.Kernel;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Orleans.Runtime;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Storage.Signals;
using IntoChat.Sdk.UI.Signals;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.Software.UI.Internal.Shell.Shared;

internal sealed record AppearanceChangedEvent(
    string ThemeMode,
    string StylePreset,
    string Density,
    bool ReducedMotion);

internal static class WorkspaceEventStream
{
    internal static void Map(RouteGroupBuilder brainRoutes)
    {
        brainRoutes.MapGet("/workspace/events", (
            IIntoChatOSBrains brains,
            [FromServices] IEnumerable<TimeProvider> timeProviders,
            CancellationToken ct) => TypedResults.ServerSentEvents(
                StreamWorkspaceEventsAsync(
                    brains,
                    OrleansCallerAmbient.CurrentBrainId(),
                    timeProviders.FirstOrDefault() ?? TimeProvider.System,
                    ct)));
    }

    internal static async IAsyncEnumerable<SseItem<string>> StreamWorkspaceEventsAsync(
        IIntoChatOSBrains brains,
        string scope,
        TimeProvider clock,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(brains);
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);

        var channel = Channel.CreateBounded<SseItem<string>>(new BoundedChannelOptions(32)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

        var openBrain = brains.Open(scope);
        long seq = 0;

        static async Task PumpAsync(Func<Task> body)
        {
            try { await body().ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is not OutOfMemoryException) { _ = ex; }
        }

        var tasks = new[]
        {
            PumpAsync(async () =>
            {
                string? lastKey = null;
                var lastAt = DateTimeOffset.MinValue;
                await foreach (var signal in openBrain.On<WindowOpenRequested>(NeuronTarget.All, ct))
                {
                    if (string.IsNullOrWhiteSpace(signal.AppId)) { continue; }
                    var now = clock.GetUtcNow();
                    var dedupeKey = $"{signal.AppId.Trim()}|{signal.DocumentPath?.Trim() ?? string.Empty}";
                    if (string.Equals(dedupeKey, lastKey, StringComparison.OrdinalIgnoreCase)
                        && (now - lastAt) < TimeSpan.FromMilliseconds(500))
                    {
                        continue;
                    }

                    lastKey = dedupeKey;
                    lastAt = now;
                    var id = Interlocked.Increment(ref seq);
                    await channel.Writer.WriteAsync(
                        new SseItem<string>(JsonSerializer.Serialize(signal, UiShellJsonContext.Default.WindowOpenRequested), eventType: "window-open")
                        {
                            EventId = id.ToString(CultureInfo.InvariantCulture),
                        },
                        ct).ConfigureAwait(false);
                }
            }),
            PumpAsync(async () =>
            {
                await foreach (var signal in openBrain.On<FilesSelected>(NeuronTarget.All, ct))
                {
                    var id = Interlocked.Increment(ref seq);
                    await channel.Writer.WriteAsync(
                        new SseItem<string>(JsonSerializer.Serialize(signal, UiShellJsonContext.Default.FilesSelected), eventType: "files-selected")
                        {
                            EventId = id.ToString(CultureInfo.InvariantCulture),
                        },
                        ct).ConfigureAwait(false);
                }
            }),
            PumpAsync(async () =>
            {
                await foreach (var signal in openBrain.On<SaveTargetSelected>(NeuronTarget.All, ct))
                {
                    var id = Interlocked.Increment(ref seq);
                    await channel.Writer.WriteAsync(
                        new SseItem<string>(JsonSerializer.Serialize(signal, UiShellJsonContext.Default.SaveTargetSelected), eventType: "save-target-selected")
                        {
                            EventId = id.ToString(CultureInfo.InvariantCulture),
                        },
                        ct).ConfigureAwait(false);
                }
            }),
            PumpAsync(async () =>
            {
                await foreach (var signal in openBrain.On<FileSelectionCancelled>(NeuronTarget.All, ct))
                {
                    var id = Interlocked.Increment(ref seq);
                    await channel.Writer.WriteAsync(
                        new SseItem<string>(JsonSerializer.Serialize(signal, UiShellJsonContext.Default.FileSelectionCancelled), eventType: "file-selection-cancelled")
                        {
                            EventId = id.ToString(CultureInfo.InvariantCulture),
                        },
                        ct).ConfigureAwait(false);
                }
            }),
            PumpAsync(async () =>
            {
                await foreach (var signal in openBrain.On<RequestNativeFileDialog>(NeuronTarget.All, ct))
                {
                    var id = Interlocked.Increment(ref seq);
                    await channel.Writer.WriteAsync(
                        new SseItem<string>(JsonSerializer.Serialize(signal, UiShellJsonContext.Default.RequestNativeFileDialog), eventType: "native-file-dialog-requested")
                        {
                            EventId = id.ToString(CultureInfo.InvariantCulture),
                        },
                        ct).ConfigureAwait(false);
                }
            }),
            PumpAsync(async () =>
            {
                await foreach (var signal in openBrain.On<CompanionChanged>(NeuronTarget.All, ct))
                {
                    var id = Interlocked.Increment(ref seq);
                    await channel.Writer.WriteAsync(
                        new SseItem<string>(JsonSerializer.Serialize(signal, UiShellJsonContext.Default.CompanionChanged), eventType: "companion-changed")
                        {
                            EventId = id.ToString(CultureInfo.InvariantCulture),
                        },
                        ct).ConfigureAwait(false);
                }
            }),
            PumpAsync(async () =>
            {
                await foreach (var signal in openBrain.On<UserSettingsChanged>(NeuronTarget.All, ct))
                {
                    var payload = new AppearanceChangedEvent(
                        ThemeMode: AppearanceSettingsMapping.Id(AppearanceSettingsMapping.Mode(signal.ThemeMode)),
                        StylePreset: SettingChoices.NormalizeStylePreset(signal.StylePreset),
                        Density: string.IsNullOrWhiteSpace(signal.Density) ? "comfortable" : signal.Density.Trim().ToLowerInvariant(),
                        ReducedMotion: signal.ReducedMotion);
                    var id = Interlocked.Increment(ref seq);
                    await channel.Writer.WriteAsync(
                        new SseItem<string>(JsonSerializer.Serialize(payload, UiShellJsonContext.Default.AppearanceChangedEvent), eventType: "appearance-changed")
                        {
                            EventId = id.ToString(CultureInfo.InvariantCulture),
                        },
                        ct).ConfigureAwait(false);
                }
            }),
        };

        _ = Task.WhenAll(tasks).ContinueWith(static (_, state) => ((ChannelWriter<SseItem<string>>)state!).TryComplete(), channel.Writer, TaskScheduler.Default);

        await foreach (var item in channel.Reader.ReadAllAsync(ct))
        {
            yield return item;
        }
    }
}
