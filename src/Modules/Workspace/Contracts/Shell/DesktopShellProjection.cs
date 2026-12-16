using System.Text.Json.Serialization;
using DigitalBrain.Contracts;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

namespace IntoChat.OS.Modules.Flutter;

/// <summary>
/// A single tab inside a desktop window in <see cref="DesktopShellProjection"/>.
/// Dart mirror: <c>DesktopTabProjection</c>, generated into <c>ui/lib/src/generated/wire_models.dart</c> by <c>DartWireModelsFacts</c>.
/// </summary>
[GenerateSerializer, Alias("ui.desktop-tab-projection")]
public sealed record DesktopTabProjection(
    [property: Id(0)] string Id,
    [property: Id(1)] string AppId,
    [property: Id(2)] string Title,
    [property: Id(3)] bool Selected);

/// <summary>
/// A single open desktop window in <see cref="DesktopShellProjection"/>.
/// Dart mirror: <c>DesktopWindowProjection</c>, generated into <c>ui/lib/src/generated/wire_models.dart</c> by <c>DartWireModelsFacts</c>.
/// </summary>
[GenerateSerializer, Alias("ui.desktop-window-projection")]
public sealed record DesktopWindowProjection(
    [property: Id(0)] string Id,
    [property: Id(1)] string AppId,
    [property: Id(2)] string Title,
    [property: Id(3)] string ViewportUri,
    [property: Id(4)] DesktopTabProjection[] Tabs,
    [property: Id(5)] string ActiveTabId,
    [property: Id(6)] bool IsPinned,
    [property: Id(7)] bool IsFavourite);

/// <summary>
/// Typed projection of workspace windows, pins, and installed app tiles for native/web Flutter shell clients.
/// Dart mirror: <c>DesktopShellProjection</c>, generated into <c>ui/lib/src/generated/wire_models.dart</c> by <c>DartWireModelsFacts</c>.
/// </summary>
[GenerateSerializer, Alias("ui.desktop-shell-projection")]
public sealed record DesktopShellProjection(
    [property: Id(0)] DesktopWindowProjection[] Windows,
    [property: Id(1)] string? FocusedViewId,
    [property: Id(2)] string[] Pins,
    [property: Id(3)] AppTile[] Tiles,
    [property: Id(4)] string[] OpenWidgets,
    [property: Id(5)] string StylePreset,
    [property: Id(6)] string BarLayout,
    [property: Id(7)] string LayoutMode = "smart-desktop",
    [property: Id(8)] bool IsNarrow = false,
    [property: Id(9), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] PinVaultStatusSnapshot? PinVault = null);
