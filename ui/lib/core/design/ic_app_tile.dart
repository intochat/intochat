import 'package:flutter/widgets.dart';
import 'package:flutter_svg/flutter_svg.dart';

import 'ic_icon.dart';
import 'ic_theme.dart';

/// 22%-radius squircle brand/studio/app icon tile (DESIGN.md §4).
final class IcAppTile extends StatelessWidget {
  const IcAppTile({
    super.key,
    this.brandAsset,
    this.icon = 'box',
    this.size = 36,
    this.accentColor,
  });

  final String? brandAsset;
  final String icon;
  final double size;
  final Color? accentColor;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final radius = BorderRadius.circular(size * 0.22);
    final bg = accentColor ?? t.colors.recessed;

    Widget content;
    final rawAsset = brandAsset?.trim();
    final asset = rawAsset != null && rawAsset.isNotEmpty
        ? _preferSvg(rawAsset)
        : null;
    if (asset != null && asset.isNotEmpty) {
      if (asset.endsWith('.svg')) {
        content = Padding(
          padding: EdgeInsets.all(size * 0.16),
          child: SvgPicture.asset(
            asset,
            width: size * 0.68,
            height: size * 0.68,
            fit: BoxFit.contain,
          ),
        );
      } else {
        content = ClipRRect(
          borderRadius: radius,
          child: Image.asset(
            asset,
            width: size,
            height: size,
            fit: BoxFit.cover,
            errorBuilder: (_, _, _) =>
                IcIcon(name: icon, size: size * 0.5, color: t.colors.accent),
          ),
        );
      }
    } else {
      content = IcIcon(name: icon, size: size * 0.48, color: t.colors.accent);
    }

    return Container(
      width: size,
      height: size,
      alignment: Alignment.center,
      decoration: BoxDecoration(
        color: bg,
        borderRadius: radius,
        border: Border.all(color: t.colors.border),
      ),
      child: content,
    );
  }

  static String _preferSvg(String raw) {
    if (raw.endsWith('.svg') ||
        raw.contains('assets/brands/artcraft/') ||
        raw.contains('assets/icons/mascots/')) {
      return raw;
    }
    if (raw.startsWith('assets/icons/apps/') && raw.endsWith('.png')) {
      final leaf = raw.substring('assets/icons/apps/'.length, raw.length - 4);
      return 'assets/icons/svg/$leaf.svg';
    }
    if (raw.startsWith('assets/icons/brands/') && raw.endsWith('.png')) {
      final leaf = raw.substring('assets/icons/brands/'.length, raw.length - 4);
      return 'assets/icons/svg/$leaf.svg';
    }
    return raw;
  }
}
