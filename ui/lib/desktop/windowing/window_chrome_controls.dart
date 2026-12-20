part of 'window_chrome.dart';

class WindowTabStrip extends StatelessWidget {
  const WindowTabStrip({
    super.key,
    required this.tabs,
    this.showBarContainer = false,
  });

  final List<DesktopTabSpec> tabs;
  final bool showBarContainer;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final strip = SingleChildScrollView(
      scrollDirection: Axis.horizontal,
      padding: const EdgeInsets.symmetric(horizontal: 8),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          for (final t in tabs)
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: 2),
              child: MouseRegion(
                cursor: SystemMouseCursors.click,
                child: GestureDetector(
                  onTap: t.onTap,
                  child: Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 8,
                      vertical: 4,
                    ),
                    decoration: BoxDecoration(
                      color: t.selected ? c.surfaceSunk : UiColors.transparent,
                      borderRadius: BorderRadius.circular(
                        UiTokens.of(context).pill,
                      ),
                      border: t.selected
                          ? Border.all(color: c.borderInput)
                          : null,
                    ),
                    child: Text(
                      t.label,
                      style: UiType.textStyle(
                        11.5,
                        weight: t.selected ? FontWeight.w600 : FontWeight.w400,
                        color: t.selected ? c.textStrong : c.textMuted,
                      ),
                    ),
                  ),
                ),
              ),
            ),
        ],
      ),
    );

    if (!showBarContainer) return strip;

    return Container(
      height: 34,
      decoration: BoxDecoration(
        color: c.surfaceSunk.withValues(alpha: 0.45),
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      alignment: Alignment.centerLeft,
      child: strip,
    );
  }
}

class WindowChromeActionButton extends StatefulWidget {
  const WindowChromeActionButton({
    super.key,
    required this.tooltip,
    required this.icon,
    required this.color,
    required this.onTap,
    this.onLongPress,
    this.active = false,
    this.hoverColor,
    this.spinAnimation,
    this.size = 28.0,
    this.iconSize = 15.0,
  });

  final String tooltip;
  final IconData icon;
  final Color color;
  final VoidCallback onTap;
  final VoidCallback? onLongPress;
  final bool active;
  final Color? hoverColor;
  final Animation<double>? spinAnimation;
  final double size;
  final double iconSize;

  @override
  State<WindowChromeActionButton> createState() =>
      _WindowChromeActionButtonState();
}

class _WindowChromeActionButtonState extends State<WindowChromeActionButton> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    Widget iconWidget = Icon(
      widget.icon,
      size: widget.iconSize,
      color: widget.active
          ? widget.color
          : (_hover ? c.textStrong : widget.color),
    );

    if (widget.spinAnimation != null) {
      iconWidget = RotationTransition(
        turns: widget.spinAnimation!,
        child: iconWidget,
      );
    }

    return Tooltip(
      message: widget.tooltip,
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        onEnter: (_) => setState(() => _hover = true),
        onExit: (_) => setState(() => _hover = false),
        child: GestureDetector(
          behavior: HitTestBehavior.opaque,
          onTap: widget.onTap,
          onLongPress: widget.onLongPress,
          child: Container(
            width: widget.size,
            height: widget.size,
            alignment: Alignment.center,
            decoration: BoxDecoration(
              color: widget.active
                  ? widget.color.withValues(alpha: 0.14)
                  : (_hover
                        ? (widget.hoverColor ?? c.surfaceSunk)
                        : UiColors.transparent),
              borderRadius: BorderRadius.circular(UiTokens.of(context).button),
            ),
            child: iconWidget,
          ),
        ),
      ),
    );
  }
}

class WindowStatusDot extends StatelessWidget {
  const WindowStatusDot({super.key, required this.window});

  final DesktopWindowState window;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final status = window.appStatus;
    final (icon, color) = uiStatusLook(nodeToneOf(status.status), c);
    return Tooltip(
      message: status.label,
      child: Semantics(
        identifier: 'window-status-${window.id}',
        label: status.label.isEmpty ? status.status : status.label,
        child: Icon(
          icon,
          key: ValueKey('window-status-dot-${window.id}'),
          size: 14,
          color: color,
        ),
      ),
    );
  }
}

class _TrafficLight extends StatelessWidget {
  const _TrafficLight({
    super.key,
    required this.color,
    required this.active,
    required this.glyph,
    required this.showGlyph,
    required this.label,
    required this.onTap,
  });

  final Color color;
  final bool active;
  final IconData glyph;
  final bool showGlyph;
  final String label;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Semantics(
      button: true,
      label: label,
      child: GestureDetector(
        onTap: onTap,
        onDoubleTap: () {},
        child: MouseRegion(
          cursor: SystemMouseCursors.click,
          child: Container(
            width: 12,
            height: 12,
            decoration: BoxDecoration(
              color: active ? color : c.borderInput,
              shape: BoxShape.circle,
            ),
            child: showGlyph
                ? Icon(
                    glyph,
                    size: 8,
                    color: UiColors.of(context).ink.withValues(alpha: 0.7),
                  )
                : null,
          ),
        ),
      ),
    );
  }
}
