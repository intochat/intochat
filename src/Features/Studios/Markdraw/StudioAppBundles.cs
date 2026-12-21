using System.Runtime.CompilerServices;
using IntoChat.CreativeStudio.Screens;
using IntoChat.Markdraw.Screens;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Apps.Data;
using IntoChat.OS.Modules.Apps;
using IntoChat.SoftwareEngineering;

namespace IntoChat.Markdraw;

internal static class StudioAppBundles
{
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register()
#pragma warning restore CA2255
    {
        RegisterCoreStudios();
        RegisterArtCraftStudios();
    }

    private static void RegisterCoreStudios()
    {
        CompiledAppBundles.Register(typeof(CreativeStudioApp), static () => CreativeStudioApp.Bundle);
        CompiledAppBundles.Register(typeof(ArtCraftHubScreen), static () => ArtCraftHubScreen.Bundle);
        CompiledAppBundles.Register(typeof(BlenderCompartmentScreen), static () => BlenderCompartmentScreen.Bundle);
        CompiledAppBundles.Register(typeof(CreatorApp), static () => CreatorApp.Bundle);
        CompiledAppBundles.Register(typeof(DataStudioApp), static () => DataStudioApp.Bundle);
        CompiledAppBundles.Register(typeof(MarkdrawApp), static () => MarkdrawApp.Bundle);
        CompiledAppBundles.Register(typeof(EngineerScreen), static () => EngineerScreen.Bundle);
    }

    private static void RegisterArtCraftStudios()
    {
        CompiledAppBundles.Register(typeof(PhotoCraftStudioScreen), static () => PhotoCraftStudioScreen.Bundle);
        CompiledAppBundles.Register(typeof(FilmCraftStudioScreen), static () => FilmCraftStudioScreen.Bundle);
        CompiledAppBundles.Register(typeof(VectorCraftStudioScreen), static () => VectorCraftStudioScreen.Bundle);
        CompiledAppBundles.Register(typeof(LightCraftStudioScreen), static () => LightCraftStudioScreen.Bundle);
        CompiledAppBundles.Register(typeof(EffectCraftStudioScreen), static () => EffectCraftStudioScreen.Bundle);
        CompiledAppBundles.Register(typeof(DesignCraftStudioScreen), static () => DesignCraftStudioScreen.Bundle);
        CompiledAppBundles.Register(typeof(SoundCraftStudioScreen), static () => SoundCraftStudioScreen.Bundle);
        CompiledAppBundles.Register(typeof(DeckCraftStudioScreen), static () => DeckCraftStudioScreen.Bundle);
        CompiledAppBundles.Register(typeof(FigCraftStudioScreen), static () => FigCraftStudioScreen.Bundle);
        CompiledAppBundles.Register(typeof(PdfCraftStudioScreen), static () => PdfCraftStudioScreen.Bundle);
        CompiledAppBundles.Register(typeof(WordCraftStudioScreen), static () => WordCraftStudioScreen.Bundle);
        CompiledAppBundles.Register(typeof(CadCraftStudioScreen), static () => CadCraftStudioScreen.Bundle);
        CompiledAppBundles.Register(typeof(GridCraftStudioScreen), static () => GridCraftStudioScreen.Bundle);
        CompiledAppBundles.Register(typeof(TextureCraftStudioScreen), static () => TextureCraftStudioScreen.Bundle);
        CompiledAppBundles.Register(typeof(MaterialCraftStudioScreen), static () => MaterialCraftStudioScreen.Bundle);
        CompiledAppBundles.Register(typeof(SolidCraftStudioScreen), static () => SolidCraftStudioScreen.Bundle);
    }
}
