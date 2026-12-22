using IntoChat.OS.Access;
using IntoChat.OS.Capabilities.Http;
using IntoChat.OS.Neurons;
using IntoChat.OS.UI;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.Logging;

namespace IntoChat.CreativeStudio.Screens;

[Neuron("app.photocraft"), OwnerSurface]
[Screen("app.photocraft", Title = "PhotoCraft", Icon = "artcraft:photocraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class PhotoCraftStudioScreen(ILogger<PhotoCraftStudioScreen>? logger = null, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
    : ArtCraftStudioScreen("photocraft", logger, egress, bundleStore)
{ public static AppBundle Bundle => CreateStudioBundle<PhotoCraftStudioScreen>("photocraft"); }

[Neuron("app.filmcraft"), OwnerSurface]
[Screen("app.filmcraft", Title = "FilmCraft", Icon = "artcraft:filmcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class FilmCraftStudioScreen(ILogger<FilmCraftStudioScreen>? logger = null, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
    : ArtCraftStudioScreen("filmcraft", logger, egress, bundleStore)
{ public static AppBundle Bundle => CreateStudioBundle<FilmCraftStudioScreen>("filmcraft"); }

[Neuron("app.vectorcraft"), OwnerSurface]
[Screen("app.vectorcraft", Title = "VectorCraft", Icon = "artcraft:vectorcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class VectorCraftStudioScreen(ILogger<VectorCraftStudioScreen>? logger = null, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
    : ArtCraftStudioScreen("vectorcraft", logger, egress, bundleStore)
{ public static AppBundle Bundle => CreateStudioBundle<VectorCraftStudioScreen>("vectorcraft"); }

[Neuron("app.lightcraft"), OwnerSurface]
[Screen("app.lightcraft", Title = "LightCraft", Icon = "artcraft:lightcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class LightCraftStudioScreen(ILogger<LightCraftStudioScreen>? logger = null, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
    : ArtCraftStudioScreen("lightcraft", logger, egress, bundleStore)
{ public static AppBundle Bundle => CreateStudioBundle<LightCraftStudioScreen>("lightcraft"); }

[Neuron("app.effectcraft"), OwnerSurface]
[Screen("app.effectcraft", Title = "EffectCraft", Icon = "artcraft:effectcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class EffectCraftStudioScreen(ILogger<EffectCraftStudioScreen>? logger = null, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
    : ArtCraftStudioScreen("effectcraft", logger, egress, bundleStore)
{ public static AppBundle Bundle => CreateStudioBundle<EffectCraftStudioScreen>("effectcraft"); }

[Neuron("app.designcraft"), OwnerSurface]
[Screen("app.designcraft", Title = "DesignCraft", Icon = "artcraft:designcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class DesignCraftStudioScreen(ILogger<DesignCraftStudioScreen>? logger = null, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
    : ArtCraftStudioScreen("designcraft", logger, egress, bundleStore)
{ public static AppBundle Bundle => CreateStudioBundle<DesignCraftStudioScreen>("designcraft"); }

[Neuron("app.soundcraft"), OwnerSurface]
[Screen("app.soundcraft", Title = "SoundCraft", Icon = "artcraft:soundcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class SoundCraftStudioScreen(ILogger<SoundCraftStudioScreen>? logger = null, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
    : ArtCraftStudioScreen("soundcraft", logger, egress, bundleStore)
{ public static AppBundle Bundle => CreateStudioBundle<SoundCraftStudioScreen>("soundcraft"); }

[Neuron("app.deckcraft"), OwnerSurface]
[Screen("app.deckcraft", Title = "DeckCraft", Icon = "artcraft:deckcraft", Category = "Workspace", Launch = AppLaunch.Maximized)]
public sealed class DeckCraftStudioScreen(ILogger<DeckCraftStudioScreen>? logger = null, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
    : ArtCraftStudioScreen("deckcraft", logger, egress, bundleStore)
{ public static AppBundle Bundle => CreateStudioBundle<DeckCraftStudioScreen>("deckcraft"); }

[Neuron("app.figcraft"), OwnerSurface]
[Screen("app.figcraft", Title = "FigCraft", Icon = "artcraft:figcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class FigCraftStudioScreen(ILogger<FigCraftStudioScreen>? logger = null, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
    : ArtCraftStudioScreen("figcraft", logger, egress, bundleStore)
{ public static AppBundle Bundle => CreateStudioBundle<FigCraftStudioScreen>("figcraft"); }

[Neuron("app.pdfcraft"), OwnerSurface]
[Screen("app.pdfcraft", Title = "PdfCraft", Icon = "artcraft:pdfcraft", Category = "Workspace", Launch = AppLaunch.Maximized)]
public sealed class PdfCraftStudioScreen(ILogger<PdfCraftStudioScreen>? logger = null, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
    : ArtCraftStudioScreen("pdfcraft", logger, egress, bundleStore)
{ public static AppBundle Bundle => CreateStudioBundle<PdfCraftStudioScreen>("pdfcraft"); }

[Neuron("app.wordcraft"), OwnerSurface]
[Screen("app.wordcraft", Title = "WordCraft", Icon = "artcraft:wordcraft", Category = "Workspace", Launch = AppLaunch.Maximized)]
public sealed class WordCraftStudioScreen(ILogger<WordCraftStudioScreen>? logger = null, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
    : ArtCraftStudioScreen("wordcraft", logger, egress, bundleStore)
{ public static AppBundle Bundle => CreateStudioBundle<WordCraftStudioScreen>("wordcraft"); }

[Neuron("app.cadcraft"), OwnerSurface]
[Screen("app.cadcraft", Title = "CADCraft", Icon = "artcraft:cadcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class CadCraftStudioScreen(ILogger<CadCraftStudioScreen>? logger = null, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
    : ArtCraftStudioScreen("cadcraft", logger, egress, bundleStore)
{ public static AppBundle Bundle => CreateStudioBundle<CadCraftStudioScreen>("cadcraft"); }

[Neuron("app.gridcraft"), OwnerSurface]
[Screen("app.gridcraft", Title = "GridCraft", Icon = "artcraft:gridcraft", Category = "Workspace", Launch = AppLaunch.Maximized)]
public sealed class GridCraftStudioScreen(ILogger<GridCraftStudioScreen>? logger = null, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
    : ArtCraftStudioScreen("gridcraft", logger, egress, bundleStore)
{ public static AppBundle Bundle => CreateStudioBundle<GridCraftStudioScreen>("gridcraft"); }

[Neuron("app.texturecraft"), OwnerSurface]
[Screen("app.texturecraft", Title = "TextureCraft", Icon = "artcraft:texturecraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class TextureCraftStudioScreen(ILogger<TextureCraftStudioScreen>? logger = null, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
    : ArtCraftStudioScreen("texturecraft", logger, egress, bundleStore)
{ public static AppBundle Bundle => CreateStudioBundle<TextureCraftStudioScreen>("texturecraft"); }

[Neuron("app.materialcraft"), OwnerSurface]
[Screen("app.materialcraft", Title = "MaterialCraft", Icon = "artcraft:materialcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class MaterialCraftStudioScreen(ILogger<MaterialCraftStudioScreen>? logger = null, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
    : ArtCraftStudioScreen("materialcraft", logger, egress, bundleStore)
{ public static AppBundle Bundle => CreateStudioBundle<MaterialCraftStudioScreen>("materialcraft"); }

[Neuron("app.solidcraft"), OwnerSurface]
[Screen("app.solidcraft", Title = "SolidCraft", Icon = "artcraft:solidcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class SolidCraftStudioScreen(ILogger<SolidCraftStudioScreen>? logger = null, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
    : ArtCraftStudioScreen("solidcraft", logger, egress, bundleStore)
{ public static AppBundle Bundle => CreateStudioBundle<SolidCraftStudioScreen>("solidcraft"); }
