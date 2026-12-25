import 'package:flutter/widgets.dart';
import 'package:intochat_os_flutter_shell/src/theme/colors/ui_colors.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import 'package:intochat_os_flutter_shell/src/theme/icons/brand_visuals.dart';
import 'package:intochat_os_flutter_shell/src/theme/icons/scene_palette.dart';
import 'package:intochat_os_flutter_shell/src/theme/icons/ui_icon.dart'
    show uiIcon;

import 'brand_glyph_painters.dart';

part 'ic_app_icon_artcraft_specs.dart';
part 'ic_app_icon_builtin_specs.dart';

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

  static final Map<String, IcAppIconSpec> builtInSpecs = _kBuiltInAppIconSpecs;

  static bool isKnownAppId(String rawAppId) =>
      builtInSpecs.containsKey(normalizeAppId(rawAppId));

  static String normalizeAppId(String raw) {
    final lower = raw.trim().toLowerCase();
    final stripped = lower.startsWith('artcraft:')
        ? lower.substring('artcraft:'.length)
        : lower;
    return stripped == 'friend' ? 'friends' : stripped;
  }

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
    final known = builtInSpecs[normalizeAppId(trimmed)];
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

    final colors = UiColors.of(context);
    final ink = colors.textStrong;
    final cream = colors.surfaceCard;
    final blue = colors.accent;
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
          color: colors.borderHairline,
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
