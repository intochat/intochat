// Ported from the design prototype (E:\intochat\design, apps/os chat/sidebar.dart). Copied, not depended on.
import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../primitives/primitives.dart';

/// One thread in the chat sidebar: a 32 px row (44 with a preview line), the
/// active one raised as a card. Status is an icon, never a dot.
class UiSessionRow extends StatefulWidget {
  const UiSessionRow({
    super.key,
    required this.title,
    this.icon,
    this.leading,
    this.preview,
    this.active = false,
    this.unread = 0,
    this.working = false,
    this.trailing,
    this.onTap,
  }) : assert(icon != null || leading != null);

  final String title;
  final IconData? icon;
  final Widget? leading;

  /// The thread's latest line; null draws one line.
  final String? preview;
  final bool active;
  final int unread;
  final bool working;

  /// A word at the right ("Pinned" is shown as a pin icon by the caller instead).
  final Widget? trailing;
  final VoidCallback? onTap;

  @override
  State<UiSessionRow> createState() => _UiSessionRowState();
}

class _UiSessionRowState extends State<UiSessionRow> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final active = widget.active;
    final preview = widget.preview?.trim();
    final hasPreview = preview != null && preview.isNotEmpty;
    final row = AnimatedContainer(
      duration: UiMotionTokens.fast,
      constraints: BoxConstraints(minHeight: hasPreview ? 48 : 34),
      margin: const EdgeInsets.symmetric(vertical: 1),
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
      decoration: BoxDecoration(
        color: active
            ? c.surfaceCard
            : (_hover ? c.hoverOverlay : UiColors.transparent),
        borderRadius: BorderRadius.circular(UiRadius.sm),
        border: active ? Border.all(color: c.borderHairline) : null,
        boxShadow: active ? UiShadows.sm(c) : null,
      ),
      child: Row(
        children: [
          widget.leading ??
              Icon(
                widget.icon!,
                size: 15,
                color: active ? c.textStrong : c.textMuted,
              ),
          const SizedBox(width: 10),
          Expanded(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              mainAxisAlignment: MainAxisAlignment.center,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  widget.title,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    13,
                    weight: active || widget.unread > 0
                        ? FontWeight.w600
                        : FontWeight.w500,
                    color: active ? c.textStrong : c.textBody,
                  ),
                ),
                if (hasPreview)
                  Text(
                    preview,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(12.5, color: c.textMuted),
                  ),
              ],
            ),
          ),
          if (widget.working)
            Padding(
              padding: const EdgeInsets.only(left: 6),
              child: WorkingSpinner(size: 12, color: c.working),
            )
          else if (widget.unread > 0)
            Padding(
              padding: const EdgeInsets.only(left: 6),
              child: Text(
                '${widget.unread}',
                style: UiType.textStyle(
                  12,
                  weight: FontWeight.w600,
                  color: c.accent,
                  tnum: true,
                ),
              ),
            )
          else if (widget.trailing != null)
            Padding(
              padding: const EdgeInsets.only(left: 6),
              child: widget.trailing,
            ),
        ],
      ),
    );

    return Semantics(
      button: true,
      selected: active,
      label: hasPreview ? '${widget.title}, $preview' : widget.title,
      child: MouseRegion(
        cursor: widget.onTap == null
            ? MouseCursor.defer
            : SystemMouseCursors.click,
        onEnter: (_) => setState(() => _hover = true),
        onExit: (_) => setState(() => _hover = false),
        child: GestureDetector(
          behavior: HitTestBehavior.opaque,
          onTap: widget.onTap,
          child: row,
        ),
      ),
    );
  }
}

/// A sidebar section heading ("Friends & rooms", "Today") with an optional
/// icon action at the right.
class UiSidebarHeading extends StatelessWidget {
  const UiSidebarHeading(this.text, {super.key, this.action});

  final String text;
  final Widget? action;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.fromLTRB(8, 14, 4, 4),
      child: Row(
        children: [
          Expanded(
            child: Text(
              text.toUpperCase(),
              style: UiType.textStyle(
                11.5,
                weight: FontWeight.w700,
                color: c.textMuted,
                letterSpacing: 0.6,
              ),
            ),
          ),
          ?action,
        ],
      ),
    );
  }
}

/// The Ino app tile: the messages glyph on an ink tile (SPEC §3), used where
/// Ino needs a face instead of a letter avatar.
class UiInoTile extends StatelessWidget {
  const UiInoTile({super.key, this.size = 32});

  final double size;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      width: size,
      height: size,
      decoration: BoxDecoration(
        color: c.surfaceInk,
        borderRadius: BorderRadius.circular(size * 0.28),
      ),
      child: Icon(
        LucideIcons.messagesSquare,
        size: size * 0.52,
        color: c.onInk,
      ),
    );
  }
}
