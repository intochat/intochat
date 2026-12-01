import 'dart:math' as math;

import 'package:flutter/widgets.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../theme/brand_visuals.dart';
import '../theme/scene_palette.dart';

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
  calculatorGrid,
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
      title: 'UI Gallery',
      category: 'Studio',
      gradientTop: AppTilePalette.gallery.top,
      gradientBottom: AppTilePalette.gallery.bottom,
      icon: LucideIcons.palette,
      brandGlyph: IcBrandGlyph.uiGallery,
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
    'calculator': IcAppIconSpec(
      appId: 'calculator',
      title: 'Calculator',
      category: 'Utilities',
      gradientTop: AppTilePalette.workspace.top,
      gradientBottom: AppTilePalette.workspace.bottom,
      icon: LucideIcons.calculator,
      brandGlyph: IcBrandGlyph.calculatorGrid,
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

  static const Map<String, String> _appIdAliases = {
    'assistant': 'ino',
    'ino studio': 'ino',
    'ino.studio': 'ino',
    'brain graph': 'brain',
    'home': 'desktop',
    'token usage': 'usage',
    'file': 'files',
    'file vault': 'files',
    'task': 'tasks',
    'trace': 'trace',
    'system traces': 'trace',
    'excalidraw': 'markdraw',
    'videocraft': 'filmcraft',
    'studio': 'creator',
    'ui gallery': 'gallery',
    'friend': 'friends',
    'publish': 'post',
    'setting': 'settings',
    'calc': 'calculator',
    'data visualizer': 'datavisualizer',
    'data studio': 'data',
  };

  static String normalizeAppId(String raw) {
    final lower = raw.trim().toLowerCase();
    if (builtInSpecs.containsKey(lower)) return lower;
    final aliased = _appIdAliases[lower];
    if (aliased != null) return aliased;
    if (lower.startsWith('artcraft:')) {
      final candidate = lower.substring('artcraft:'.length);
      if (builtInSpecs.containsKey(candidate)) return candidate;
    }
    return lower;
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
    final known =
        builtInSpecs[_appIdAliases[trimmed.toLowerCase()] ??
            trimmed.toLowerCase()];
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
    final fg = glyphColor ?? spec.glyphColor;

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

    Widget glyphWidget;
    if (spec.svgAsset != null) {
      glyphWidget = SvgPicture.asset(
        spec.svgAsset!,
        width: size * 0.64,
        height: size * 0.64,
      );
    } else if (spec.brandGlyph != null) {
      glyphWidget = CustomPaint(
        size: Size.square(size * 0.62),
        painter: _IcBrandGlyphPainter(
          glyph: spec.brandGlyph!,
          color: fg,
          accent: spec.gradientTop,
        ),
      );
    } else if (spec.useInoStar) {
      glyphWidget = CustomPaint(
        size: Size.square(size * 0.56),
        painter: _InoStarPainter(color: fg),
      );
    } else {
      glyphWidget = Icon(spec.icon, size: size * 0.52, color: fg);
    }

    return Container(
      width: size,
      height: size,
      decoration: BoxDecoration(
        borderRadius: BorderRadius.circular(r),
        gradient: LinearGradient(
          begin: Alignment.topLeft,
          end: Alignment.bottomRight,
          colors: [spec.gradientTop, spec.gradientBottom],
        ),
        border: Border.all(color: AppTilePalette.tileBorder, width: 1),
        boxShadow: [
          BoxShadow(
            color: AppTilePalette.tileShadow,
            blurRadius: size * 0.28,
            offset: Offset(0, size * 0.08),
          ),
        ],
      ),
      alignment: Alignment.center,
      child: glyphWidget,
    );
  }
}

class _IcBrandGlyphPainter extends CustomPainter {
  const _IcBrandGlyphPainter({
    required this.glyph,
    required this.color,
    required this.accent,
  });

  final IcBrandGlyph glyph;
  final Color color;
  final Color accent;

  @override
  void paint(Canvas canvas, Size size) {
    final w = size.width;
    final h = size.height;
    final cx = w / 2;
    final cy = h / 2;
    final stroke = Paint()
      ..color = color
      ..style = PaintingStyle.stroke
      ..strokeWidth = math.max(1.5, w * 0.095)
      ..strokeCap = StrokeCap.round
      ..strokeJoin = StrokeJoin.round;
    final fill = Paint()
      ..color = color
      ..style = PaintingStyle.fill;
    final softFill = Paint()
      ..color = color.withValues(alpha: 0.30)
      ..style = PaintingStyle.fill;
    final badgeAccent = Paint()
      ..color = AppTilePalette.inoStarGold
      ..style = PaintingStyle.fill;

    switch (glyph) {
      case IcBrandGlyph.inoStar:
        const _InoStarPainter(color: AppTilePalette.glyphWhite)
            .paint(canvas, size);
        return;

      case IcBrandGlyph.aspireLogo:
        // Geometric faceted pyramid inspired by .NET Aspire icon
        final p1 = Path()
          ..moveTo(cx, h * 0.08)
          ..lineTo(w * 0.92, h * 0.86)
          ..lineTo(w * 0.08, h * 0.86)
          ..close();
        canvas.drawPath(p1, Paint()..color = AppTilePalette.aspireDeep);
        final p2 = Path()
          ..moveTo(cx, h * 0.32)
          ..lineTo(w * 0.76, h * 0.86)
          ..lineTo(w * 0.24, h * 0.86)
          ..close();
        canvas.drawPath(p2, Paint()..color = AppTilePalette.aspireMid);
        final p3 = Path()
          ..moveTo(cx * 0.72, h * 0.56)
          ..lineTo(cx * 1.15, h * 0.86)
          ..lineTo(w * 0.14, h * 0.86)
          ..close();
        canvas.drawPath(p3, Paint()..color = AppTilePalette.aspireLight);
        return;

      case IcBrandGlyph.brainGraph:
        // 3D Neural constellation with glowing core and synaptic links
        final nodes = <Offset>[
          Offset(cx, cy),
          Offset(w * 0.20, h * 0.24),
          Offset(w * 0.82, h * 0.26),
          Offset(w * 0.22, h * 0.78),
          Offset(w * 0.80, h * 0.76),
          Offset(cx, h * 0.12),
        ];
        final linkPaint = Paint()
          ..color = color.withValues(alpha: 0.55)
          ..strokeWidth = math.max(1.2, w * 0.065);
        for (var i = 1; i < nodes.length; i++) {
          canvas.drawLine(nodes[0], nodes[i], linkPaint);
        }
        canvas.drawLine(nodes[1], nodes[5], linkPaint);
        canvas.drawLine(nodes[2], nodes[5], linkPaint);
        canvas.drawLine(nodes[1], nodes[3], linkPaint);
        canvas.drawLine(nodes[2], nodes[4], linkPaint);
        canvas.drawCircle(nodes[0], w * 0.17, fill);
        for (var i = 1; i < nodes.length; i++) {
          canvas.drawCircle(nodes[i], w * 0.095, i == 5 ? badgeAccent : fill);
        }
        return;

      case IcBrandGlyph.workspaceCanvas:
        // Infinite spatial canvas grid + floating window cards
        final r1 = RRect.fromRectAndRadius(
          Rect.fromLTWH(w * 0.08, h * 0.14, w * 0.52, h * 0.42),
          Radius.circular(w * 0.10),
        );
        final r2 = RRect.fromRectAndRadius(
          Rect.fromLTWH(w * 0.40, h * 0.44, w * 0.52, h * 0.42),
          Radius.circular(w * 0.10),
        );
        canvas.drawRRect(r1, softFill);
        canvas.drawRRect(r1, stroke);
        canvas.drawRRect(r2, fill);
        canvas.drawCircle(Offset(w * 0.78, h * 0.22), w * 0.08, badgeAccent);
        return;

      case IcBrandGlyph.filesVault:
        final folder = Path()
          ..moveTo(w * 0.10, h * 0.24)
          ..lineTo(w * 0.42, h * 0.24)
          ..lineTo(w * 0.52, h * 0.36)
          ..lineTo(w * 0.90, h * 0.36)
          ..lineTo(w * 0.90, h * 0.82)
          ..lineTo(w * 0.10, h * 0.82)
          ..close();
        canvas.drawPath(folder, softFill);
        canvas.drawPath(folder, stroke);
        canvas.drawLine(
          Offset(w * 0.26, h * 0.58),
          Offset(w * 0.74, h * 0.58),
          stroke,
        );
        return;

      case IcBrandGlyph.dataStudio:
        // Rising analytics bars + spline curve
        canvas.drawRRect(
          RRect.fromRectAndRadius(
            Rect.fromLTWH(w * 0.14, h * 0.54, w * 0.16, h * 0.34),
            Radius.circular(w * 0.04),
          ),
          softFill,
        );
        canvas.drawRRect(
          RRect.fromRectAndRadius(
            Rect.fromLTWH(w * 0.42, h * 0.38, w * 0.16, h * 0.50),
            Radius.circular(w * 0.04),
          ),
          softFill,
        );
        canvas.drawRRect(
          RRect.fromRectAndRadius(
            Rect.fromLTWH(w * 0.70, h * 0.22, w * 0.16, h * 0.66),
            Radius.circular(w * 0.04),
          ),
          fill,
        );
        final curve = Path()
          ..moveTo(w * 0.14, h * 0.42)
          ..quadraticBezierTo(w * 0.45, h * 0.12, w * 0.84, h * 0.16);
        canvas.drawPath(curve, stroke);
        return;

      case IcBrandGlyph.markdrawCanvas:
        // Freehand vector nib + diagram node link
        canvas.drawRRect(
          RRect.fromRectAndRadius(
            Rect.fromLTWH(w * 0.10, h * 0.14, w * 0.36, h * 0.28),
            Radius.circular(w * 0.06),
          ),
          stroke,
        );
        canvas.drawCircle(Offset(w * 0.74, h * 0.72), w * 0.18, fill);
        canvas.drawLine(
          Offset(w * 0.46, h * 0.28),
          Offset(w * 0.60, h * 0.58),
          stroke,
        );
        return;

      case IcBrandGlyph.creatorLoop:
        // Self-improving infinity / loop + spark
        canvas.drawArc(
          Rect.fromCircle(center: Offset(cx, cy), radius: w * 0.36),
          -math.pi * 0.8,
          math.pi * 1.45,
          false,
          stroke,
        );
        canvas.drawCircle(Offset(cx, cy), w * 0.14, fill);
        canvas.drawCircle(Offset(w * 0.80, h * 0.22), w * 0.10, badgeAccent);
        return;

      case IcBrandGlyph.uiGallery:
        // 4-quadrant swatch grid
        final g = w * 0.34;
        canvas.drawRRect(
          RRect.fromRectAndRadius(
            Rect.fromLTWH(w * 0.12, h * 0.12, g, g),
            Radius.circular(w * 0.08),
          ),
          fill,
        );
        canvas.drawRRect(
          RRect.fromRectAndRadius(
            Rect.fromLTWH(w * 0.54, h * 0.12, g, g),
            Radius.circular(w * 0.08),
          ),
          badgeAccent,
        );
        canvas.drawRRect(
          RRect.fromRectAndRadius(
            Rect.fromLTWH(w * 0.12, h * 0.54, g, g),
            Radius.circular(w * 0.08),
          ),
          softFill,
        );
        canvas.drawRRect(
          RRect.fromRectAndRadius(
            Rect.fromLTWH(w * 0.54, h * 0.54, g, g),
            Radius.circular(w * 0.08),
          ),
          stroke,
        );
        return;

      case IcBrandGlyph.tasksBoard:
        final check = Path()
          ..moveTo(w * 0.18, h * 0.52)
          ..lineTo(w * 0.40, h * 0.74)
          ..lineTo(w * 0.84, h * 0.26);
        canvas.drawPath(check, stroke..strokeWidth = math.max(2.0, w * 0.12));
        return;

      case IcBrandGlyph.traceTelemetry:
        final pulse = Path()
          ..moveTo(w * 0.08, cy)
          ..lineTo(w * 0.30, cy)
          ..lineTo(w * 0.44, h * 0.18)
          ..lineTo(w * 0.60, h * 0.82)
          ..lineTo(w * 0.72, cy)
          ..lineTo(w * 0.92, cy);
        canvas.drawPath(pulse, stroke);
        return;

      case IcBrandGlyph.postReach:
        final plane = Path()
          ..moveTo(w * 0.12, h * 0.46)
          ..lineTo(w * 0.88, h * 0.16)
          ..lineTo(w * 0.62, h * 0.86)
          ..lineTo(w * 0.44, h * 0.58)
          ..close();
        canvas.drawPath(plane, softFill);
        canvas.drawPath(plane, stroke);
        return;

      case IcBrandGlyph.circlesSocial:
        canvas.drawCircle(Offset(w * 0.38, cy), w * 0.26, stroke);
        canvas.drawCircle(Offset(w * 0.64, cy), w * 0.26, softFill);
        canvas.drawCircle(Offset(w * 0.64, cy), w * 0.26, stroke);
        return;

      case IcBrandGlyph.calculatorGrid:
        canvas.drawRRect(
          RRect.fromRectAndRadius(
            Rect.fromLTWH(w * 0.16, h * 0.12, w * 0.68, h * 0.76),
            Radius.circular(w * 0.10),
          ),
          stroke,
        );
        canvas.drawLine(
          Offset(w * 0.30, h * 0.32),
          Offset(w * 0.70, h * 0.32),
          stroke,
        );
        canvas.drawCircle(Offset(w * 0.36, h * 0.56), w * 0.06, fill);
        canvas.drawCircle(Offset(w * 0.64, h * 0.56), w * 0.06, fill);
        canvas.drawCircle(Offset(w * 0.36, h * 0.72), w * 0.06, fill);
        canvas.drawCircle(Offset(w * 0.64, h * 0.72), w * 0.06, badgeAccent);
        return;

      case IcBrandGlyph.settingsGear:
        canvas.drawCircle(Offset(cx, cy), w * 0.22, stroke);
        for (var i = 0; i < 6; i++) {
          final a = i * math.pi / 3;
          canvas.drawLine(
            Offset(cx + math.cos(a) * w * 0.26, cy + math.sin(a) * h * 0.26),
            Offset(cx + math.cos(a) * w * 0.40, cy + math.sin(a) * h * 0.40),
            stroke,
          );
        }
        return;

      case IcBrandGlyph.solidcraftCube:
        // Isometric 3D cube
        final top = Path()
          ..moveTo(cx, h * 0.12)
          ..lineTo(w * 0.86, h * 0.32)
          ..lineTo(cx, h * 0.52)
          ..lineTo(w * 0.14, h * 0.32)
          ..close();
        canvas.drawPath(top, fill);
        canvas.drawPath(top, stroke);
        final left = Path()
          ..moveTo(w * 0.14, h * 0.32)
          ..lineTo(cx, h * 0.52)
          ..lineTo(cx, h * 0.88)
          ..lineTo(w * 0.14, h * 0.68)
          ..close();
        canvas.drawPath(left, softFill);
        canvas.drawPath(left, stroke);
        final right = Path()
          ..moveTo(w * 0.86, h * 0.32)
          ..lineTo(cx, h * 0.52)
          ..lineTo(cx, h * 0.88)
          ..lineTo(w * 0.86, h * 0.68)
          ..close();
        canvas.drawPath(right, stroke);
        return;
    }
  }

  @override
  bool shouldRepaint(covariant _IcBrandGlyphPainter old) =>
      old.glyph != glyph || old.color != color || old.accent != accent;
}

class _InoStarPainter extends CustomPainter {
  const _InoStarPainter({required this.color});
  final Color color;

  @override
  void paint(Canvas canvas, Size size) {
    final cx = size.width / 2;
    final cy = size.height / 2;
    final r = size.width / 2;
    final inner = r * 0.26;
    final path = Path();
    for (int i = 0; i < 8; i++) {
      final a = i * math.pi / 4 - math.pi / 2;
      final rad = i.isEven ? r : inner;
      final x = cx + math.cos(a) * rad;
      final y = cy + math.sin(a) * rad;
      if (i == 0) {
        path.moveTo(x, y);
      } else {
        path.lineTo(x, y);
      }
    }
    path.close();
    canvas.drawPath(path, Paint()..color = color);
    canvas.drawCircle(
      Offset(cx + r * 0.58, cy - r * 0.58),
      r * 0.13,
      Paint()..color = color.withValues(alpha: 0.85),
    );
  }

  @override
  bool shouldRepaint(covariant _InoStarPainter old) => old.color != color;
}
