
import 'package:flutter/material.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';

/// Tactile or flat keyboard shortcut cap (`FigCraft` `Display/KeyCap`, `DESIGN.md` §11.10).
/// - Tactile (`flat: false`): `26px` tall, `surfaceCard` fill, `borderInput` 1px top/sides + `2px` bottom keycap lip.
/// - Flat (`flat: true`): `22px` tall, `surfaceSunk` fill, `borderHairline` 1px border (for menu rows & button slots).
/// Always uses Inter with `tnum: true` tabular figures (never monospace).
final class UiKeyCap extends StatelessWidget {
  const UiKeyCap({
    super.key,
    required this.keys,
    this.flat = false,
    this.foregroundOverride,
    this.semanticsId,
  });

  const UiKeyCap.flat(
    this.keys, {
    super.key,
    this.foregroundOverride,
    this.semanticsId,
  }) : flat = true;

  final String keys;
  final bool flat;
  final Color? foregroundOverride;
  final String? semanticsId;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final fg = foregroundOverride ?? c.textMuted;
    final height = flat ? 20.0 : 26.0;
    final cap = Container(
      height: height,
      constraints: BoxConstraints(minWidth: height),
      padding: EdgeInsets.symmetric(horizontal: flat ? 6 : 7),
      alignment: Alignment.center,
      decoration: BoxDecoration(
        color: flat ? c.surfaceSunk.withValues(alpha: 0.75) : c.surfaceCard,
        borderRadius: BorderRadius.circular(tokens.xs),
        border: flat
            ? Border.all(color: c.borderHairline, width: 1)
            : Border(
                top: BorderSide(color: c.borderInput, width: 1),
                left: BorderSide(color: c.borderInput, width: 1),
                right: BorderSide(color: c.borderInput, width: 1),
                bottom: BorderSide(color: c.borderInput, width: 2),
              ),
      ),
      child: Text(
        keys,
        maxLines: 1,
        style: UiType.textStyle(
          flat ? 11.0 : 11.5,
          weight: FontWeight.w600,
          color: fg,
          tnum: true,
        ),
      ),
    );
    if (semanticsId == null) return cap;
    return Semantics(identifier: semanticsId, label: keys, child: cap);
  }
}
