import 'package:flutter/widgets.dart';
import 'package:flutter_svg/flutter_svg.dart';

import 'package:intochat_os_flutter_shell/theme/ic_asset_resolver.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// 22%-radius squircle brand/studio/app icon tile (UI Kit V8 Page 04).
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

    final rawAsset = brandAsset?.trim();
    final resolved = rawAsset != null && rawAsset.isNotEmpty
        ? IcAssetResolver.resolve(rawAsset, isAppTile: true)
        : null;

    final useLightWell =
        resolved != null &&
        resolved.needsContrastWell &&
        t.brightness == Brightness.dark;
    final bg =
        accentColor ??
        (useLightWell ? t.colors.contrastWell : t.colors.recessed);

    Widget content;
    if (resolved != null) {
      if (resolved.isSvg) {
        content = Padding(
          padding: EdgeInsets.all(size * 0.16),
          child: SvgPicture.asset(
            resolved.path,
            width: size * 0.68,
            height: size * 0.68,
            fit: BoxFit.contain,
          ),
        );
      } else {
        content = ClipRRect(
          borderRadius: radius,
          child: Image.asset(
            resolved.path,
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
