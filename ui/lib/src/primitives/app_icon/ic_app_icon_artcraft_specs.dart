part of 'ic_app_icon.dart';

enum IcBrandGlyph {
  inoStar,
  aspireLogo,
  brainGraph,
  workspaceCanvas,
  filesVault,
  dataStudio,
  markdrawCanvas,
  creatorLoop,
  uiGallery,
  tasksBoard,
  traceTelemetry,
  postReach,
  circlesSocial,
  settingsGear,
  solidcraftCube,
}

@immutable
class IcAppIconSpec {
  const IcAppIconSpec({
    required this.appId,
    required this.title,
    required this.category,
    required this.gradientTop,
    required this.gradientBottom,
    required this.icon,
    this.glyphColor = AppTilePalette.glyphWhite,
    this.useInoStar = false,
    this.brandGlyph,
    this.svgAsset,
    this.pngAsset,
  });

  final String appId;
  final String title;
  final String category;
  final Color gradientTop;
  final Color gradientBottom;
  final IconData icon;
  final Color glyphColor;
  final bool useInoStar;
  final IcBrandGlyph? brandGlyph;
  final String? svgAsset;
  final String? pngAsset;

  String get accentHex =>
      '#${gradientTop.toARGB32().toRadixString(16).padLeft(8, '0').substring(2).toUpperCase()}';
}

final List<
  ({
    String id,
    String title,
    Color top,
    Color bottom,
    IconData icon,
    IcBrandGlyph? brandGlyph,
  })
>
_kArtCraftVisuals = [
  (
    id: 'photocraft',
    title: 'PhotoCraft',
    top: AppTilePalette.photocraft.top,
    bottom: AppTilePalette.photocraft.bottom,
    icon: LucideIcons.image,
    brandGlyph: null,
  ),
  (
    id: 'filmcraft',
    title: 'FilmCraft',
    top: AppTilePalette.filmcraft.top,
    bottom: AppTilePalette.filmcraft.bottom,
    icon: LucideIcons.film,
    brandGlyph: null,
  ),
  (
    id: 'artcraft',
    title: 'ArtCraft',
    top: AppTilePalette.artcraft.top,
    bottom: AppTilePalette.artcraft.bottom,
    icon: LucideIcons.paintbrush,
    brandGlyph: null,
  ),
  (
    id: 'vectorcraft',
    title: 'VectorCraft',
    top: AppTilePalette.vectorcraft.top,
    bottom: AppTilePalette.vectorcraft.bottom,
    icon: LucideIcons.penTool,
    brandGlyph: null,
  ),
  (
    id: 'lightcraft',
    title: 'LightCraft',
    top: AppTilePalette.lightcraft.top,
    bottom: AppTilePalette.lightcraft.bottom,
    icon: LucideIcons.sun,
    brandGlyph: null,
  ),
  (
    id: 'effectcraft',
    title: 'EffectCraft',
    top: AppTilePalette.effectcraft.top,
    bottom: AppTilePalette.effectcraft.bottom,
    icon: LucideIcons.wandSparkles,
    brandGlyph: null,
  ),
  (
    id: 'designcraft',
    title: 'DesignCraft',
    top: AppTilePalette.designcraft.top,
    bottom: AppTilePalette.designcraft.bottom,
    icon: LucideIcons.layoutGrid,
    brandGlyph: null,
  ),
  (
    id: 'pdfcraft',
    title: 'PDFCraft',
    top: AppTilePalette.pdfcraft.top,
    bottom: AppTilePalette.pdfcraft.bottom,
    icon: LucideIcons.fileText,
    brandGlyph: null,
  ),
  (
    id: 'wordcraft',
    title: 'WordCraft',
    top: AppTilePalette.wordcraft.top,
    bottom: AppTilePalette.wordcraft.bottom,
    icon: LucideIcons.fileText,
    brandGlyph: null,
  ),
  (
    id: 'soundcraft',
    title: 'SoundCraft',
    top: AppTilePalette.soundcraft.top,
    bottom: AppTilePalette.soundcraft.bottom,
    icon: LucideIcons.music,
    brandGlyph: null,
  ),
  (
    id: 'deckcraft',
    title: 'DeckCraft',
    top: AppTilePalette.deckcraft.top,
    bottom: AppTilePalette.deckcraft.bottom,
    icon: LucideIcons.presentation,
    brandGlyph: null,
  ),
  (
    id: 'cadcraft',
    title: 'CADCraft',
    top: AppTilePalette.cadcraft.top,
    bottom: AppTilePalette.cadcraft.bottom,
    icon: LucideIcons.box,
    brandGlyph: null,
  ),
  (
    id: 'gridcraft',
    title: 'GridCraft',
    top: AppTilePalette.gridcraft.top,
    bottom: AppTilePalette.gridcraft.bottom,
    icon: LucideIcons.table,
    brandGlyph: null,
  ),
  (
    id: 'figcraft',
    title: 'FigCraft',
    top: AppTilePalette.figcraft.top,
    bottom: AppTilePalette.figcraft.bottom,
    icon: LucideIcons.penTool,
    brandGlyph: null,
  ),
  (
    id: 'texturecraft',
    title: 'TextureCraft',
    top: AppTilePalette.texturecraft.top,
    bottom: AppTilePalette.texturecraft.bottom,
    icon: LucideIcons.paintbrush,
    brandGlyph: null,
  ),
  (
    id: 'materialcraft',
    title: 'MaterialCraft',
    top: AppTilePalette.materialcraft.top,
    bottom: AppTilePalette.materialcraft.bottom,
    icon: LucideIcons.layers,
    brandGlyph: null,
  ),
  (
    id: 'solidcraft',
    title: 'SolidCraft',
    top: AppTilePalette.solidcraft.top,
    bottom: AppTilePalette.solidcraft.bottom,
    icon: LucideIcons.boxes,
    brandGlyph: IcBrandGlyph.solidcraftCube,
  ),
  (
    id: 'sculta',
    title: 'Sculta',
    top: AppTilePalette.solidcraft.top,
    bottom: AppTilePalette.solidcraft.bottom,
    icon: LucideIcons.boxes,
    brandGlyph: IcBrandGlyph.solidcraftCube,
  ),
];
