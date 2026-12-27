import 'package:flutter/widgets.dart';
import 'package:flutter_svg/flutter_svg.dart';

import 'package:intochat_os_flutter_shell/theme/ic_app_tile.dart';
import 'package:intochat_os_flutter_shell/theme/ic_asset_resolver.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcBrandIcon extends StatelessWidget {
  const IcBrandIcon({
    super.key,
    required this.assetId,
    this.size = 24,
    this.isAppTile = false,
  });

  final String assetId;
  final double size;
  final bool isAppTile;

  static String resolveAssetPath(String raw, {required bool isAppTile}) =>
      IcAssetResolver.resolve(raw, isAppTile: isAppTile).path;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final resolved = IcAssetResolver.resolve(assetId, isAppTile: isAppTile);
    if (isAppTile) {
      return IcAppTile(brandAsset: assetId, icon: assetId, size: size);
    }
    final useLightWell =
        resolved.needsContrastWell && t.brightness == Brightness.dark;
    Widget inner;
    if (resolved.isSvg) {
      inner = SvgPicture.asset(
        resolved.path,
        width: useLightWell ? size * 0.72 : size,
        height: useLightWell ? size * 0.72 : size,
        fit: BoxFit.contain,
        placeholderBuilder: (_) =>
            IcIcon(name: assetId, size: size * 0.75, color: t.colors.accent),
      );
    } else {
      inner = Image.asset(
        resolved.path,
        width: size,
        height: size,
        fit: BoxFit.contain,
        errorBuilder: (_, _, _) =>
            IcIcon(name: assetId, size: size * 0.75, color: t.colors.accent),
      );
    }
    if (useLightWell) {
      return Container(
        width: size,
        height: size,
        alignment: Alignment.center,
        decoration: BoxDecoration(
          color: const Color(0xFFFFFFFF),
          borderRadius: BorderRadius.circular(size * 0.22),
        ),
        child: inner,
      );
    }
    return ClipRRect(
      borderRadius: BorderRadius.circular(size * 0.22),
      child: inner,
    );
  }
}
