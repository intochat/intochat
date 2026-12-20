import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../../primitives/primitives.dart';
import '../../../theme/colors/ui_colors.dart';
import '../../../theme/mix/ui_theme.dart';
import '../../../theme/tokens/ui_shadows.dart';
import '../../../theme/tokens/ui_tokens.dart';
import '../../keys.dart';
import '../card_shell.dart';

part 'file_card_body.dart';

class FileRef {
  const FileRef({
    required this.name,
    required this.path,
    required this.icon,
    this.size = '',
    this.where = '',
  });

  final String name;

  final String path;
  final IconData icon;
  final String size;

  final String where;
}

class FileChip extends StatefulWidget {
  const FileChip({
    super.key,
    required this.file,
    this.onTap,
    this.onRemove,
    this.missing = false,
  });

  final FileRef file;
  final VoidCallback? onTap;

  final VoidCallback? onRemove;

  final bool missing;

  @override
  State<FileChip> createState() => _FileChipState();
}

class _FileChipState extends State<FileChip> {
  final _portal = OverlayPortalController();
  final _link = LayerLink();
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final f = widget.file;
    final fg = widget.missing ? c.textMuted : c.textStrong;
    final hasOverlay = Overlay.maybeOf(context) != null;

    final chipBody = Stop(
      onActivate: widget.onTap,
      builder: (context, v) => GestureDetector(
        onTap: widget.onTap,
        child: SelectionRing(
          on: v.selected,
          radius: tokens.sm,
          child: AnimatedContainer(
            duration: tokens.fast,
            height: 28,
            padding: EdgeInsets.only(
              left: 8,
              right: widget.onRemove == null ? 10 : 4,
            ),
            decoration: BoxDecoration(
              color: _hover && widget.onTap != null
                  ? c.accentTint
                  : c.surfaceCard,
              borderRadius: BorderRadius.circular(tokens.sm),
              border: Border.all(
                color: _hover && widget.onTap != null
                    ? c.accent
                    : c.borderInput,
              ),
            ),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                Icon(
                  f.icon,
                  size: 14,
                  color: widget.missing ? c.textMuted : c.accent,
                ),
                const SizedBox(width: 6),
                ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 260),
                  child: Text(
                    f.name,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style:
                        UiType.textStyle(
                          12.5,
                          weight: FontWeight.w600,
                          color: fg,
                        ).copyWith(
                          decoration: widget.missing
                              ? TextDecoration.lineThrough
                              : null,
                          decorationColor: c.textMuted,
                        ),
                  ),
                ),
                if (widget.onRemove != null) ...[
                  const SizedBox(width: 2),
                  Stop(
                    onActivate: widget.onRemove,
                    builder: (context, v) => GestureDetector(
                      onTap: widget.onRemove,
                      child: MouseRegion(
                        cursor: SystemMouseCursors.click,
                        child: Container(
                          padding: const EdgeInsets.all(4),
                          decoration: BoxDecoration(
                            color: v.selected ? c.accent : null,
                            borderRadius: BorderRadius.circular(tokens.xs),
                          ),
                          child: Icon(
                            LucideIcons.x,
                            size: 13,
                            color: v.selected ? c.onAccent : c.textMuted,
                          ),
                        ),
                      ),
                    ),
                  ),
                ],
              ],
            ),
          ),
        ),
      ),
    );

    return MouseRegion(
      cursor: widget.onTap == null
          ? MouseCursor.defer
          : SystemMouseCursors.click,
      onEnter: (_) {
        setState(() => _hover = true);
        if (hasOverlay) {
          Future.delayed(const Duration(milliseconds: 380), () {
            if (mounted && _hover && !_portal.isShowing) _portal.show();
          });
        }
      },
      onExit: (_) {
        setState(() => _hover = false);
        if (_portal.isShowing) _portal.hide();
      },
      child: hasOverlay
          ? CompositedTransformTarget(
              link: _link,
              child: OverlayPortal(
                controller: _portal,
                overlayChildBuilder: (_) => CompositedTransformFollower(
                  link: _link,
                  targetAnchor: Alignment.topLeft,
                  followerAnchor: Alignment.bottomLeft,
                  offset: const Offset(0, -6),
                  child: Align(
                    alignment: Alignment.bottomLeft,
                    widthFactor: 1,
                    heightFactor: 1,
                    child: IgnorePointer(
                      child: Container(
                        constraints: const BoxConstraints(maxWidth: 420),
                        padding: const EdgeInsets.symmetric(
                          horizontal: 8,
                          vertical: 5,
                        ),
                        decoration: BoxDecoration(
                          color: c.isDark ? c.surfaceCard : c.surfaceInk,
                          borderRadius: BorderRadius.circular(tokens.xs),
                          border: c.isDark
                              ? Border.all(color: c.borderHairline)
                              : null,
                          boxShadow: UiShadows.sm(c),
                        ),
                        child: Text(
                          widget.missing ? '${f.path}  ·  in Trash' : f.path,
                          style: UiType.textStyle(
                            12,
                            weight: FontWeight.w500,
                            color: c.isDark ? c.textStrong : c.onInk,
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
                child: chipBody,
              ),
            )
          : chipBody,
    );
  }
}

