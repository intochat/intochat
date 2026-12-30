using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Software.UI.Internal;
using IntoChat.Sdk.UI;
using IntoChat.Software.UI.Contracts;
using System.Text.Json.Serialization;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.Sandbox.Catalog;

namespace IntoChat.Software.UI.Contracts;

[GenerateSerializer, Alias("ui.desktop-tab-projection")]
public sealed record DesktopTabProjection(
    [property: Id(0)] string Id,
    [property: Id(1)] string AppId,
    [property: Id(2)] string Title,
    [property: Id(3)] bool Selected);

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
    [property: Id(10)] string CompanionMascotId = "ino",
    [property: Id(11)] bool CompanionOrbEnabled = true,
    [property: Id(12)] string Density = "comfortable",
    [property: Id(13)] bool ReducedMotion = false,
    [property: Id(14)] bool OnboardingRequired = false,
    [property: Id(15)] string ThemeMode = "auto");
