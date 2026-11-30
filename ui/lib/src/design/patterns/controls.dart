// Ported from the design prototype (E:\intochat\design, packages/ui). Copied, not depended on.
import 'dart:async';

import 'package:flutter/widgets.dart';

import '../../theme/ui_colors.dart';
import '../../theme/wire_node_values.dart' show UiNodeTone;
import '../../theme/ui_shadows.dart';
import '../../theme/ui_theme.dart';
import '../../theme/ui_tokens.dart';

/// Compact framed tag / status pill (DESIGN.md §11.8).
class UiTag extends StatelessWidget {
  const UiTag(
    this.label, {
    super.key,
    this.tone = UiNodeTone.neutral,
    this.icon,
    this.trailing,
    this.selected = false,
    this.onTap,
  });

  final String label;
  final UiNodeTone tone;
  final IconData? icon;
  final String? trailing;
  final bool selected;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final (bg, fg, borderColor) = switch (tone) {
      UiNodeTone.neutral => (c.surfaceSunk, c.textBody, c.borderHairline),
      UiNodeTone.accent => (
        c.accentTint,
        c.accent,
        c.accent.withValues(alpha: 0.4),
      ),
      UiNodeTone.done => (c.doneBg, c.done, c.done.withValues(alpha: 0.25)),
      UiNodeTone.working => (
        c.workingBg,
        c.working,
        c.working.withValues(alpha: 0.25),
      ),
      UiNodeTone.error => (c.errorBg, c.error, c.error.withValues(alpha: 0.25)),
    };
    final iconColor = tone == UiNodeTone.neutral ? c.textMuted : fg;
    final chip = Container(
      height: 22,
      padding: const EdgeInsets.symmetric(horizontal: 8),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(UiRadius.xs),
        border: Border.all(
          color: selected ? c.accent : borderColor,
          width: selected ? 1.5 : 1,
        ),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (icon != null) ...[
            Icon(icon, size: 12, color: iconColor),
            const SizedBox(width: 4),
          ],
          Text(
            label,
            style: UiType.textStyle(
              12,
              weight: FontWeight.w600,
              color: fg,
              tnum: true,
            ),
          ),
          if (trailing != null) ...[
            const SizedBox(width: 4),
            Text(
              trailing!,
              style: UiType.textStyle(12, color: c.textMuted, tnum: true),
            ),
          ],
        ],
      ),
    );
    if (onTap == null) return chip;
    return MouseRegion(
      cursor: SystemMouseCursors.click,
      child: GestureDetector(onTap: onTap, child: chip),
    );
  }
}

/// Square icon button with hover fill and optional hover hint (DESIGN.md §11.2).
class UiIconBtn extends StatefulWidget {
  const UiIconBtn({
    super.key,
    required this.icon,
    required this.onTap,
    this.hint,
    this.size = 28,
    this.iconSize = 16,
    this.active = false,
  });

  final IconData icon;
  final VoidCallback? onTap;
  final String? hint;
  final double size;
  final double iconSize;
  final bool active;

  @override
  State<UiIconBtn> createState() => _IcIconBtnState();
}

class _IcIconBtnState extends State<UiIconBtn> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final btn = Semantics(
      container: true,
      button: true,
      enabled: widget.onTap != null,
      label: widget.hint,
      child: MouseRegion(
        cursor: widget.onTap == null
            ? MouseCursor.defer
            : SystemMouseCursors.click,
        onEnter: (_) => setState(() => _hover = true),
        onExit: (_) => setState(() => _hover = false),
        child: GestureDetector(
          behavior: HitTestBehavior.opaque,
          onTap: widget.onTap,
          child: AnimatedContainer(
            duration: UiMotionTokens.fast,
            width: widget.size,
            height: widget.size,
            decoration: BoxDecoration(
              color: widget.active
                  ? c.accentTint
                  : _hover
                  ? c.selectedOverlay
                  : UiColors.transparent,
              borderRadius: BorderRadius.circular(UiRadius.sm),
            ),
            child: Icon(
              widget.icon,
              size: widget.iconSize,
              color: widget.active
                  ? c.accent
                  : (_hover ? c.textStrong : c.textMuted),
            ),
          ),
        ),
      ),
    );
    return widget.hint == null
        ? btn
        : UiHoverHint(label: widget.hint!, child: btn);
  }
}

/// Small label shown under (or above) a widget while hovered (DESIGN.md §10.8).
class UiHoverHint extends StatefulWidget {
  const UiHoverHint({
    super.key,
    required this.label,
    required this.child,
    this.above = false,
  });

  final String label;
  final Widget child;
  final bool above;

  @override
  State<UiHoverHint> createState() => _IcHoverHintState();
}

class _IcHoverHintState extends State<UiHoverHint> {
  final _portal = OverlayPortalController();
  final _link = LayerLink();
  Timer? _timer;
  bool _hovering = false;

  @override
  void dispose() {
    _timer?.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    if (Overlay.maybeOf(context) == null) return widget.child;
    final c = UiColors.of(context);
    return MouseRegion(
      onEnter: (_) {
        _hovering = true;
        _timer?.cancel();
        _timer = Timer(const Duration(milliseconds: 350), () {
          if (mounted && _hovering && !_portal.isShowing) _portal.show();
        });
      },
      onHover: (_) => _hovering = true,
      onExit: (_) {
        _hovering = false;
        _timer?.cancel();
        if (_portal.isShowing) _portal.hide();
      },
      child: CompositedTransformTarget(
        link: _link,
        child: OverlayPortal(
          controller: _portal,
          overlayChildBuilder: (_) => CompositedTransformFollower(
            link: _link,
            targetAnchor: widget.above
                ? Alignment.topCenter
                : Alignment.bottomCenter,
            followerAnchor: widget.above
                ? Alignment.bottomCenter
                : Alignment.topCenter,
            offset: Offset(0, widget.above ? -6 : 6),
            child: Align(
              alignment: widget.above
                  ? Alignment.bottomCenter
                  : Alignment.topCenter,
              widthFactor: 1,
              heightFactor: 1,
              child: IgnorePointer(
                child: Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 8,
                    vertical: 4,
                  ),
                  decoration: BoxDecoration(
                    color: c.isDark ? c.surfaceCard : c.surfaceInk,
                    borderRadius: BorderRadius.circular(UiRadius.xs),
                    border: c.isDark
                        ? Border.all(color: c.borderHairline)
                        : null,
                    boxShadow: UiShadows.sm(c),
                  ),
                  child: Text(
                    widget.label,
                    softWrap: false,
                    style: UiType.textStyle(
                      12,
                      weight: FontWeight.w500,
                      color: c.surfacePage,
                    ),
                  ),
                ),
              ),
            ),
          ),
          child: widget.child,
        ),
      ),
    );
  }
}
