/*
# ArtCraft Standalone Studio Windows (Photo, Video, Audio, Vector & UI)
Role: Default
Shipped: true
Operations: open, edit, run-command, apply-preset, toggle-layer, switch-mode, ensure-bundle

Concrete compiled [Neuron] & [Screen] window registrations for PhotoCraft, FilmCraft, VectorCraft,
LightCraft, EffectCraft, DesignCraft, SoundCraft, DeckCraft, and FigCraft.
*/
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.CreativeStudio.Screens;

[Neuron("app.photocraft"), OwnerSurface]
[Screen("app.photocraft", Title = "PhotoCraft", Icon = "artcraft:photocraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class PhotoCraftStudioScreen : ArtCraftStudioScreenBase
{
    [ActivatorUtilitiesConstructor]
    public PhotoCraftStudioScreen(ILogger<PhotoCraftStudioScreen> logger, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
        : base("photocraft", logger, egress, bundleStore) { }
    public static AppBundle Bundle => CreateStudioBundle<PhotoCraftStudioScreen>("photocraft");
}

[Neuron("app.filmcraft"), OwnerSurface]
[Screen("app.filmcraft", Title = "FilmCraft", Icon = "artcraft:filmcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class FilmCraftStudioScreen : ArtCraftStudioScreenBase
{
    [ActivatorUtilitiesConstructor]
    public FilmCraftStudioScreen(ILogger<FilmCraftStudioScreen> logger, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
        : base("filmcraft", logger, egress, bundleStore) { }
    public static AppBundle Bundle => CreateStudioBundle<FilmCraftStudioScreen>("filmcraft");
}

[Neuron("app.vectorcraft"), OwnerSurface]
[Screen("app.vectorcraft", Title = "VectorCraft", Icon = "artcraft:vectorcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class VectorCraftStudioScreen : ArtCraftStudioScreenBase
{
    [ActivatorUtilitiesConstructor]
    public VectorCraftStudioScreen(ILogger<VectorCraftStudioScreen> logger, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
        : base("vectorcraft", logger, egress, bundleStore) { }
    public static AppBundle Bundle => CreateStudioBundle<VectorCraftStudioScreen>("vectorcraft");
}

[Neuron("app.lightcraft"), OwnerSurface]
[Screen("app.lightcraft", Title = "LightCraft", Icon = "artcraft:lightcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class LightCraftStudioScreen : ArtCraftStudioScreenBase
{
    [ActivatorUtilitiesConstructor]
    public LightCraftStudioScreen(ILogger<LightCraftStudioScreen> logger, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
        : base("lightcraft", logger, egress, bundleStore) { }
    public static AppBundle Bundle => CreateStudioBundle<LightCraftStudioScreen>("lightcraft");
}

[Neuron("app.effectcraft"), OwnerSurface]
[Screen("app.effectcraft", Title = "EffectCraft", Icon = "artcraft:effectcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class EffectCraftStudioScreen : ArtCraftStudioScreenBase
{
    [ActivatorUtilitiesConstructor]
    public EffectCraftStudioScreen(ILogger<EffectCraftStudioScreen> logger, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
        : base("effectcraft", logger, egress, bundleStore) { }
    public static AppBundle Bundle => CreateStudioBundle<EffectCraftStudioScreen>("effectcraft");
}

[Neuron("app.designcraft"), OwnerSurface]
[Screen("app.designcraft", Title = "DesignCraft", Icon = "artcraft:designcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class DesignCraftStudioScreen : ArtCraftStudioScreenBase
{
    [ActivatorUtilitiesConstructor]
    public DesignCraftStudioScreen(ILogger<DesignCraftStudioScreen> logger, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
        : base("designcraft", logger, egress, bundleStore) { }
    public static AppBundle Bundle => CreateStudioBundle<DesignCraftStudioScreen>("designcraft");
}

[Neuron("app.soundcraft"), OwnerSurface]
[Screen("app.soundcraft", Title = "SoundCraft", Icon = "artcraft:soundcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class SoundCraftStudioScreen : ArtCraftStudioScreenBase
{
    [ActivatorUtilitiesConstructor]
    public SoundCraftStudioScreen(ILogger<SoundCraftStudioScreen> logger, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
        : base("soundcraft", logger, egress, bundleStore) { }
    public static AppBundle Bundle => CreateStudioBundle<SoundCraftStudioScreen>("soundcraft");
}

[Neuron("app.deckcraft"), OwnerSurface]
[Screen("app.deckcraft", Title = "DeckCraft", Icon = "artcraft:deckcraft", Category = "Workspace", Launch = AppLaunch.Maximized)]
public sealed class DeckCraftStudioScreen : ArtCraftStudioScreenBase
{
    [ActivatorUtilitiesConstructor]
    public DeckCraftStudioScreen(ILogger<DeckCraftStudioScreen> logger, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
        : base("deckcraft", logger, egress, bundleStore) { }
    public static AppBundle Bundle => CreateStudioBundle<DeckCraftStudioScreen>("deckcraft");
}

[Neuron("app.figcraft"), OwnerSurface]
[Screen("app.figcraft", Title = "FigCraft", Icon = "artcraft:figcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class FigCraftStudioScreen : ArtCraftStudioScreenBase
{
    [ActivatorUtilitiesConstructor]
    public FigCraftStudioScreen(ILogger<FigCraftStudioScreen> logger, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
        : base("figcraft", logger, egress, bundleStore) { }
    public static AppBundle Bundle => CreateStudioBundle<FigCraftStudioScreen>("figcraft");
}
