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
    final asset = brandAsset?.trim();
    if (asset != null && asset.isNotEmpty) {
      if (asset.endsWith('.svg')) {
        content = Padding(
          padding: EdgeInsets.all(size * 0.18),
          child: SvgPicture.asset(
            asset,
            width: size * 0.64,
            height: size * 0.64,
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
}
