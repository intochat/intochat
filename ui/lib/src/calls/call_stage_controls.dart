part of 'call_stage_view.dart';

class _TopActionPill extends StatelessWidget {
  const _TopActionPill({
    super.key,
    required this.icon,
    this.label,
    this.tooltip,
    this.accent,
    this.onTap,
  });

  final IconData icon;
  final String? label;
  final String? tooltip;
  final Color? accent;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final pill = InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(UiRadius.sm),
      child: Container(
        padding: EdgeInsets.symmetric(
          horizontal: label != null ? 10 : 8,
          vertical: 6,
        ),
        decoration: BoxDecoration(
          color: c.surfaceSunk,
          borderRadius: BorderRadius.circular(UiRadius.sm),
          border: Border.all(color: accent ?? c.borderHairline),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, size: 14, color: accent ?? c.textStrong),
            if (label != null) ...[
              const SizedBox(width: 6),
              Text(
                label!,
                maxLines: 1,
                softWrap: false,
                style: UiType.textStyle(
                  12,
                  color: accent ?? c.textStrong,
                  weight: FontWeight.w500,
                ),
              ),
            ],
          ],
        ),
      ),
    );
    return tooltip != null ? Tooltip(message: tooltip!, child: pill) : pill;
  }
}

class _ToggleControlPill extends StatelessWidget {
  const _ToggleControlPill({
    super.key,
    required this.icon,
    required this.label,
    required this.active,
    this.tooltip,
    this.onTap,
    this.alertWhenInactive = true,
  });

  final IconData icon;
  final String label;
  final bool active;
  final String? tooltip;
  final VoidCallback? onTap;
  final bool alertWhenInactive;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final showAlert = !active && alertWhenInactive;
    final bg = showAlert
        ? c.errorBg
        : (active && !alertWhenInactive ? c.accentTint : c.surfaceSunk);
    final border = showAlert
        ? c.error.withValues(alpha: 0.5)
        : (active && !alertWhenInactive ? c.accent : c.borderHairline);
    final fg = showAlert
        ? c.error
        : (active && !alertWhenInactive ? c.accent : c.textStrong);

    final body = InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(UiRadius.card),
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
        decoration: BoxDecoration(
          color: bg,
          borderRadius: BorderRadius.circular(UiRadius.card),
          border: Border.all(color: border),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, size: 16, color: fg),
            const SizedBox(width: 6),
            Text(
              label,
              style: UiType.textStyle(13, color: fg, weight: FontWeight.w500),
            ),
          ],
        ),
      ),
    );
    return tooltip != null ? Tooltip(message: tooltip!, child: body) : body;
  }
}

class _SplitDeviceControl extends StatelessWidget {
  const _SplitDeviceControl({
    super.key,
    required this.icon,
    required this.label,
    required this.active,
    required this.menuOpen,
    required this.onToggle,
    required this.onOpenMenu,
    required this.menuTooltip,
    this.alertWhenInactive = true,
  });

  final IconData icon;
  final String label;
  final bool active;
  final bool menuOpen;
  final VoidCallback? onToggle;
  final VoidCallback onOpenMenu;
  final String menuTooltip;
  final bool alertWhenInactive;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final showAlert = !active && alertWhenInactive;
    final bg = showAlert ? c.errorBg : c.surfaceSunk;
    final border = menuOpen
        ? c.accent
        : (showAlert ? c.error.withValues(alpha: 0.5) : c.borderHairline);
    final fg = showAlert ? c.error : (active ? c.textStrong : c.textMuted);

    return Container(
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(UiRadius.card),
        border: Border.all(color: border),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          InkWell(
            onTap: onToggle,
            borderRadius: const BorderRadius.horizontal(
              left: Radius.circular(UiRadius.card),
            ),
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Icon(icon, size: 16, color: fg),
                  const SizedBox(width: 6),
                  Text(
                    label,
                    style: UiType.textStyle(
                      13,
                      color: fg,
                      weight: FontWeight.w500,
                    ),
                  ),
                ],
              ),
            ),
          ),
          Container(width: 1, height: 22, color: border),
          Tooltip(
            message: menuTooltip,
            child: InkWell(
              onTap: onOpenMenu,
              borderRadius: const BorderRadius.horizontal(
                right: Radius.circular(UiRadius.card),
              ),
              child: Padding(
                padding: const EdgeInsets.symmetric(
                  horizontal: 8,
                  vertical: 10,
                ),
                child: Icon(
                  menuOpen ? LucideIcons.chevronDown : LucideIcons.chevronUp,
                  size: 14,
                  color: menuOpen ? c.accent : fg,
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }
}
