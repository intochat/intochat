import 'package:flutter/material.dart' show Theme;
import 'package:flutter/widgets.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/icons/brand_visuals.dart';
import '../../theme/icons/scene_palette.dart';
import '../../theme/icons/ui_icon.dart' show uiIcon;
import '../../wire/wire_app_ids.dart';
import 'brand_glyph_painters.dart';

/// Bespoke multi-layered vector and SVG brand glyphs for IntoChat OS apps.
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

/// Metadata for an IntoChat OS app icon badge (squircle gradient + vector/SVG glyph).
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

/// First-class squircle app icon badge (`IcAppIcon`) with a two-stop gradient
/// squircle (corner radius 22% of size), 1px specular border, and custom SVG/vector
/// brand glyph or Lucide fallback.
class IcAppIcon extends StatelessWidget {
  const IcAppIcon({
    super.key,
    required this.appId,
    this.icon,
    this.accentHex,
    this.size = 32,
    this.gradientTop,
    this.gradientBottom,
    this.glyphColor,
  });

  final String appId;
  final IconData? icon;
  final String? accentHex;
  final double size;
  final Color? gradientTop;
  final Color? gradientBottom;
  final Color? glyphColor;

  static final List<
    ({
      String id,
      String title,
      Color top,
      Color bottom,
      IconData icon,
      IcBrandGlyph? brandGlyph,
    })
  >
  _artCraftVisuals = [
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
  ];

  static final Map<String, IcAppIconSpec> builtInSpecs = Map.unmodifiable({
    'ino': IcAppIconSpec(
      appId: 'ino',
      title: 'Chat',
      category: 'Social',
      gradientTop: AppTilePalette.ino.top,
      gradientBottom: AppTilePalette.ino.bottom,
      icon: LucideIcons.messageSquare,
    ),
    'aspire': IcAppIconSpec(
      appId: 'aspire',
      title: '.NET Aspire',
      category: 'Developer',
      gradientTop: AppTilePalette.aspire.top,
      gradientBottom: AppTilePalette.aspire.bottom,
      icon: LucideIcons.activity,
      brandGlyph: IcBrandGlyph.aspireLogo,
      pngAsset: BrandVisuals.pngAssetForId('aspire'),
      svgAsset: BrandVisuals.svgAssetForId('aspire'),
    ),
    'muncly': IcAppIconSpec(
      appId: 'muncly',
      title: 'Muncly CRM',
      category: 'Business',
      gradientTop: AppTilePalette.muncly.top,
      gradientBottom: AppTilePalette.muncly.bottom,
      icon: LucideIcons.briefcase,
      svgAsset: BrandVisuals.svgAssetForId('muncly'),
    ),
    'brain': IcAppIconSpec(
      appId: 'brain',
      title: 'Brain',
      category: 'Intelligence',
      gradientTop: AppTilePalette.brain.top,
      gradientBottom: AppTilePalette.brain.bottom,
      icon: LucideIcons.brainCircuit,
      brandGlyph: IcBrandGlyph.brainGraph,
    ),
    'workspace': IcAppIconSpec(
      appId: 'workspace',
      title: 'Workspace',
      category: 'Workspace',
      gradientTop: AppTilePalette.workspace.top,
      gradientBottom: AppTilePalette.workspace.bottom,
      icon: LucideIcons.compass,
      brandGlyph: IcBrandGlyph.workspaceCanvas,
    ),
    'desktop': IcAppIconSpec(
      appId: 'desktop',
      title: 'Desktop',
      category: 'Workspace',
      gradientTop: AppTilePalette.files.top,
      gradientBottom: AppTilePalette.files.bottom,
      icon: LucideIcons.layoutGrid,
      brandGlyph: IcBrandGlyph.workspaceCanvas,
    ),
    'usage': IcAppIconSpec(
      appId: 'usage',
      title: 'Usage',
      category: 'Analytics',
      gradientTop: AppTilePalette.data.top,
      gradientBottom: AppTilePalette.data.bottom,
      icon: LucideIcons.gauge,
      brandGlyph: IcBrandGlyph.dataStudio,
    ),
    'files': IcAppIconSpec(
      appId: 'files',
      title: 'Files',
      category: 'Workspace',
      gradientTop: AppTilePalette.markdraw.top,
      gradientBottom: AppTilePalette.markdraw.bottom,
      icon: LucideIcons.folder,
      brandGlyph: IcBrandGlyph.filesVault,
    ),
    'creator': IcAppIconSpec(
      appId: 'creator',
      title: 'Creator',
      category: 'Studio',
      gradientTop: AppTilePalette.creator.top,
      gradientBottom: AppTilePalette.creator.bottom,
      icon: LucideIcons.wandSparkles,
      brandGlyph: IcBrandGlyph.creatorLoop,
    ),
    'gallery': IcAppIconSpec(
      appId: 'gallery',
      title: 'UI Kit',
      category: 'Developer',
      gradientTop: AppTilePalette.gallery.top,
      gradientBottom: AppTilePalette.gallery.bottom,
      icon: LucideIcons.palette,
      brandGlyph: IcBrandGlyph.uiGallery,
    ),
    'uikit': IcAppIconSpec(
      appId: 'uikit',
      title: 'UI Kit',
      category: 'Developer',
      gradientTop: AppTilePalette.gallery.top,
      gradientBottom: AppTilePalette.gallery.bottom,
      icon: LucideIcons.palette,
      brandGlyph: IcBrandGlyph.uiGallery,
    ),
    'media': IcAppIconSpec(
      appId: 'media',
      title: 'Gallery',
      category: 'Workspace',
      gradientTop: AppTilePalette.photocraft.top,
      gradientBottom: AppTilePalette.filmcraft.bottom,
      icon: LucideIcons.images,
    ),
    'blender': IcAppIconSpec(
      appId: 'blender',
      title: 'Blender',
      category: 'Studio',
      gradientTop: AppTilePalette.deckcraft.top,
      gradientBottom: AppTilePalette.materialcraft.bottom,
      icon: LucideIcons.boxes,
      brandGlyph: IcBrandGlyph.solidcraftCube,
    ),
    'tasks': IcAppIconSpec(
      appId: 'tasks',
      title: 'Tasks',
      category: 'Workspace',
      gradientTop: AppTilePalette.tasks.top,
      gradientBottom: AppTilePalette.tasks.bottom,
      icon: LucideIcons.listTodo,
      brandGlyph: IcBrandGlyph.tasksBoard,
    ),
    'trace': IcAppIconSpec(
      appId: 'trace',
      title: 'Trace',
      category: 'Developer',
      gradientTop: AppTilePalette.trace.top,
      gradientBottom: AppTilePalette.trace.bottom,
      icon: LucideIcons.activity,
      brandGlyph: IcBrandGlyph.traceTelemetry,
    ),
    'friends': IcAppIconSpec(
      appId: 'friends',
      title: 'Friends',
      category: 'Social',
      gradientTop: AppTilePalette.social.top,
      gradientBottom: AppTilePalette.social.bottom,
      icon: LucideIcons.users,
      brandGlyph: IcBrandGlyph.circlesSocial,
    ),
    'post': IcAppIconSpec(
      appId: 'post',
      title: 'Post',
      category: 'Reach',
      gradientTop: AppTilePalette.social.top,
      gradientBottom: AppTilePalette.social.bottom,
      icon: LucideIcons.megaphone,
      brandGlyph: IcBrandGlyph.postReach,
    ),
    'settings': IcAppIconSpec(
      appId: 'settings',
      title: 'Settings',
      category: 'System',
      gradientTop: AppTilePalette.settings.top,
      gradientBottom: AppTilePalette.settings.bottom,
      icon: LucideIcons.slidersHorizontal,
      brandGlyph: IcBrandGlyph.settingsGear,
    ),
    'data': IcAppIconSpec(
      appId: 'data',
      title: 'Data Studio',
      category: 'Analytics',
      gradientTop: AppTilePalette.usage.top,
      gradientBottom: AppTilePalette.usage.bottom,
      icon: LucideIcons.chartSpline,
      brandGlyph: IcBrandGlyph.dataStudio,
    ),
    'datavisualizer': IcAppIconSpec(
      appId: 'datavisualizer',
      title: 'Data Visualizer',
      category: 'Analytics',
      gradientTop: AppTilePalette.usage.top,
      gradientBottom: AppTilePalette.usage.bottom,
      icon: LucideIcons.chartSpline,
      brandGlyph: IcBrandGlyph.dataStudio,
    ),
    'markdraw': IcAppIconSpec(
      appId: 'markdraw',
      title: 'Markdraw',
      category: 'Studio',
      gradientTop: AppTilePalette.emerald.top,
      gradientBottom: AppTilePalette.emerald.bottom,
      icon: LucideIcons.penTool,
      brandGlyph: IcBrandGlyph.markdrawCanvas,
    ),
    for (final entry in _artCraftVisuals)
      entry.id: IcAppIconSpec(
        appId: entry.id,
        title: entry.title,
        category: 'ArtCraft Studio',
        gradientTop: entry.top,
        gradientBottom: entry.bottom,
        icon: entry.icon,
        pngAsset: BrandVisuals.pngAssetForId(entry.id),
        brandGlyph: entry.brandGlyph,
      ),
  });

  static bool isKnownAppId(String rawAppId) =>
      builtInSpecs.containsKey(normalizeAppId(rawAppId));

  static String normalizeAppId(String raw) => normalizeWireAppId(raw);

  /// Resolves an optional rich squircle [IcAppIcon] leading widget when [rawIcon]
  /// or [showAppIcon] identifies an OS/ArtCraft/Brand app icon; otherwise returns `null`
  /// so headless list primitives can fall back to standard Lucide glyphs.
  static Widget? maybeLeadingForListItem({
    required String? rawIcon,
    required bool showAppIcon,
    required bool hasSubtitle,
  }) {
    final raw = rawIcon?.trim() ?? '';
    if (raw.isEmpty) return null;
    final lower = raw.toLowerCase();
    final isRich =
        showAppIcon ||
        lower.startsWith('artcraft:') ||
        lower.startsWith('brand:') ||
        lower.startsWith('provider:') ||
        lower.startsWith('app:') ||
        BrandVisuals.pngAssetForId(lower) != null ||
        BrandVisuals.svgAssetForId(lower) != null ||
        builtInSpecs.containsKey(lower);
    if (!isRich) return null;
    final cleanId = raw.contains(':') ? raw.split(':').last : raw;
    return IcAppIcon(
      appId: cleanId,
      icon: uiIcon(raw),
      size: hasSubtitle ? 34 : 26,
    );
  }

  static final List<(Color, Color, IconData)> _dynamicPalettes = [
    (
      AppTilePalette.emerald.top,
      AppTilePalette.emerald.bottom,
      LucideIcons.sparkles,
    ),
    (
      AppTilePalette.indigo.top,
      AppTilePalette.indigo.bottom,
      LucideIcons.blocks,
    ),
    (
      AppTilePalette.vectorcraft.top,
      AppTilePalette.vectorcraft.bottom,
      LucideIcons.zap,
    ),
    (
      AppTilePalette.trace.top,
      AppTilePalette.trace.bottom,
      LucideIcons.terminal,
    ),
    (
      AppTilePalette.designcraft.top,
      AppTilePalette.designcraft.bottom,
      LucideIcons.rocket,
    ),
    (AppTilePalette.tasks.top, AppTilePalette.tasks.bottom, LucideIcons.cpu),
    (
      AppTilePalette.workspace.top,
      AppTilePalette.workspace.bottom,
      LucideIcons.compass,
    ),
    (AppTilePalette.files.top, AppTilePalette.files.bottom, LucideIcons.globe),
  ];

  static String humanizeAppTitle(String raw) {
    final trimmed = raw.trim();
    if (trimmed.isEmpty) return 'App';
    final known = builtInSpecs[normalizeWireAppId(trimmed)];
    if (known != null) return known.title;
    if (trimmed.contains(' ') || trimmed.toLowerCase() != trimmed) {
      return trimmed;
    }
    if (trimmed == 'helloworld') return 'Hello World';
    if (trimmed == 'btcalert') return 'BTC Alert';
    final words = <String>[];
    var start = 0;
    for (var i = 0; i < trimmed.length; i++) {
      final code = trimmed.codeUnitAt(i);
      if (code == 45 || code == 95 || code == 46) {
        if (i > start) words.add(_capitalize(trimmed.substring(start, i)));
        start = i + 1;
      }
    }
    if (start < trimmed.length) {
      words.add(_capitalize(trimmed.substring(start)));
    }
    return words.isEmpty ? _capitalize(trimmed) : words.join(' ');
  }

  static String _capitalize(String s) =>
      s.isEmpty ? s : '${s[0].toUpperCase()}${s.substring(1)}';

  static Color? tryParseHex(String? hex) {
    if (hex == null || hex.trim().isEmpty) return null;
    final clean = hex.trim().replaceAll('#', '');
    if (clean.length == 6) {
      final v = int.tryParse('FF$clean', radix: 16);
      if (v != null) return Color(v);
    } else if (clean.length == 8) {
      final v = int.tryParse(clean, radix: 16);
      if (v != null) return Color(v);
    }
    return null;
  }

  static IcAppIconSpec resolveSpec(
    String rawAppId, {
    IconData? iconOverride,
    String? accentHex,
    Color? topOverride,
    Color? bottomOverride,
  }) {
    final norm = normalizeAppId(rawAppId);
    final base = builtInSpecs[norm];
    final parsedAccent = tryParseHex(accentHex);

    if (base != null &&
        parsedAccent == null &&
        topOverride == null &&
        (iconOverride == null || iconOverride == base.icon)) {
      return base;
    }

    var hash = 0;
    for (final unit in norm.codeUnits) {
      hash = ((hash * 31) + unit) & 0x7fffffff;
    }
    final dynamicPalette = _dynamicPalettes[hash % _dynamicPalettes.length];
    final isBitcoinApp = norm.contains('btc') || norm.contains('bitcoin');

    final top =
        topOverride ??
        parsedAccent ??
        base?.gradientTop ??
        (isBitcoinApp ? AppTilePalette.bitcoinTop : dynamicPalette.$1);
    final bottom =
        bottomOverride ??
        (parsedAccent != null
            ? Color.lerp(parsedAccent, AppTilePalette.shadeTarget, 0.36)!
            : (base?.gradientBottom ??
                  (isBitcoinApp
                      ? AppTilePalette.bitcoinBottom
                      : dynamicPalette.$2)));

    return IcAppIconSpec(
      appId: norm,
      title: base?.title ?? humanizeAppTitle(rawAppId),
      category: base?.category ?? 'Micro-Apps',
      gradientTop: top,
      gradientBottom: bottom,
      icon:
          iconOverride ??
          base?.icon ??
          (isBitcoinApp ? LucideIcons.coins : dynamicPalette.$3),
      useInoStar:
          base?.useInoStar == true &&
          (iconOverride == null || iconOverride == base?.icon),
      brandGlyph: base?.brandGlyph,
      svgAsset:
          base?.svgAsset ??
          (isBitcoinApp ? BrandVisuals.svgAssetForId('bitcoin') : null),
      pngAsset: base?.pngAsset,
    );
  }

  @override
  Widget build(BuildContext context) {
    final spec = resolveSpec(
      appId,
      iconOverride: icon,
      accentHex: accentHex,
      topOverride: gradientTop,
      bottomOverride: gradientBottom,
    );
    final r = size * 0.22;

    if (spec.pngAsset != null) {
      return Container(
        width: size,
        height: size,
        decoration: BoxDecoration(
          borderRadius: BorderRadius.circular(r),
          boxShadow: [
            BoxShadow(
              color: AppTilePalette.tileShadow,
              blurRadius: size * 0.28,
              offset: Offset(0, size * 0.08),
            ),
          ],
        ),
        child: ClipRRect(
          borderRadius: BorderRadius.circular(r),
          child: Image.asset(
            spec.pngAsset!,
            width: size,
            height: size,
            fit: BoxFit.cover,
            filterQuality: FilterQuality.medium,
          ),
        ),
      );
    }

    final scheme = Theme.of(context).colorScheme;
    final ink = scheme.onSurface;
    final cream = scheme.surface;
    final blue = scheme.primary;
    final isInkTile = appId.hashCode.isEven;
    final tileBg = isInkTile ? ink : cream;
    final tileFg = glyphColor ?? (isInkTile ? cream : ink);

    Widget houseGlyph;
    if (spec.svgAsset != null) {
      houseGlyph = SvgPicture.asset(
        spec.svgAsset!,
        width: size * 0.58,
        height: size * 0.58,
      );
    } else if (spec.brandGlyph != null) {
      houseGlyph = CustomPaint(
        size: Size.square(size * 0.58),
        painter: IcBrandGlyphPainter(
          glyph: spec.brandGlyph!,
          color: tileFg,
          accent: blue,
        ),
      );
    } else {
      houseGlyph = Icon(spec.icon, size: size * 0.56, color: tileFg);
    }

    return Container(
      width: size,
      height: size,
      decoration: BoxDecoration(
        color: tileBg,
        borderRadius: BorderRadius.circular(r),
        border: Border.all(
          color: scheme.outlineVariant,
          width: isInkTile ? 0.75 : 0.5,
        ),
      ),
      child: Stack(
        alignment: Alignment.center,
        children: [
          houseGlyph,
          Positioned(
            right: size * 0.14,
            bottom: size * 0.14,
            child: Container(
              width: size * 0.14,
              height: size * 0.14,
              decoration: BoxDecoration(color: blue, shape: BoxShape.circle),
            ),
          ),
        ],
      ),
    );
  }
}
