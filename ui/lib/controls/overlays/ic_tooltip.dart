import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Inverted-ink tooltip pill with optional mono shortcut (UI Kit V8 Page 06b).
final class IcTooltipBubble extends StatelessWidget {
  const IcTooltipBubble({
    super.key,
    required this.label,
    this.shortcut,
  });

  final String label;
  final String? shortcut;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
      decoration: BoxDecoration(
        color: t.colors.surfaceInk,
        borderRadius: BorderRadius.circular(t.radii.md),
        border: t.brightness == Brightness.dark
            ? Border.all(color: t.colors.border)
            : null,
        boxShadow: t.elevation.md,
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        spacing: t.space.p8,
        children: [
          Text(
            label,
            style: t.type.body.copyWith(fontSize: 12, color: t.colors.inkOnInk),
          ),
          if (shortcut != null && shortcut!.isNotEmpty)
            Text(
              shortcut!,
              style: t.type.keyCap.copyWith(
                fontSize: 10,
                color: t.colors.inkMuted,
              ),
            ),
        ],
      ),
    );
  }
}

/// Hover tooltip anchor (or standalone bubble when [child] is omitted).
final class IcToolTip extends StatefulWidget {
  const IcToolTip({
    super.key,
    required this.label,
    this.shortcut,
    this.child,
  });

  final String label;
  final String? shortcut;
  final Widget? child;

  @override
  State<IcToolTip> createState() => _IcToolTipState();
}

final class _IcToolTipState extends State<IcToolTip> {
  final LayerLink _link = LayerLink();
  OverlayEntry? _entry;

  void _show() {
    if (_entry != null) return;
    final overlay = Overlay.maybeOf(context);
    if (overlay == null) return;
    final t = IcTheme.of(context);
    final box = context.findRenderObject() as RenderBox?;
    final height = box?.size.height ?? 28;
    _entry = OverlayEntry(
      builder: (_) => Positioned(
        left: 0,
        top: 0,
        child: IgnorePointer(
          child: CompositedTransformFollower(
            link: _link,
            showWhenUnlinked: false,
            offset: Offset(0, height + 6),
            child: IcTheme(
              data: t,
              child: IcTooltipBubble(
                label: widget.label,
                shortcut: widget.shortcut,
              ),
            ),
          ),
        ),
      ),
    );
    overlay.insert(_entry!);
  }

  void _hide() {
    _entry?.remove();
    _entry = null;
  }

  @override
  void dispose() {
    _hide();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    if (widget.child == null) {
      return IcTooltipBubble(label: widget.label, shortcut: widget.shortcut);
    }
    return CompositedTransformTarget(
      link: _link,
      child: MouseRegion(
        onEnter: (_) => _show(),
        onExit: (_) => _hide(),
        child: widget.child,
      ),
    );
  }
}
