import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_brand_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcHyperlinkPill extends StatelessWidget {
  const IcHyperlinkPill({
    super.key,
    required this.label,
    this.appIcon,
    this.brandAsset,
    this.inlineLink = false,
    this.onPressed,
    this.semanticsId,
  });

  final String label;
  final String? appIcon, brandAsset, semanticsId;
  final bool inlineLink;
  final VoidCallback? onPressed;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return NakedButton(
      onPressed: onPressed,
      semanticLabel: semanticsId ?? label,
      builder: (_, state, _) {
        final fg = state.isHovered ? t.colors.accentHover : t.colors.accent;
        if (inlineLink) {
          return Container(
            padding: const EdgeInsets.symmetric(horizontal: 2, vertical: 1),
            decoration: BoxDecoration(
              borderRadius: BorderRadius.circular(t.radii.sm),
              boxShadow: state.isFocused ? t.focusRing : const [],
            ),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              spacing: 4,
              children: [
                if (brandAsset != null && brandAsset!.isNotEmpty)
                  IcBrandIcon(assetId: brandAsset!, size: 14)
                else if (appIcon != null && appIcon!.isNotEmpty)
                  IcIcon(name: appIcon!, size: 13, color: fg),
                Text(
                  label,
                  style: t.type.captionStrong.copyWith(
                    color: fg,
                    decoration: state.isHovered
                        ? TextDecoration.underline
                        : TextDecoration.none,
                    decorationColor: fg,
                  ),
                ),
              ],
            ),
          );
        }
        return AnimatedContainer(
          duration: t.motion.micro,
          curve: t.motion.easeOut,
          padding: EdgeInsets.symmetric(horizontal: t.space.p10, vertical: 4),
          decoration: BoxDecoration(
            color: state.isHovered
                ? t.colors.accent.withValues(alpha: 0.16)
                : t.colors.accentSoft,
            borderRadius: BorderRadius.circular(t.radii.pill),
            border: Border.all(
              color: state.isFocused
                  ? t.colors.accent
                  : t.colors.accent.withValues(alpha: 0.18),
              width: state.isFocused ? 1.5 : 1.0,
            ),
            boxShadow: state.isFocused ? t.focusRing : const [],
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            spacing: 6,
            children: [
              if (brandAsset != null && brandAsset!.isNotEmpty)
                IcBrandIcon(assetId: brandAsset!, size: 16)
              else if (appIcon != null && appIcon!.isNotEmpty)
                IcIcon(name: appIcon!, size: 13, color: fg),
              Text(label, style: t.type.captionStrong.copyWith(color: fg)),
            ],
          ),
        );
      },
    );
  }
}
